using System.Collections.Concurrent;

namespace JamulaAccelerator.Rag;

public enum QuotaDenialReason
{
    None,
    KillSwitchActive,
    RequestBudgetExceeded,
    TokenBudgetExceeded,
    CostBudgetExceeded
}

public sealed class RagBudgetOptions
{
    public bool KillSwitchEnabled { get; set; }
    public int MaxRequestsPerDeployment { get; set; } = 1000;
    public long MaxTotalTokensPerDeployment { get; set; } = 1_000_000;
    public decimal MaxEstimatedCostUsd { get; set; } = 25.00m;
    public decimal InputTokenCostPer1K { get; set; } = 0.002m;
    public decimal OutputTokenCostPer1K { get; set; } = 0.008m;
    public decimal EmbeddingTokenCostPer1K { get; set; } = 0.0002m;
    public int MaxRetrievedSources { get; set; } = 5;
    public int MaxExcerptCharacters { get; set; } = 2000;
    public int MaxCandidateSources { get; set; } = 20;
    public int MaxInputTokensPerRequest { get; set; } = 8192;
    public int MaxOutputTokensPerRequest { get; set; } = 512;
    public float MinSimilarityScore { get; set; } = 0.10f;
}

public sealed record QuotaReservation(
    Guid ReservationId,
    string DeploymentId,
    long ReservedTokens,
    decimal ReservedCostUsd);

public sealed record DeploymentQuotaSnapshot(
    bool KillSwitchActive,
    string? KillSwitchReason,
    int RequestsUsed,
    int MaxRequests,
    long TokensUsed,
    long MaxTokens,
    decimal EstimatedCostUsd,
    decimal MaxEstimatedCostUsd);

public interface IDeploymentQuotaStore
{
    bool TryReserve(
        string deploymentId,
        RagBudgetOptions options,
        long reservedTokens,
        decimal reservedCostUsd,
        out QuotaReservation? reservation,
        out QuotaDenialReason denial);

    void Reconcile(
        QuotaReservation reservation,
        long actualTokens,
        decimal actualCostUsd);

    void SetKillSwitch(string deploymentId, bool enabled, string? reason);

    DeploymentQuotaSnapshot GetSnapshot(string deploymentId);
}

/// <summary>
/// Process-local single-replica and offline default implementation of <see cref="IDeploymentQuotaStore"/>.
/// Scale-out deployments with multiple replicas must supply a shared durable store so budgets,
/// reservations, and kill-switch state are coordinated across replicas and persist across restarts.
/// </summary>
public sealed class InMemoryDeploymentQuotaStore : IDeploymentQuotaStore
{
    private readonly ConcurrentDictionary<string, DeploymentState> _deployments = new(StringComparer.Ordinal);

    public bool TryReserve(
        string deploymentId,
        RagBudgetOptions options,
        long reservedTokens,
        decimal reservedCostUsd,
        out QuotaReservation? reservation,
        out QuotaDenialReason denial)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(reservedTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(reservedCostUsd);

        var state = _deployments.GetOrAdd(deploymentId, static _ => new DeploymentState());
        lock (state.Gate)
        {
            state.MaxRequests = options.MaxRequestsPerDeployment;
            state.MaxTokens = options.MaxTotalTokensPerDeployment;
            state.MaxEstimatedCostUsd = options.MaxEstimatedCostUsd;

            if (state.KillSwitchActive)
            {
                reservation = null;
                denial = QuotaDenialReason.KillSwitchActive;
                return false;
            }

            if (state.RequestsUsed >= options.MaxRequestsPerDeployment)
            {
                reservation = null;
                denial = QuotaDenialReason.RequestBudgetExceeded;
                return false;
            }

            var projectedTokens = state.TokensUsed + state.ReservedTokens + reservedTokens;
            if (state.TokensUsed + state.ReservedTokens >= options.MaxTotalTokensPerDeployment
                || projectedTokens > options.MaxTotalTokensPerDeployment)
            {
                reservation = null;
                denial = QuotaDenialReason.TokenBudgetExceeded;
                return false;
            }

            var projectedCost = state.EstimatedCostUsd + state.ReservedCostUsd + reservedCostUsd;
            if (state.EstimatedCostUsd + state.ReservedCostUsd >= options.MaxEstimatedCostUsd
                || projectedCost > options.MaxEstimatedCostUsd)
            {
                reservation = null;
                denial = QuotaDenialReason.CostBudgetExceeded;
                return false;
            }

            var reservationId = Guid.NewGuid();
            state.RequestsUsed++;
            state.ReservedTokens += reservedTokens;
            state.ReservedCostUsd += reservedCostUsd;
            state.ActiveReservations[reservationId] = (reservedTokens, reservedCostUsd);

            reservation = new QuotaReservation(reservationId, deploymentId, reservedTokens, reservedCostUsd);
            denial = QuotaDenialReason.None;
            return true;
        }
    }

    public void Reconcile(
        QuotaReservation reservation,
        long actualTokens,
        decimal actualCostUsd)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentException.ThrowIfNullOrWhiteSpace(reservation.DeploymentId);

        var safeTokens = Math.Max(0L, actualTokens);
        var safeCost = Math.Max(0m, actualCostUsd);
        var state = _deployments.GetOrAdd(reservation.DeploymentId, static _ => new DeploymentState());

        lock (state.Gate)
        {
            if (reservation.ReservationId != Guid.Empty)
            {
                if (!state.ActiveReservations.Remove(reservation.ReservationId, out var held))
                {
                    return;
                }

                state.ReservedTokens = Math.Max(0L, state.ReservedTokens - held.Tokens);
                state.ReservedCostUsd = Math.Max(0m, state.ReservedCostUsd - held.CostUsd);
            }

            state.TokensUsed += safeTokens;
            state.EstimatedCostUsd += safeCost;
            if ((state.MaxTokens > 0 && state.TokensUsed >= state.MaxTokens)
                || (state.MaxEstimatedCostUsd > 0m && state.EstimatedCostUsd >= state.MaxEstimatedCostUsd))
            {
                state.KillSwitchActive = true;
                state.KillSwitchReason ??= "budget_exhausted";
            }
        }
    }

    public void SetKillSwitch(string deploymentId, bool enabled, string? reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        var state = _deployments.GetOrAdd(deploymentId, static _ => new DeploymentState());
        lock (state.Gate)
        {
            state.KillSwitchActive = enabled;
            state.KillSwitchReason = enabled
                ? (string.IsNullOrWhiteSpace(reason) ? "operator_tripped" : reason.Trim())
                : null;
        }
    }

    public DeploymentQuotaSnapshot GetSnapshot(string deploymentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        var state = _deployments.GetOrAdd(deploymentId, static _ => new DeploymentState());
        lock (state.Gate)
        {
            return new DeploymentQuotaSnapshot(
                state.KillSwitchActive,
                state.KillSwitchReason,
                state.RequestsUsed,
                state.MaxRequests,
                state.TokensUsed,
                state.MaxTokens,
                state.EstimatedCostUsd,
                state.MaxEstimatedCostUsd);
        }
    }

    private sealed class DeploymentState
    {
        public Lock Gate { get; } = new();
        public bool KillSwitchActive { get; set; }
        public string? KillSwitchReason { get; set; }
        public int RequestsUsed { get; set; }
        public long TokensUsed { get; set; }
        public long ReservedTokens { get; set; }
        public decimal EstimatedCostUsd { get; set; }
        public decimal ReservedCostUsd { get; set; }
        public int MaxRequests { get; set; }
        public long MaxTokens { get; set; }
        public decimal MaxEstimatedCostUsd { get; set; }
        public Dictionary<Guid, (long Tokens, decimal CostUsd)> ActiveReservations { get; } = new();
    }
}

public sealed class DeploymentQuotaGuard
{
    public const string DefaultDeploymentId = "default";

    private readonly RagBudgetOptions _options;
    private readonly IDeploymentQuotaStore _store;
    private readonly string _deploymentId;

    public DeploymentQuotaGuard(RagBudgetOptions options)
        : this(options, new InMemoryDeploymentQuotaStore(), DefaultDeploymentId)
    {
    }

    public DeploymentQuotaGuard(
        RagBudgetOptions options,
        IDeploymentQuotaStore store,
        string deploymentId = DefaultDeploymentId)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(deploymentId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxRequestsPerDeployment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxTotalTokensPerDeployment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxEstimatedCostUsd);
        ArgumentOutOfRangeException.ThrowIfNegative(options.InputTokenCostPer1K);
        ArgumentOutOfRangeException.ThrowIfNegative(options.OutputTokenCostPer1K);
        ArgumentOutOfRangeException.ThrowIfNegative(options.EmbeddingTokenCostPer1K);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxRetrievedSources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxExcerptCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxCandidateSources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxInputTokensPerRequest);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxOutputTokensPerRequest);

        _options = options;
        _store = store;
        _deploymentId = deploymentId;
        if (options.KillSwitchEnabled)
        {
            _store.SetKillSwitch(_deploymentId, true, "configured");
        }
    }

    public RagBudgetOptions Options => _options;
    public string DeploymentId => _deploymentId;

    public bool CanAcceptRequest(out QuotaDenialReason denial)
    {
        var snapshot = GetSnapshot();
        if (snapshot.KillSwitchActive)
        {
            denial = QuotaDenialReason.KillSwitchActive;
            return false;
        }

        if (snapshot.RequestsUsed >= _options.MaxRequestsPerDeployment)
        {
            denial = QuotaDenialReason.RequestBudgetExceeded;
            return false;
        }

        if (snapshot.TokensUsed >= _options.MaxTotalTokensPerDeployment)
        {
            denial = QuotaDenialReason.TokenBudgetExceeded;
            return false;
        }

        if (snapshot.EstimatedCostUsd >= _options.MaxEstimatedCostUsd)
        {
            denial = QuotaDenialReason.CostBudgetExceeded;
            return false;
        }

        denial = QuotaDenialReason.None;
        return true;
    }

    public bool TryReserveAllowance(
        long estimatedEmbeddingTokens,
        long estimatedChatInputTokens,
        long maxChatOutputTokens,
        out QuotaReservation? reservation,
        out QuotaDenialReason denial)
    {
        var safeEmbed = Math.Max(0L, estimatedEmbeddingTokens);
        var safeInput = Math.Max(0L, estimatedChatInputTokens);
        var safeOutput = Math.Max(0L, maxChatOutputTokens);
        var reservedTokens = safeEmbed + safeInput + safeOutput;
        var reservedCost = EstimateCostUsd(safeEmbed, safeInput, safeOutput);

        return _store.TryReserve(_deploymentId, _options, reservedTokens, reservedCost, out reservation, out denial);
    }

    public void ReconcileReservation(
        QuotaReservation reservation,
        long embeddingTokens,
        long chatInputTokens,
        long chatOutputTokens)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        var safeEmbed = Math.Max(0L, embeddingTokens);
        var safeInput = Math.Max(0L, chatInputTokens);
        var safeOutput = Math.Max(0L, chatOutputTokens);
        var actualTokens = safeEmbed + safeInput + safeOutput;
        var actualCost = EstimateCostUsd(safeEmbed, safeInput, safeOutput);

        _store.Reconcile(reservation, actualTokens, actualCost);
        TripKillSwitchIfBudgetExhausted();
    }

    public bool TryReserveRequest(out QuotaDenialReason denial)
    {
        if (!_store.TryReserve(_deploymentId, _options, 0L, 0m, out var reservation, out denial))
        {
            return false;
        }

        _store.Reconcile(reservation!, 0L, 0m);
        return true;
    }

    public void RecordUsage(long inputTokens, long outputTokens, long embeddingTokens = 0)
    {
        var safeEmbed = Math.Max(0L, embeddingTokens);
        var safeInput = Math.Max(0L, inputTokens);
        var safeOutput = Math.Max(0L, outputTokens);
        var actualTokens = safeEmbed + safeInput + safeOutput;
        var actualCost = EstimateCostUsd(safeEmbed, safeInput, safeOutput);

        _store.Reconcile(new QuotaReservation(Guid.Empty, _deploymentId, 0L, 0m), actualTokens, actualCost);
        TripKillSwitchIfBudgetExhausted();
    }

    public void SetKillSwitch(bool enabled, string? reason = null) =>
        _store.SetKillSwitch(_deploymentId, enabled, reason);

    public DeploymentQuotaSnapshot GetSnapshot() =>
        _store.GetSnapshot(_deploymentId) with
        {
            MaxRequests = _options.MaxRequestsPerDeployment,
            MaxTokens = _options.MaxTotalTokensPerDeployment,
            MaxEstimatedCostUsd = _options.MaxEstimatedCostUsd
        };

    public decimal EstimateCostUsd(long embeddingTokens, long chatInputTokens, long chatOutputTokens) =>
        (Math.Max(0L, embeddingTokens) / 1000m * _options.EmbeddingTokenCostPer1K)
        + (Math.Max(0L, chatInputTokens) / 1000m * _options.InputTokenCostPer1K)
        + (Math.Max(0L, chatOutputTokens) / 1000m * _options.OutputTokenCostPer1K);

    private void TripKillSwitchIfBudgetExhausted()
    {
        var snapshot = _store.GetSnapshot(_deploymentId);
        if (!snapshot.KillSwitchActive
            && (snapshot.TokensUsed >= _options.MaxTotalTokensPerDeployment
                || snapshot.EstimatedCostUsd >= _options.MaxEstimatedCostUsd))
        {
            _store.SetKillSwitch(_deploymentId, true, "budget_exhausted");
        }
    }
}
