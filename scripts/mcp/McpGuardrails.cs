using System.Globalization;
using Microsoft.Extensions.AI;

namespace JamulaMcp;

public sealed class McpOperationDeniedException(string reason, string message, int retryAfterSeconds = 0)
    : Exception(message)
{
    public string Reason { get; } = reason;
    public int RetryAfterSeconds { get; } = retryAfterSeconds;
    public bool IsKillSwitch => Reason is "service_kill_switch" or "model_kill_switch" or "tool_kill_switch";
    public bool IsRateLimit => Reason == "rate_limit_exceeded";
}

public sealed record TokenBudgetReservation(
    DateTimeOffset WindowStart,
    long ReservedTokens,
    int MaxOutputTokens);

public sealed record McpGuardrailOptions(
    int MaxRequestsPerWindow = 120,
    TimeSpan? WindowDuration = null,
    long MaxTokensPerWindow = 20_000,
    int MaxOutputTokensPerRequest = 512,
    bool ServiceKillSwitch = false,
    bool ModelKillSwitch = false,
    IReadOnlySet<string>? DisabledTools = null)
{
    public TimeSpan EffectiveWindowDuration => WindowDuration ?? TimeSpan.FromMinutes(1);

    public static McpGuardrailOptions FromEnvironment(Func<string, string?>? getEnv = null)
    {
        var read = getEnv ?? Environment.GetEnvironmentVariable;
        var maxRequests = ParsePositiveInt(read("JAMULA_MCP_MAX_REQUESTS_PER_MINUTE"), 120);
        var maxTokens = ParsePositiveLong(read("JAMULA_MCP_MAX_TOKENS_PER_WINDOW"), 20_000);
        var maxOutputTokens = ParsePositiveInt(read("JAMULA_MCP_MAX_OUTPUT_TOKENS"), 512);
        var serviceKill = IsTruthy(read("JAMULA_MCP_KILL_SWITCH"));
        var modelKill = IsTruthy(read("JAMULA_MCP_MODEL_KILL_SWITCH"));
        var disabledRaw = read("JAMULA_MCP_DISABLED_TOOLS");
        HashSet<string>? disabledTools = null;
        if (!string.IsNullOrWhiteSpace(disabledRaw))
        {
            disabledTools = disabledRaw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);
        }

        return new McpGuardrailOptions(
            MaxRequestsPerWindow: maxRequests,
            WindowDuration: TimeSpan.FromMinutes(1),
            MaxTokensPerWindow: maxTokens,
            MaxOutputTokensPerRequest: maxOutputTokens,
            ServiceKillSwitch: serviceKill,
            ModelKillSwitch: modelKill,
            DisabledTools: disabledTools);
    }

    private static bool IsTruthy(string? value) =>
        value is not null &&
        (value.Equals("1", StringComparison.Ordinal) ||
         value.Equals("true", StringComparison.OrdinalIgnoreCase));

    private static int ParsePositiveInt(string? raw, int fallback) =>
        int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : fallback;

    private static long ParsePositiveLong(string? raw, long fallback) =>
        long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : fallback;
}

public sealed record McpGuardrailSnapshot(
    bool ServiceKillSwitch,
    bool ModelKillSwitch,
    int WindowRequests,
    int MaxRequestsPerWindow,
    long WindowTokens,
    long MaxTokensPerWindow,
    int DisabledToolCount);

public sealed class McpGuardrails
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly McpTelemetry? _telemetry;
    private readonly TimeSpan _windowDuration;
    private readonly int _maxRequestsPerWindow;
    private readonly long _maxTokensPerWindow;
    private readonly int _maxOutputTokensPerRequest;
    private readonly HashSet<string> _disabledTools;
    private readonly AsyncLocal<bool> _httpSlotAcquired = new();

    private bool _serviceKillSwitch;
    private bool _modelKillSwitch;
    private DateTimeOffset _windowStart;
    private int _windowRequests;
    private long _windowTokens;

    public McpGuardrails(
        McpGuardrailOptions? options = null,
        TimeProvider? timeProvider = null,
        McpTelemetry? telemetry = null)
    {
        var effective = options ?? new McpGuardrailOptions();
        if (effective.MaxRequestsPerWindow <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxRequestsPerWindow must be positive.");
        }

        if (effective.MaxTokensPerWindow <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxTokensPerWindow must be positive.");
        }

        if (effective.MaxOutputTokensPerRequest <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxOutputTokensPerRequest must be positive.");
        }

        if (effective.EffectiveWindowDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "WindowDuration must be positive.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
        _telemetry = telemetry;
        _maxRequestsPerWindow = effective.MaxRequestsPerWindow;
        _maxTokensPerWindow = effective.MaxTokensPerWindow;
        _maxOutputTokensPerRequest = effective.MaxOutputTokensPerRequest;
        _windowDuration = effective.EffectiveWindowDuration;
        _serviceKillSwitch = effective.ServiceKillSwitch;
        _modelKillSwitch = effective.ModelKillSwitch;
        _disabledTools = effective.DisabledTools is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(effective.DisabledTools, StringComparer.Ordinal);
        _windowStart = _timeProvider.GetUtcNow();
    }

    public static long EstimatePromptTokens(IEnumerable<ChatMessage> messages)
    {
        long totalChars = 0;
        foreach (var message in messages)
        {
            totalChars += message.Text?.Length ?? 0;
        }

        return Math.Max(1, (totalChars + 3) / 4);
    }

    public bool ServiceKillSwitch
    {
        get { lock (_gate) return _serviceKillSwitch; }
    }

    public bool ModelKillSwitch
    {
        get { lock (_gate) return _modelKillSwitch; }
    }

    public void SetServiceKillSwitch(bool enabled)
    {
        lock (_gate) _serviceKillSwitch = enabled;
    }

    public void SetModelKillSwitch(bool enabled)
    {
        lock (_gate) _modelKillSwitch = enabled;
    }

    public void SetToolDisabled(string toolName, bool disabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        lock (_gate)
        {
            if (disabled) _disabledTools.Add(toolName);
            else _disabledTools.Remove(toolName);
        }
    }

    public IDisposable BeginHttpRequestScope()
    {
        var prior = _httpSlotAcquired.Value;
        _httpSlotAcquired.Value = true;
        return new ScopeReset(_httpSlotAcquired, prior);
    }

    public void EnsureHttpRequestAllowed(string operationName = "mcp_http")
    {
        lock (_gate)
        {
            if (_serviceKillSwitch)
            {
                _telemetry?.RecordKillSwitchActivation("service", operationName);
                _telemetry?.RecordQuotaDenial(operationName, "service_kill_switch");
                throw new McpOperationDeniedException(
                    "service_kill_switch",
                    "MCP service is disabled by the operator kill switch.");
            }

            ConsumeRequestSlotLocked(operationName);
        }
    }

    public void EnsureToolAllowed(string toolName)
    {
        lock (_gate)
        {
            if (_serviceKillSwitch)
            {
                _telemetry?.RecordKillSwitchActivation("service", toolName);
                _telemetry?.RecordQuotaDenial(toolName, "service_kill_switch");
                throw new McpOperationDeniedException(
                    "service_kill_switch",
                    "MCP service is disabled by the operator kill switch.");
            }

            if (_disabledTools.Contains(toolName))
            {
                _telemetry?.RecordKillSwitchActivation("tool", toolName);
                _telemetry?.RecordQuotaDenial(toolName, "tool_kill_switch");
                throw new McpOperationDeniedException(
                    "tool_kill_switch",
                    $"MCP tool '{toolName}' is disabled by operator policy.");
            }

            if (!_httpSlotAcquired.Value)
            {
                ConsumeRequestSlotLocked(toolName);
            }
        }
    }

    public void EnsureModelRequestAllowed(string operationName = "grounded_ask")
    {
        lock (_gate)
        {
            EnsureModelSwitchesOpenLocked(operationName);
            ConsumeRequestSlotLocked(operationName);
        }
    }

    public TokenBudgetReservation ReserveModelCall(
        string operationName,
        long estimatedInputTokens,
        int? requestedMaxOutputTokens = null)
    {
        lock (_gate)
        {
            EnsureModelSwitchesOpenLocked(operationName);
            AdvanceWindowIfNeededLocked();

            if (_windowRequests >= _maxRequestsPerWindow)
            {
                var retryAfter = RemainingWindowSecondsLocked();
                _telemetry?.RecordQuotaDenial(operationName, "rate_limit_exceeded");
                throw new McpOperationDeniedException(
                    "rate_limit_exceeded",
                    "Rate limit exceeded for the current window.",
                    retryAfter);
            }

            var inputBudget = Math.Max(1, estimatedInputTokens);
            var remaining = _maxTokensPerWindow - _windowTokens;
            if (remaining <= inputBudget)
            {
                var retryAfter = RemainingWindowSecondsLocked();
                _telemetry?.RecordQuotaDenial(operationName, "token_quota_exceeded");
                throw new McpOperationDeniedException(
                    "token_quota_exceeded",
                    "Token quota ceiling reached for the current window; no paid overflow is permitted.",
                    retryAfter);
            }

            var desiredOutput = Math.Clamp(
                requestedMaxOutputTokens ?? _maxOutputTokensPerRequest,
                1,
                _maxOutputTokensPerRequest);
            var effectiveOutput = (int)Math.Min(desiredOutput, remaining - inputBudget);
            var reserved = inputBudget + effectiveOutput;
            _windowRequests++;
            _windowTokens += reserved;
            return new TokenBudgetReservation(_windowStart, reserved, effectiveOutput);
        }
    }

    public void ReconcileModelCall(
        TokenBudgetReservation reservation,
        long? inputTokens,
        long? outputTokens)
    {
        if (inputTokens is null || outputTokens is null || inputTokens < 0 || outputTokens < 0)
        {
            // Keep the conservative reservation when provider usage is absent or invalid.
            return;
        }

        lock (_gate)
        {
            AdvanceWindowIfNeededLocked();
            if (_windowStart != reservation.WindowStart)
            {
                return;
            }

            var actual = inputTokens.Value + outputTokens.Value;
            _windowTokens = Math.Max(0, _windowTokens - reservation.ReservedTokens + actual);
        }
    }

    private void EnsureModelSwitchesOpenLocked(string operationName)
    {
        if (_serviceKillSwitch)
        {
            _telemetry?.RecordKillSwitchActivation("service", operationName);
            _telemetry?.RecordQuotaDenial(operationName, "service_kill_switch");
            throw new McpOperationDeniedException(
                "service_kill_switch",
                "MCP service is disabled by the operator kill switch.");
        }

        if (_modelKillSwitch)
        {
            _telemetry?.RecordKillSwitchActivation("model", operationName);
            _telemetry?.RecordQuotaDenial(operationName, "model_kill_switch");
            throw new McpOperationDeniedException(
                "model_kill_switch",
                "Model execution is disabled by the operator kill switch.");
        }
    }

    public McpGuardrailSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            AdvanceWindowIfNeededLocked();
            return new McpGuardrailSnapshot(
                _serviceKillSwitch,
                _modelKillSwitch,
                _windowRequests,
                _maxRequestsPerWindow,
                _windowTokens,
                _maxTokensPerWindow,
                _disabledTools.Count);
        }
    }

    private void AdvanceWindowIfNeededLocked()
    {
        var now = _timeProvider.GetUtcNow();
        if (now - _windowStart >= _windowDuration)
        {
            _windowStart = now;
            _windowRequests = 0;
            _windowTokens = 0;
        }
    }

    private int RemainingWindowSecondsLocked()
    {
        var remaining = _windowDuration - (_timeProvider.GetUtcNow() - _windowStart);
        return Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
    }

    private void ConsumeRequestSlotLocked(string operationName)
    {
        AdvanceWindowIfNeededLocked();
        if (_windowRequests >= _maxRequestsPerWindow)
        {
            var retryAfter = RemainingWindowSecondsLocked();
            _telemetry?.RecordQuotaDenial(operationName, "rate_limit_exceeded");
            throw new McpOperationDeniedException(
                "rate_limit_exceeded",
                "Rate limit exceeded for the current window.",
                retryAfter);
        }

        _windowRequests++;
    }

    private sealed class ScopeReset(AsyncLocal<bool> slot, bool previous) : IDisposable
    {
        public void Dispose() => slot.Value = previous;
    }
}
