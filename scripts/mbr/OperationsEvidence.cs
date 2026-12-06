using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace JamulaMbr;

/// <summary>Exact-revision coverage gate evidence using summed covered/total counts.</summary>
public sealed record CoverageEvidence(
    string CommitSha,
    int LinesCovered,
    int LinesValid,
    int BranchesCovered,
    int BranchesValid,
    int ComponentCount,
    int ComponentsPassing);

/// <summary>Content-suppressed, public-only M03 MCP operations import for one repository and UTC month.</summary>
public sealed record McpOpsImport(
    string Repo,
    string Month,
    string Scope,
    string HostingStatus,
    string Source,
    DateTimeOffset AsOf,
    DateTimeOffset CoveredFrom,
    DateTimeOffset CoveredThrough,
    long? ToolInvocations = null,
    long? QuotaDenials = null,
    long? KillSwitchActivations = null,
    long? ProviderErrors = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    double? LatencyP95Ms = null,
    long? SampleSize = null,
    string? TelemetryStatus = null,
    string? QuotaControlStatus = null,
    string? ComparablePeriodStatus = null,
    CoverageEvidence? Coverage = null);

/// <summary>Derived coverage readiness from summed counts; absent data remains unknown.</summary>
public sealed record CoverageReadinessResult(
    string Status,
    string? CommitSha,
    int? LinesCovered,
    int? LinesValid,
    double? LinePercent,
    int? BranchesCovered,
    int? BranchesValid,
    double? BranchPercent,
    int? ComponentCount,
    int? ComponentsPassing,
    bool? MeetsGate)
{
    public static readonly CoverageReadinessResult Unknown =
        new("unknown", null, null, null, null, null, null, null, null, null, null);
}

/// <summary>Public-only M03 MCP operations and control readiness with explicit unknown semantics.</summary>
public sealed record McpOperationsResult(
    string Scope,
    string Status,
    string Detail,
    string HostingStatus,
    string TelemetryStatus,
    string QuotaControlStatus,
    string ComparablePeriodStatus,
    CoverageReadinessResult Coverage,
    McpOpsImport? Evidence = null);

/// <summary>Loads and validates optional local public-only M03 MCP operations evidence without inventing live signals.</summary>
public static class OperationsEvidence
{
    private const int LineThresholdPercent = 95;
    private const int BranchThresholdPercent = 90;
    private static readonly Regex CommitShaPattern = new(@"^[0-9a-f]{40}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions StrictJsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };

    public static McpOperationsResult UnknownDefault() =>
        new(
            Scope: "public-only",
            Status: "unknown",
            Detail: "No M03 public MCP operations evidence imported; live MCP signals remain unknown, never zero or pass.",
            HostingStatus: "local-only",
            TelemetryStatus: "unknown",
            QuotaControlStatus: "unknown",
            ComparablePeriodStatus: "unavailable",
            Coverage: CoverageReadinessResult.Unknown);

    public static async Task<McpOperationsResult> ReadAsync(
        string path,
        ReviewMonth month,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return UnknownDefault();
        }

        try
        {
            var raw = await File.ReadAllTextAsync(path, cancellationToken);
            var import = JsonSerializer.Deserialize<McpOpsImport>(raw, StrictJsonOptions);
            if (import is null)
            {
                throw new JsonException("Empty M03 operations evidence.");
            }

            ValidateImport(import, month, now);
            var telemetryStatus = import.TelemetryStatus ?? "unknown";
            var quotaStatus = import.QuotaControlStatus ?? "unknown";
            var comparableStatus = import.ComparablePeriodStatus ?? "unavailable";
            var coverage = EvaluateCoverage(import.Coverage);

            return new McpOperationsResult(
                Scope: "public-only",
                Status: "imported",
                Detail: "Public-only M03 MCP operations evidence imported; absent metrics and undeployed live signals remain unknown.",
                HostingStatus: import.HostingStatus,
                TelemetryStatus: telemetryStatus,
                QuotaControlStatus: quotaStatus,
                ComparablePeriodStatus: comparableStatus,
                Coverage: coverage,
                Evidence: import);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"MBR: M03 operations evidence rejected ({ex.GetType().Name}).");
            return new McpOperationsResult(
                Scope: "public-only",
                Status: "invalid",
                Detail: "M03 MCP operations evidence is unreadable or invalid. Remove raw content/unknown fields and verify scope and window.",
                HostingStatus: "local-only",
                TelemetryStatus: "unknown",
                QuotaControlStatus: "unknown",
                ComparablePeriodStatus: "unavailable",
                Coverage: CoverageReadinessResult.Unknown);
        }
    }

    private static void ValidateImport(McpOpsImport import, ReviewMonth month, DateTimeOffset now)
    {
        if (import.Repo != GitHub.Repo ||
            import.Month != month.Value ||
            import.Scope != "public-only" ||
            import.HostingStatus is not ("local-only" or "hosted-verified") ||
            string.IsNullOrWhiteSpace(import.Source) ||
            import.Source.Length > 500 ||
            import.AsOf > now ||
            import.CoveredFrom < month.Start ||
            import.CoveredThrough > month.End ||
            import.CoveredThrough > now ||
            import.CoveredThrough <= import.CoveredFrom ||
            import.AsOf < import.CoveredThrough)
        {
            throw new JsonException("Invalid M03 operations scope, source, or UTC window.");
        }

        if (import.ToolInvocations is < 0 ||
            import.QuotaDenials is < 0 ||
            import.KillSwitchActivations is < 0 ||
            import.ProviderErrors is < 0 ||
            import.InputTokens is < 0 ||
            import.OutputTokens is < 0 ||
            import.SampleSize is < 0 ||
            (import.LatencyP95Ms is { } latency && (!double.IsFinite(latency) || latency < 0)))
        {
            throw new JsonException("M03 operations metrics must be finite nonnegative values.");
        }

        ValidateControlStatus(import.TelemetryStatus, import.HostingStatus);
        ValidateControlStatus(import.QuotaControlStatus, import.HostingStatus);
        if (import.ComparablePeriodStatus is not (null or "unavailable" or "equal-duration-prior-month"))
        {
            throw new JsonException("Unsupported comparable period status.");
        }
    }

    private static void ValidateControlStatus(string? status, string hostingStatus)
    {
        if (status is null)
        {
            return;
        }

        if (status is not ("unknown" or "verified-offline" or "verified-live"))
        {
            throw new JsonException("Unsupported control readiness status.");
        }

        if (hostingStatus == "local-only" && status == "verified-live")
        {
            throw new JsonException("Local-only hosting cannot claim verified-live control telemetry.");
        }
    }

    private static CoverageReadinessResult EvaluateCoverage(CoverageEvidence? coverage)
    {
        if (coverage is null)
        {
            return CoverageReadinessResult.Unknown;
        }

        if (string.IsNullOrEmpty(coverage.CommitSha) ||
            !CommitShaPattern.IsMatch(coverage.CommitSha) ||
            coverage.LinesValid <= 0 ||
            coverage.LinesCovered < 0 ||
            coverage.LinesCovered > coverage.LinesValid ||
            coverage.BranchesValid <= 0 ||
            coverage.BranchesCovered < 0 ||
            coverage.BranchesCovered > coverage.BranchesValid ||
            coverage.ComponentCount <= 0 ||
            coverage.ComponentsPassing < 0 ||
            coverage.ComponentsPassing > coverage.ComponentCount)
        {
            throw new JsonException("Invalid exact-revision coverage evidence.");
        }

        var linePercent = Math.Round((double)coverage.LinesCovered * 100 / coverage.LinesValid, 2);
        var branchPercent = Math.Round((double)coverage.BranchesCovered * 100 / coverage.BranchesValid, 2);
        var meetsGate =
            (long)coverage.LinesCovered * 100 >= (long)coverage.LinesValid * LineThresholdPercent &&
            (long)coverage.BranchesCovered * 100 >= (long)coverage.BranchesValid * BranchThresholdPercent &&
            coverage.ComponentsPassing == coverage.ComponentCount;

        return new CoverageReadinessResult(
            Status: meetsGate ? "pass" : "fail",
            CommitSha: coverage.CommitSha,
            LinesCovered: coverage.LinesCovered,
            LinesValid: coverage.LinesValid,
            LinePercent: linePercent,
            BranchesCovered: coverage.BranchesCovered,
            BranchesValid: coverage.BranchesValid,
            BranchPercent: branchPercent,
            ComponentCount: coverage.ComponentCount,
            ComponentsPassing: coverage.ComponentsPassing,
            MeetsGate: meetsGate);
    }
}
