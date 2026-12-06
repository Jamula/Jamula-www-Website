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
    public int MaxRetrievedSources { get; set; } = 5;
    public int MaxExcerptCharacters { get; set; } = 2000;
    public float MinSimilarityScore { get; set; } = 0.10f;
}

public sealed record DeploymentQuotaSnapshot(
    bool KillSwitchActive,
    string? KillSwitchReason,
    int RequestsUsed,
    int MaxRequests,
    long TokensUsed,
    long MaxTokens,
    decimal EstimatedCostUsd,
    decimal MaxEstimatedCostUsd);

public sealed class DeploymentQuotaGuard
{
    private readonly Lock _gate = new();
    private readonly RagBudgetOptions _options;
    private bool _killSwitchActive;
    private string? _killSwitchReason;
    private int _requestsUsed;
    private long _tokensUsed;
    private decimal _estimatedCostUsd;

    public DeploymentQuotaGuard(RagBudgetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxRequestsPerDeployment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxTotalTokensPerDeployment);
        if (options.MaxEstimatedCostUsd <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxEstimatedCostUsd must be positive.");
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxRetrievedSources);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxExcerptCharacters);

        _options = options;
        _killSwitchActive = options.KillSwitchEnabled;
        _killSwitchReason = options.KillSwitchEnabled ? "configured" : null;
    }

    public RagBudgetOptions Options => _options;

    public bool TryReserveRequest(out QuotaDenialReason denial)
    {
        lock (_gate)
        {
            if (_killSwitchActive)
            {
                denial = QuotaDenialReason.KillSwitchActive;
                return false;
            }

            if (_requestsUsed >= _options.MaxRequestsPerDeployment)
            {
                denial = QuotaDenialReason.RequestBudgetExceeded;
                return false;
            }

            if (_tokensUsed >= _options.MaxTotalTokensPerDeployment)
            {
                denial = QuotaDenialReason.TokenBudgetExceeded;
                return false;
            }

            if (_estimatedCostUsd >= _options.MaxEstimatedCostUsd)
            {
                denial = QuotaDenialReason.CostBudgetExceeded;
                return false;
            }

            _requestsUsed++;
            denial = QuotaDenialReason.None;
            return true;
        }
    }

    public void RecordUsage(long inputTokens, long outputTokens)
    {
        var safeInput = Math.Max(0L, inputTokens);
        var safeOutput = Math.Max(0L, outputTokens);
        var incrementalCost = (safeInput / 1000m * _options.InputTokenCostPer1K)
            + (safeOutput / 1000m * _options.OutputTokenCostPer1K);

        lock (_gate)
        {
            _tokensUsed += safeInput + safeOutput;
            _estimatedCostUsd += incrementalCost;
            if (_tokensUsed >= _options.MaxTotalTokensPerDeployment
                || _estimatedCostUsd >= _options.MaxEstimatedCostUsd)
            {
                _killSwitchActive = true;
                _killSwitchReason ??= "budget_exhausted";
            }
        }
    }

    public void SetKillSwitch(bool enabled, string? reason = null)
    {
        lock (_gate)
        {
            _killSwitchActive = enabled;
            _killSwitchReason = enabled
                ? (string.IsNullOrWhiteSpace(reason) ? "operator_tripped" : reason.Trim())
                : null;
        }
    }

    public DeploymentQuotaSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new DeploymentQuotaSnapshot(
                _killSwitchActive,
                _killSwitchReason,
                _requestsUsed,
                _options.MaxRequestsPerDeployment,
                _tokensUsed,
                _options.MaxTotalTokensPerDeployment,
                _estimatedCostUsd,
                _options.MaxEstimatedCostUsd);
        }
    }
}
