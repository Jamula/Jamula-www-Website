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
        NumberHandling = JsonNumberHandling.Strict,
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

    public static ReconciliationVerificationResult VerifyReconciliationJson(string rawJson) =>
        PaymentReconciliation.VerifyJson(rawJson, StrictJsonOptions);

    public static HostedPaymentRehearsalResult VerifyPaymentRehearsalJson(string rawJson) =>
        HostedPaymentRehearsal.VerifyJson(rawJson, StrictJsonOptions);

    public static async Task<ReconciliationVerificationResult> VerifyReconciliationFileAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var raw = await File.ReadAllTextAsync(path, cancellationToken);
        return VerifyReconciliationJson(raw);
    }

    public static async Task<int> RunVerifyReconciliationCliAsync(
        string path,
        JsonSerializerOptions outputOptions,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await VerifyReconciliationFileAsync(path, cancellationToken);
            await stdout.WriteLineAsync(JsonSerializer.Serialize(result, outputOptions));
            return result.Reconciled ? 0 : 1;
        }
        catch (InvalidOperationException ex)
        {
            await stderr.WriteLineAsync(ex.Message);
            return 1;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            await stderr.WriteLineAsync(
                $"MBR: M04 reconciliation verification failed ({ex.GetType().Name}). Verify file access and strict schema.");
            return 1;
        }
    }

    public static async Task<int> RunVerifyPaymentRehearsalCliAsync(
        string path, JsonSerializerOptions outputOptions, TextWriter stdout, TextWriter stderr,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var raw = await File.ReadAllTextAsync(path, cancellationToken);
            var result = VerifyPaymentRehearsalJson(raw);
            await stdout.WriteLineAsync(JsonSerializer.Serialize(result, outputOptions));
            return result.OfflineChecksPassed ? 0 : 1;
        }
        catch (InvalidOperationException ex)
        {
            await stderr.WriteLineAsync(ex.Message);
            return 1;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            await stderr.WriteLineAsync(
                $"MBR: M08 payment rehearsal verification failed ({ex.GetType().Name}). Verify file access and strict schema.");
            return 1;
        }
    }
}

public sealed record HostedPaymentRehearsalImport(
    string Repo, string Environment, PaymentLinkFixture PaymentLink,
    IReadOnlyList<PaymentLinkObservation> Observations, PaymentCancellationFixture? Cancellation = null,
    PaymentFallbackFixture? Fallback = null, PaymentReconciliationImport? Reconciliation = null);

public sealed record PaymentLinkFixture(
    string InvoiceId, string LinkId, string Currency, int? ConfiguredPaymentLimit,
    bool FixedAmount, bool CustomerSpecific, bool PrivateDelivery);

public sealed record PaymentLinkObservation(
    string Kind, string InvoiceId, string LinkId, string? EventId = null, string? PaymentId = null,
    string? SettlementState = null, string? ReplayOf = null);

public sealed record PaymentCancellationFixture(
    string InvoiceId, string LinkId, string InvoiceStateBeforeCancellation, string InvoiceState, string LinkState,
    string SubscriptionState, int RemainingUnpaidInvoices, bool PortalCanStartPayment);

public sealed record PaymentFallbackFixture(
    string Method, bool AvailableBeforePayment, bool SameTerms, string KeyboardStatus,
    string ScreenReaderStatus);

public sealed record HostedPaymentRehearsalResult(
    string Repo, string Environment, bool OfflineChecksPassed, string Status,
    string AccessibilityEvidenceStatus, string ReplayDisposition, int CheckoutCompletions, int ReplayObservations,
    IReadOnlyList<QuarantinedException> QuarantinedExceptions,
    ReconciliationVerificationResult? Reconciliation);

internal static class HostedPaymentRehearsal
{
    public static HostedPaymentRehearsalResult VerifyJson(string rawJson, JsonSerializerOptions options)
    {
        using (var document = JsonDocument.Parse(rawJson))
        {
            PaymentReconciliation.EnforceZeroPanAndCredentialGuard(document.RootElement);
        }

        var import = JsonSerializer.Deserialize<HostedPaymentRehearsalImport>(rawJson, options)
            ?? throw new JsonException("Empty M08 hosted payment rehearsal.");
        if (import.Repo != GitHub.Repo || import.Environment is not ("test" or "sandbox") ||
            import.PaymentLink is null || import.Observations is null || import.Observations.Count == 0)
        {
            throw new JsonException("Invalid M08 rehearsal scope or missing invoice link observations.");
        }

        var link = import.PaymentLink;
        if (!PaymentReconciliation.IsValidOpaqueId(link.InvoiceId) || !PaymentReconciliation.IsValidOpaqueId(link.LinkId) ||
            link.Currency != "USD" || link.ConfiguredPaymentLimit is < 0 ||
            import.Observations.Any(item => item is null || !PaymentReconciliation.IsValidOpaqueId(item.InvoiceId) ||
                !PaymentReconciliation.IsValidOpaqueId(item.LinkId) ||
                (item.EventId is not null && !PaymentReconciliation.IsValidOpaqueId(item.EventId)) ||
                (item.PaymentId is not null && !PaymentReconciliation.IsValidOpaqueId(item.PaymentId)) ||
                (item.ReplayOf is not null && !PaymentReconciliation.IsValidOpaqueId(item.ReplayOf))))
        {
            throw new JsonException("Invalid M08 invoice link configuration or observation identifiers.");
        }

        if (import.Cancellation is not null &&
            (!PaymentReconciliation.IsValidOpaqueId(import.Cancellation.InvoiceId) ||
             !PaymentReconciliation.IsValidOpaqueId(import.Cancellation.LinkId) ||
             import.Cancellation.InvoiceStateBeforeCancellation is not ("open" or "uncollectible" or "unpaid" or "paid" or "void" or "draft") ||
             import.Cancellation.RemainingUnpaidInvoices < 0))
        {
            throw new JsonException("Invalid M08 cancellation identifiers or remaining invoice count.");
        }

        if (import.Fallback is not null && (import.Fallback.Method != "non_card" ||
            import.Fallback.KeyboardStatus is not ("not_tested" or "passed" or "failed") ||
            import.Fallback.ScreenReaderStatus is not ("not_tested" or "passed" or "failed")))
        {
            throw new JsonException("Invalid M08 non-card fallback or accessibility evidence status.");
        }

        var exceptions = new List<QuarantinedException>();
        void Check(bool condition, string code, string reference, string detail)
        {
            if (!condition) exceptions.Add(new(code, "high", reference, detail));
        }

        Check(link.ConfiguredPaymentLimit == 1, "payment_link_limit", link.LinkId,
            "An invoice-specific Payment Link requires Dashboard Limit the number of payments = 1.");
        Check(link.FixedAmount && link.CustomerSpecific && link.PrivateDelivery, "payment_link_scope", link.LinkId,
            "Invoice-specific links require a fixed amount, customer scope and private delivery.");

        var checkoutCompleted = false;
        var deactivated = false;
        var rejectedSecondVisit = false;
        var paymentPending = false;
        var paymentSettled = false;
        var replayCount = 0;
        var invalidReplay = false;
        var checkoutCount = 0;
        var replacementCheckout = false;
        var eventIds = new HashSet<string>(StringComparer.Ordinal);
        var paymentIds = new HashSet<string>(StringComparer.Ordinal);
        var originalEvent = "";
        var originalPayment = "";
        string? originalSettlementState = null;
        foreach (var item in import.Observations)
        {
            var sameLink = item.InvoiceId == link.InvoiceId && item.LinkId == link.LinkId;
            Check(sameLink, "payment_link_scope", item.LinkId, "Observation does not match the invoice-specific link.");
            if (item.ReplayOf is not null)
            {
                var validReplay = sameLink && item.Kind == "checkout_completed" && item.ReplayOf == originalEvent &&
                    item.PaymentId == originalPayment && item.SettlementState is "pending" or "settled" &&
                    item.SettlementState == originalSettlementState && item.EventId is not null;
                Check(validReplay,
                    "invalid_replay", item.LinkId, "Replay must reference the previously observed checkout and original payment.");
                invalidReplay |= !validReplay;
                replayCount++;
                continue;
            }

            if (item.Kind == "checkout_completed")
            {
                checkoutCount++;
                Check(item.EventId is not null && eventIds.Add(item.EventId) &&
                    item.PaymentId is not null && paymentIds.Add(item.PaymentId) &&
                    item.SettlementState is "pending" or "settled",
                    "checkout_evidence", item.LinkId, "Checkout completion requires unique opaque event/payment IDs and pending/settled state.");
                if (checkoutCompleted)
                {
                    replacementCheckout = true;
                    Check(false, "replacement_checkout", item.LinkId, "A second checkout is not allowed, including while settlement is pending.");
                    continue;
                }
                originalEvent = item.EventId ?? "";
                originalPayment = item.PaymentId ?? "";
                originalSettlementState = item.SettlementState;
                checkoutCompleted = true;
                paymentPending = item.SettlementState == "pending";
                paymentSettled = item.SettlementState == "settled";
            }
            else if (item.Kind == "link_deactivated")
            {
                Check(checkoutCompleted && item.EventId is null && item.PaymentId is null && item.SettlementState is null,
                    "link_deactivation_order", item.LinkId, "Deactivation must follow checkout completion and requires no new payment.");
                deactivated = true;
            }
            else if (item.Kind == "second_visit_rejected")
            {
                Check(deactivated && item.EventId is null && item.PaymentId is null && item.SettlementState is null,
                    "second_visit_order", item.LinkId, "A second visit must be rejected after deactivation without a new payment.");
                rejectedSecondVisit = true;
            }
            else if (item.Kind == "payment_settled")
            {
                Check(checkoutCompleted && paymentPending && item.EventId is null &&
                    item.PaymentId == originalPayment && item.SettlementState == "settled",
                    "payment_settlement", item.LinkId, "Only the original pending payment may settle; do not replace it.");
                paymentPending = false;
                paymentSettled = true;
            }
            else
            {
                throw new JsonException("Invalid M08 payment link observation kind.");
            }
        }

        Check(checkoutCompleted && deactivated && rejectedSecondVisit && paymentSettled && !paymentPending,
            "payment_link_evidence", link.LinkId, "Require checkout completion, deactivation, second-visit rejection and final original-payment settlement.");

        if (import.Cancellation is { } cancellation)
        {
            Check(cancellation.InvoiceId != link.InvoiceId && cancellation.LinkId != link.LinkId,
                "cancellation_scope", cancellation.InvoiceId, "Cancellation must use a distinct unpaid invoice/link; never void a settled invoice.");
            Check(cancellation.InvoiceStateBeforeCancellation is "open" or "uncollectible" or "unpaid",
                "cancellation_unpaid", cancellation.InvoiceId, "The distinct invoice must be explicitly open, uncollectible or unpaid before cancellation; never void a paid invoice.");
            Check(cancellation.InvoiceState == "void" && cancellation.LinkState == "inactive" &&
                cancellation.SubscriptionState is "canceled" or "not_applicable" &&
                cancellation.RemainingUnpaidInvoices == 0 && !cancellation.PortalCanStartPayment,
                "cancellation_controls", cancellation.InvoiceId, "Void the distinct unpaid invoice, deactivate its link, cancel affected subscriptions and prevent portal replacement charges.");
        }

        if (import.Fallback is { } fallback)
        {
            Check(fallback.AvailableBeforePayment && fallback.SameTerms, "fallback_controls", "fallback",
                "An equal-service non-card fallback must be available before payment.");
            Check(fallback.KeyboardStatus != "failed" && fallback.ScreenReaderStatus != "failed", "fallback_accessibility", "fallback",
                "Operator-reported keyboard or screen-reader failure blocks the rehearsal.");
        }

        ReconciliationVerificationResult? reconciliation = null;
        if (import.Reconciliation is { } records)
        {
            if (records.Repo != import.Repo || records.Environment != import.Environment)
            {
                throw new JsonException("M08 three-way extract must match the synthetic rehearsal scope.");
            }
            reconciliation = PaymentReconciliation.EvaluateImport(records);
            exceptions.AddRange(reconciliation.QuarantinedExceptions);
            if (import.Cancellation is { } reconciledCancellation)
            {
                Check(!records.ProcessorItems.Any(item => item.InvoiceId == reconciledCancellation.InvoiceId &&
                    item.Kind == "charge" && item.Status == "settled") &&
                    records.PriorSettledCharges?.Any(item => item.InvoiceId == reconciledCancellation.InvoiceId) != true,
                    "cancellation_paid_invoice", reconciledCancellation.InvoiceId,
                    "Cancellation invoice has a current or prior settled processor charge; never void a paid invoice.");
            }
            var invoiceCharges = records.ProcessorItems.Where(item => item.InvoiceId == link.InvoiceId &&
                item.Kind == "charge" && item.Status is "pending" or "settled").ToList();
            Check(invoiceCharges.Count == 1 && invoiceCharges[0].TransactionId == originalPayment &&
                invoiceCharges[0].Status == "settled", "reconciliation_payment_link",
                link.LinkId, "Exactly one pending or settled processor charge is allowed for this invoice; it must be the original settled payment.");
        }

        var external = import.Fallback is { KeyboardStatus: "passed", ScreenReaderStatus: "passed" }
            ? "operator_reported_passed"
            : import.Fallback is { KeyboardStatus: "failed" } or { ScreenReaderStatus: "failed" }
                ? "operator_reported_failed" : "not_tested";
        var passed = exceptions.Count == 0;
        return new(import.Repo, import.Environment, passed, passed ? "offline_checks_passed" : "quarantined",
            external, invalidReplay ? "invalid_replay_quarantined" : replacementCheckout ? "replacement_checkout_quarantined" :
                replayCount > 0 ? "replay_ignored_no_second_payment" : "no_replay_observed",
            checkoutCount, replayCount, exceptions, reconciliation);
    }
}

/// <summary>Opaque processor payout batch header (e.g., Stripe automatic_payout_id).</summary>
public sealed record ProcessorPayout(
    string PayoutId,
    string Status,
    string Currency,
    decimal NetAmount,
    DateTimeOffset InitiatedAtUtc);

/// <summary>Sanitized processor balance/payout itemized row using opaque IDs only.</summary>
public sealed record ProcessorItemizedRow(
    string TransactionId,
    string Kind,
    string Status,
    string Currency,
    decimal Gross,
    decimal Fee,
    DateTimeOffset OccurredAtUtc,
    string? PayoutId = null,
    string? InvoiceId = null,
    string? OriginalTransactionId = null,
    bool RetainsOriginalFee = true,
    bool NewRefundFeeAssessed = false,
    bool PriorChargeSettled = false,
    bool ReturnDispositionApproved = false,
    string? DisputeState = null,
    bool CarriedForward = false);

/// <summary>Sanitized general-ledger invoice, credit memo, fee, clearing, or settled-ACH reversal entry.</summary>
public sealed record AccountingLedgerEntry(
    string EntryId,
    string Kind,
    string Currency,
    decimal GrossAmount,
    decimal FeeExpense,
    DateTimeOffset PostedAtUtc,
    string? InvoiceId = null,
    string? ProcessorTransactionId = null,
    decimal? InvoiceAmountDue = null,
    bool AuthorizedMilestonePartial = false,
    bool CarriedForward = false);

/// <summary>Sanitized bank statement deposit settlement entry matched by opaque payout reference.</summary>
public sealed record BankDepositEntry(
    string DepositId,
    string PayoutId,
    string Currency,
    decimal Amount,
    DateTimeOffset SettledAtUtc);

/// <summary>Prior-period settled processor charge anchor for cross-window refund verification.</summary>
public sealed record PriorSettledCharge(
    string TransactionId,
    string InvoiceId,
    string Currency,
    decimal Gross,
    decimal PriorRefundedTotal = 0m);

/// <summary>Strict local-only 3-way reconciliation import across contiguous UTC cutoffs.</summary>
public sealed record PaymentReconciliationImport(
    string Repo,
    string Environment,
    string Currency,
    DateTimeOffset PreviousCutoffUtc,
    DateTimeOffset CurrentCutoffUtc,
    IReadOnlyList<ProcessorPayout> Payouts,
    IReadOnlyList<ProcessorItemizedRow> ProcessorItems,
    IReadOnlyList<AccountingLedgerEntry> AccountingEntries,
    IReadOnlyList<BankDepositEntry> BankDeposits,
    DateTimeOffset? LastReconciledCutoffUtc = null,
    bool InitialBaseline = false,
    IReadOnlyList<PriorSettledCharge>? PriorSettledCharges = null);

/// <summary>Structured reconciliation exception routed to the Exception Quarantine Register.</summary>
public sealed record QuarantinedException(
    string Code,
    string Severity,
    string ReferenceId,
    string Detail);

/// <summary>Deterministic 3-way reconciliation summary counts and USD totals.</summary>
public sealed record ReconciliationSummary(
    int SettledProcessorItemCount,
    int PendingProcessorItemCount,
    decimal SettledSignedItemizedNet,
    decimal SettledPayoutTotal,
    decimal BankDepositTotal,
    int OpenDisputeCount,
    int QuarantinedExceptionCount);

/// <summary>Verified 3-way payment reconciliation output with structured quarantine exceptions.</summary>
public sealed record ReconciliationVerificationResult(
    string Repo,
    string Environment,
    string Currency,
    DateTimeOffset PreviousCutoffUtc,
    DateTimeOffset CurrentCutoffUtc,
    string Status,
    bool Reconciled,
    ReconciliationSummary Summary,
    IReadOnlyList<QuarantinedException> QuarantinedExceptions);

/// <summary>Offline zero-PAN 3-way processor-to-accounting-to-bank reconciliation verifier for M04 (#187, #193).</summary>
internal static class PaymentReconciliation
{
    private static readonly Regex OpaqueIdentifierPattern = new(@"^[A-Za-z0-9][A-Za-z0-9_.:-]{0,127}$", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"[^\s@]+@[^\s@]+\.[^\s@]+", RegexOptions.Compiled);
    private static readonly Regex SecretOrCredentialPattern = new(
        @"(?:(?<![A-Za-z0-9])(?:sk_live_|sk_test_|rk_live_|rk_test_|whsec_|ghp_|github_pat_|xoxb-)|-----BEGIN [A-Z0-9 ]+-----|Bearer\s+\S+|(?<![A-Za-z0-9])(?:cvc|cvv|cvv2|cid|pin|pan|routing(?:_?number)?|account(?:_?number)?)\s*[:=])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> ExactForbiddenNormalizedKeys = new(StringComparer.Ordinal)
    {
        "pan",
        "cid",
        "pin"
    };

    private static readonly string[] SubstringForbiddenNormalizedKeys =
    [
        "cvc",
        "cvv",
        "securitycode",
        "cardverification",
        "cardnumber",
        "primaryaccountnumber",
        "routingnumber",
        "abarouting",
        "accountnumber",
        "bankaccount",
        "iban",
        "pinblock",
        "track1",
        "track2",
        "email",
        "secret",
        "apikey",
        "privatekey",
        "password",
        "accesstoken",
        "refreshtoken"
    ];

    public static ReconciliationVerificationResult VerifyJson(string rawJson, JsonSerializerOptions options)
    {
        using (var document = JsonDocument.Parse(rawJson))
        {
            EnforceZeroPanAndCredentialGuard(document.RootElement);
        }

        var import = JsonSerializer.Deserialize<PaymentReconciliationImport>(rawJson, options)
            ?? throw new JsonException("Empty M04 reconciliation import.");

        return EvaluateImport(import);
    }

    internal static ReconciliationVerificationResult EvaluateImport(PaymentReconciliationImport import)
    {
        ValidateStructure(import);
        return Evaluate(import);
    }

    internal static void EnforceZeroPanAndCredentialGuard(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    CheckPropertyKey(property.Name);
                    InspectStringForSensitiveMaterial(property.Name);
                    EnforceZeroPanAndCredentialGuard(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    EnforceZeroPanAndCredentialGuard(item);
                }
                break;
            case JsonValueKind.String:
                InspectStringForSensitiveMaterial(element.GetString()!);
                break;
            case JsonValueKind.Number:
                InspectNumberForPan(element.GetRawText());
                break;
        }
    }

    private static void CheckPropertyKey(string key)
    {
        var normalized = new string(key.Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        if (ExactForbiddenNormalizedKeys.Contains(normalized) ||
            SubstringForbiddenNormalizedKeys.Any(token => normalized.Contains(token, StringComparison.Ordinal)))
        {
            throw Sev1Violation("payment/credential property key");
        }
    }

    private static void InspectNumberForPan(string rawNumber)
    {
        InspectDigitGroupsForPan(rawNumber, "Luhn-valid 13-19 digit numeric PAN candidate");

        if (!decimal.TryParse(
            rawNumber,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var parsed))
        {
            return;
        }

        var abs = decimal.Abs(parsed);
        var canonical = abs.ToString("0.#############################", System.Globalization.CultureInfo.InvariantCulture);
        var significantDigits = canonical.Replace(".", "", StringComparison.Ordinal);
        if (significantDigits.Length is >= 13 and <= 19 && PassesLuhn(significantDigits))
        {
            throw Sev1Violation("Luhn-valid 13-19 digit numeric PAN candidate");
        }

        if (decimal.Truncate(abs) != abs && decimal.Round(abs, 2) == abs)
        {
            var centScaledDigits = abs.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                .Replace(".", "", StringComparison.Ordinal);
            if (centScaledDigits.Length is >= 13 and <= 19 && PassesLuhn(centScaledDigits))
            {
                throw Sev1Violation("Luhn-valid 13-19 digit numeric PAN candidate");
            }
        }
    }

    private static void InspectStringForSensitiveMaterial(string value)
    {
        InspectDigitGroupsForPan(value, "Luhn-valid 13-19 digit PAN candidate");
        InspectNumberForPan(value.Trim());

        if (SecretOrCredentialPattern.IsMatch(value))
        {
            throw Sev1Violation("secret or payment credential material");
        }

        if (EmailPattern.IsMatch(value))
        {
            throw Sev1Violation("raw email address");
        }
    }

    private static void InspectDigitGroupsForPan(string value, string violationCategory)
    {
        var compactDigits = new List<char>();
        var groupOffsets = new List<int>();
        var index = 0;
        while (index < value.Length)
        {
            if (!char.IsAsciiDigit(value[index]))
            {
                index++;
                continue;
            }

            compactDigits.Clear();
            groupOffsets.Clear();
            groupOffsets.Add(0);

            while (true)
            {
                while (index < value.Length && char.IsAsciiDigit(value[index]))
                {
                    compactDigits.Add(value[index]);
                    index++;
                }

                groupOffsets.Add(compactDigits.Count);

                if (index + 1 < value.Length &&
                    value[index] is ' ' or '-' &&
                    char.IsAsciiDigit(value[index + 1]))
                {
                    index++;
                }
                else
                {
                    break;
                }
            }

            var compactSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(compactDigits);
            for (var start = 0; start < groupOffsets.Count - 1; start++)
            {
                for (var end = start;
                     end < groupOffsets.Count - 1 && groupOffsets[end + 1] - groupOffsets[start] <= 19;
                     end++)
                {
                    var candidate = compactSpan[groupOffsets[start]..groupOffsets[end + 1]];
                    if (candidate.Length >= 13 && PassesLuhn(candidate))
                    {
                        throw Sev1Violation(violationCategory);
                    }
                }
            }
        }
    }

    private static bool PassesLuhn(ReadOnlySpan<char> digits)
    {
        var sum = 0;
        var alternate = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i] - '0';
            if (alternate)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            alternate = !alternate;
        }

        return sum > 0 && sum % 10 == 0;
    }

    private static InvalidOperationException Sev1Violation(string category) =>
        new($"SEV-1 ZERO-PAN/CREDENTIAL GUARD: Prohibited {category} detected in reconciliation input. " +
            "Hard stop: quarantine the source export immediately, do not copy, log, forward, or commit raw values, " +
            "irreversibly purge any CVC/CVV/SAD or secret material across active and backup stores, and escalate to " +
            "Incident Commander (Cyrus), Privacy/Payments Counsel, and Acquirer/QSA per docs/operations/m04-turnkey-readiness.md.");

    internal static bool IsValidOpaqueId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && OpaqueIdentifierPattern.IsMatch(value);

    private static bool IsCentPrecision(decimal value) => decimal.Round(value, 2) == value;

    private static void ValidateStructure(PaymentReconciliationImport import)
    {
        if (import.Repo != GitHub.Repo ||
            import.Environment is not ("test" or "sandbox" or "live") ||
            import.Currency != "USD" ||
            import.CurrentCutoffUtc <= import.PreviousCutoffUtc ||
            import.Payouts is null ||
            import.ProcessorItems is null ||
            import.AccountingEntries is null ||
            import.BankDeposits is null)
        {
            throw new JsonException("Invalid M04 reconciliation scope, environment, currency, or cutoff order.");
        }

        foreach (var payout in import.Payouts)
        {
            if (payout is null ||
                !IsValidOpaqueId(payout.PayoutId) ||
                payout.Status is not ("settled" or "in_transit") ||
                string.IsNullOrWhiteSpace(payout.Currency) ||
                !IsCentPrecision(payout.NetAmount))
            {
                throw new JsonException("Invalid M04 processor payout row.");
            }
        }

        foreach (var item in import.ProcessorItems)
        {
            if (item is null ||
                !IsValidOpaqueId(item.TransactionId) ||
                item.Status is not ("settled" or "pending" or "failed") ||
                string.IsNullOrWhiteSpace(item.Currency) ||
                !IsCentPrecision(item.Gross) ||
                !IsCentPrecision(item.Fee) ||
                (item.PayoutId is not null && !IsValidOpaqueId(item.PayoutId)) ||
                (item.InvoiceId is not null && !IsValidOpaqueId(item.InvoiceId)) ||
                (item.OriginalTransactionId is not null && !IsValidOpaqueId(item.OriginalTransactionId)) ||
                !IsValidProcessorItemKindAndSigns(item))
            {
                throw new JsonException("Invalid M04 processor itemized row.");
            }
        }

        foreach (var entry in import.AccountingEntries)
        {
            if (entry is null ||
                !IsValidOpaqueId(entry.EntryId) ||
                entry.Kind is not ("invoice_payment" or "open_invoice" or "credit_memo" or "reversal" or "fee_adjustment" or "credit_adjustment" or "dispute_clearing") ||
                string.IsNullOrWhiteSpace(entry.Currency) ||
                entry.GrossAmount < 0m ||
                !IsCentPrecision(entry.GrossAmount) ||
                !IsCentPrecision(entry.FeeExpense) ||
                (entry.Kind is not ("credit_memo" or "dispute_clearing") && entry.FeeExpense < 0m) ||
                (entry.InvoiceId is not null && !IsValidOpaqueId(entry.InvoiceId)) ||
                (entry.ProcessorTransactionId is not null && !IsValidOpaqueId(entry.ProcessorTransactionId)) ||
                (entry.InvoiceAmountDue is { } due && (due <= 0m || !IsCentPrecision(due))))
            {
                throw new JsonException("Invalid M04 accounting ledger entry.");
            }
        }

        foreach (var deposit in import.BankDeposits)
        {
            if (deposit is null ||
                !IsValidOpaqueId(deposit.DepositId) ||
                !IsValidOpaqueId(deposit.PayoutId) ||
                string.IsNullOrWhiteSpace(deposit.Currency) ||
                !IsCentPrecision(deposit.Amount))
            {
                throw new JsonException("Invalid M04 bank deposit entry.");
            }
        }

        if (import.PriorSettledCharges is not null)
        {
            var seenChargeIds = import.ProcessorItems
                .Select(candidate => candidate.TransactionId)
                .ToHashSet(StringComparer.Ordinal);
            if (import.PriorSettledCharges.Any(prior =>
                prior is null ||
                !IsValidOpaqueId(prior.TransactionId) ||
                !IsValidOpaqueId(prior.InvoiceId) ||
                prior.Currency != "USD" ||
                prior.Gross <= 0m ||
                !IsCentPrecision(prior.Gross) ||
                prior.PriorRefundedTotal < 0m ||
                prior.PriorRefundedTotal > prior.Gross ||
                !IsCentPrecision(prior.PriorRefundedTotal) ||
                !seenChargeIds.Add(prior.TransactionId)))
            {
                throw new JsonException("Invalid M04 prior settled charge row.");
            }
        }
    }

    private static bool IsValidProcessorItemKindAndSigns(ProcessorItemizedRow item) =>
        item.Kind switch
        {
            "charge" => item.Gross > 0m && item.Fee >= 0m && !item.NewRefundFeeAssessed && !item.ReturnDispositionApproved && item.DisputeState is null,
            "refund" => item.Gross < 0m && (!item.NewRefundFeeAssessed || item.Fee > 0m) && !item.ReturnDispositionApproved && item.DisputeState is null,
            "dispute" => !item.NewRefundFeeAssessed && !item.ReturnDispositionApproved &&
                         item.DisputeState switch
                         {
                             "won" => item.Gross >= 0m && item.Fee <= 0m,
                             null or "open" or "under_review" or "lost" => item.Gross <= 0m && item.Fee >= 0m,
                             _ => false
                         },
            "adjustment" => (item.Gross != 0m || item.Fee != 0m) && item.Fee >= 0m && !item.NewRefundFeeAssessed && !item.ReturnDispositionApproved && item.DisputeState is null,
            "ach_return" => item.Gross <= 0m && item.Fee >= 0m && !item.NewRefundFeeAssessed && item.DisputeState is null,
            _ => false
        };

    private static ReconciliationVerificationResult Evaluate(PaymentReconciliationImport import)
    {
        var exceptions = new List<QuarantinedException>();
        void Quarantine(string code, string severity, string referenceId, string detail) =>
            exceptions.Add(new QuarantinedException(code, severity, referenceId, detail));

        var prev = import.PreviousCutoffUtc.ToUniversalTime();
        var curr = import.CurrentCutoffUtc.ToUniversalTime();

        if (import.InitialBaseline)
        {
            if (import.LastReconciledCutoffUtc is not null)
            {
                Quarantine("conflicting_initial_baseline", "high", "window",
                    "Initial baseline reconciliation cannot also specify lastReconciledCutoffUtc.");
            }
        }
        else if (import.LastReconciledCutoffUtc is null)
        {
            Quarantine("missing_prior_cutoff_anchor", "high", "window",
                "Non-initial reconciliation requires lastReconciledCutoffUtc equal to previousCutoffUtc so weekend and holiday intervals cannot be skipped.");
        }
        else
        {
            var anchor = import.LastReconciledCutoffUtc.Value.ToUniversalTime();
            if (prev > anchor)
            {
                Quarantine("cutoff_window_gap", "high", "window",
                    "Contiguous cutoff gap detected between lastReconciledCutoffUtc and previousCutoffUtc; intervening weekend and holiday activity must not be skipped.");
            }
            else if (prev < anchor)
            {
                Quarantine("cutoff_window_overlap", "high", "window",
                    "Overlapping cutoff window detected: previousCutoffUtc precedes lastReconciledCutoffUtc.");
            }
        }

        var payoutById = new Dictionary<string, ProcessorPayout>(StringComparer.Ordinal);
        foreach (var payout in import.Payouts)
        {
            if (!payoutById.TryAdd(payout.PayoutId, payout))
            {
                Quarantine("duplicate_payout_id", "high", payout.PayoutId, "Duplicate processor payout identifier.");
                continue;
            }

            if (payout.Currency != "USD")
            {
                Quarantine("currency_mismatch", "high", payout.PayoutId, "Processor payout currency must be USD.");
            }

            if (payout.InitiatedAtUtc.ToUniversalTime() > curr)
            {
                Quarantine("out_of_window_activity", "medium", payout.PayoutId,
                    "Processor payout initiatedAtUtc is after currentCutoffUtc.");
            }
        }

        var itemById = new Dictionary<string, ProcessorItemizedRow>(StringComparer.Ordinal);
        var settledNetByPayout = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var settledCountByPayout = new Dictionary<string, int>(StringComparer.Ordinal);
        var settledCount = 0;
        var pendingCount = 0;
        var settledSignedNetTotal = 0m;
        var openDisputeCount = 0;

        foreach (var item in import.ProcessorItems)
        {
            if (!itemById.TryAdd(item.TransactionId, item))
            {
                Quarantine("duplicate_processor_transaction", "high", item.TransactionId,
                    "Duplicate processor transaction identifier.");
                continue;
            }

            if (item.Currency != "USD")
            {
                Quarantine("currency_mismatch", "high", item.TransactionId, "Processor item currency must be USD.");
            }

            ValidateItemWindow(item.OccurredAtUtc.ToUniversalTime(), item.CarriedForward, prev, curr, item.TransactionId, Quarantine);

            if (item.InvoiceId is null &&
                (item.Kind is "charge" or "refund" || (item.Kind == "ach_return" && item.PriorChargeSettled)))
            {
                Quarantine("missing_invoice_reference", "high", item.TransactionId,
                    $"Processor {item.Kind} requires an opaque invoiceId reference.");
            }

            if (item.Kind == "refund" && item.RetainsOriginalFee && item.Fee > 0m && !item.NewRefundFeeAssessed)
            {
                Quarantine("refund_double_fee_subtraction", "high", item.TransactionId,
                    "Refund row subtracts a positive fee while retainsOriginalFee is true and newRefundFeeAssessed is false; retained original charge fees must not be subtracted twice.");
            }

            if (item.Kind == "refund" && item.Status == "failed")
            {
                Quarantine("failed_refund_quarantine", "high", item.TransactionId,
                    "Failed refund requires returned-funds quarantine and alternate CPA-approved customer settlement.");
            }

            if (item.Kind == "dispute" && (item.DisputeState ?? "open") is "open" or "under_review")
            {
                openDisputeCount++;
                Quarantine("open_dispute_quarantine", "high", item.TransactionId,
                    "Open or under-review dispute requires Disputed Funds clearing quarantine and Cyrus, Counsel, and CPA review.");
            }

            if (item.Kind == "ach_return" && !item.ReturnDispositionApproved)
            {
                Quarantine("ach_return_quarantine", "high", item.TransactionId,
                    "ACH return requires invoice quarantine and CPA/owner disposition before period sign-off.");
            }

            if (item.Kind == "ach_return" && !item.PriorChargeSettled && item.Gross != 0m)
            {
                Quarantine("unsettled_ach_return_principal_clawback", "high", item.TransactionId,
                    "Unsettled pending ACH return must not record a principal debit; only actual assessed return fees may settle.");
            }

            if (item.Status == "settled")
            {
                settledCount++;
                var signedNet = item.Gross - item.Fee;
                settledSignedNetTotal += signedNet;
                if (item.PayoutId is null)
                {
                    Quarantine("missing_payout_assignment", "high", item.TransactionId,
                        "Settled processor item has no payoutId assignment.");
                }
                else if (!payoutById.ContainsKey(item.PayoutId))
                {
                    Quarantine("unmatched_processor_payout", "high", item.TransactionId,
                        "Settled processor item references an unknown payoutId.");
                }
                else
                {
                    settledNetByPayout[item.PayoutId] = settledNetByPayout.GetValueOrDefault(item.PayoutId) + signedNet;
                    settledCountByPayout[item.PayoutId] = settledCountByPayout.GetValueOrDefault(item.PayoutId) + 1;
                }
            }
            else
            {
                if (item.Status == "pending")
                {
                    pendingCount++;
                }

                if (item.PayoutId is not null)
                {
                    Quarantine("unsettled_item_in_payout", "high", item.TransactionId,
                        "Pending or failed processor item cannot be attributed to a payout.");
                }
            }
        }

        var priorChargeById = (import.PriorSettledCharges ?? [])
            .ToDictionary(charge => charge.TransactionId, StringComparer.Ordinal);
        var cumulativeRefundByOriginalId = itemById.Values
            .Where(candidate => candidate.Kind == "refund" && candidate.Status != "failed" && candidate.OriginalTransactionId is not null)
            .GroupBy(candidate => candidate.OriginalTransactionId!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(candidate => Math.Abs(candidate.Gross)),
                StringComparer.Ordinal);

        foreach (var refund in itemById.Values.Where(candidate => candidate.Kind == "refund" && candidate.Status != "failed"))
        {
            if (refund.OriginalTransactionId is null)
            {
                Quarantine("missing_original_charge_reference", "high", refund.TransactionId,
                    "Non-failed refund must specify originalTransactionId.");
                continue;
            }

            string? origInvoiceId = null;
            var origGross = 0m;
            var priorRefunded = 0m;
            var resolved = false;

            if (itemById.TryGetValue(refund.OriginalTransactionId, out var inPeriodCharge) &&
                inPeriodCharge.Kind == "charge" &&
                (refund.Status == "settled" ? inPeriodCharge.Status == "settled" : inPeriodCharge.Status != "failed"))
            {
                origInvoiceId = inPeriodCharge.InvoiceId;
                origGross = inPeriodCharge.Gross;
                resolved = true;
            }
            else if (priorChargeById.TryGetValue(refund.OriginalTransactionId, out var priorCharge))
            {
                origInvoiceId = priorCharge.InvoiceId;
                origGross = priorCharge.Gross;
                priorRefunded = priorCharge.PriorRefundedTotal;
                resolved = true;
            }

            if (!resolved)
            {
                Quarantine("unresolved_original_charge", "high", refund.TransactionId,
                    "Refund originalTransactionId could not be resolved to an eligible charge in the current window or priorSettledCharges.");
                continue;
            }

            if (refund.InvoiceId is null || !string.Equals(refund.InvoiceId, origInvoiceId, StringComparison.Ordinal))
            {
                Quarantine("refund_invoice_mismatch", "high", refund.TransactionId,
                    "Refund invoiceId does not match the resolved original charge invoiceId.");
            }

            var cumulativeRefundGross = priorRefunded + cumulativeRefundByOriginalId.GetValueOrDefault(refund.OriginalTransactionId);
            if (cumulativeRefundGross > origGross)
            {
                Quarantine("refund_exceeds_original_charge", "high", refund.TransactionId,
                    "Individual or cumulative non-failed refunds exceed the original charge gross amount.");
            }
        }

        var settledPayoutTotal = 0m;
        foreach (var payout in payoutById.Values)
        {
            var itemizedNet = settledNetByPayout.GetValueOrDefault(payout.PayoutId);
            var itemizedCount = settledCountByPayout.GetValueOrDefault(payout.PayoutId);
            if (payout.Status == "settled")
            {
                settledPayoutTotal += payout.NetAmount;
            }

            if (itemizedCount == 0 || itemizedNet != payout.NetAmount)
            {
                Quarantine("payout_itemized_net_mismatch", "high", payout.PayoutId,
                    "Payout netAmount does not match signed settled itemized net across attributed items.");
            }
        }

        EvaluateAccountingEntries(import.AccountingEntries, itemById, prev, curr, Quarantine);
        var bankDepositTotal = EvaluateBankDeposits(import.BankDeposits, payoutById, prev, curr, Quarantine);

        var reconciled = exceptions.Count == 0;
        return new ReconciliationVerificationResult(
            Repo: import.Repo,
            Environment: import.Environment,
            Currency: import.Currency,
            PreviousCutoffUtc: prev,
            CurrentCutoffUtc: curr,
            Status: reconciled ? "reconciled" : "quarantined",
            Reconciled: reconciled,
            Summary: new ReconciliationSummary(
                SettledProcessorItemCount: settledCount,
                PendingProcessorItemCount: pendingCount,
                SettledSignedItemizedNet: settledSignedNetTotal,
                SettledPayoutTotal: settledPayoutTotal,
                BankDepositTotal: bankDepositTotal,
                OpenDisputeCount: openDisputeCount,
                QuarantinedExceptionCount: exceptions.Count),
            QuarantinedExceptions: exceptions);
    }

    private static void ValidateItemWindow(
        DateTimeOffset timestampUtc,
        bool carriedForward,
        DateTimeOffset prev,
        DateTimeOffset curr,
        string referenceId,
        Action<string, string, string, string> quarantine)
    {
        if (carriedForward)
        {
            if (timestampUtc > prev)
            {
                quarantine("invalid_carried_forward_window", "medium", referenceId,
                    "Carried-forward item must originate on or before previousCutoffUtc.");
            }
        }
        else if (timestampUtc <= prev || timestampUtc > curr)
        {
            quarantine("out_of_window_activity", "high", referenceId,
                "Activity timestamp falls outside (previousCutoffUtc, currentCutoffUtc].");
        }
    }

    private static void EvaluateAccountingEntries(
        IReadOnlyList<AccountingLedgerEntry> entries,
        Dictionary<string, ProcessorItemizedRow> itemById,
        DateTimeOffset prev,
        DateTimeOffset curr,
        Action<string, string, string, string> quarantine)
    {
        var entriesById = new Dictionary<string, AccountingLedgerEntry>(StringComparer.Ordinal);
        var entriesByProcessorTxn = new Dictionary<string, List<AccountingLedgerEntry>>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            if (!entriesById.TryAdd(entry.EntryId, entry))
            {
                quarantine("duplicate_accounting_entry", "high", entry.EntryId, "Duplicate accounting ledger entryId.");
                continue;
            }

            if (entry.Currency != "USD")
            {
                quarantine("currency_mismatch", "high", entry.EntryId, "Accounting ledger entry currency must be USD.");
            }

            ValidateItemWindow(entry.PostedAtUtc.ToUniversalTime(), entry.CarriedForward, prev, curr, entry.EntryId, quarantine);

            if (entry.InvoiceId is null &&
                entry.Kind is "open_invoice" or "invoice_payment" or "credit_memo" or "reversal")
            {
                quarantine("missing_invoice_reference", "high", entry.EntryId,
                    $"Accounting {entry.Kind} entry requires an opaque invoiceId reference.");
            }

            if (entry.Kind == "invoice_payment")
            {
                if (entry.InvoiceAmountDue is null)
                {
                    quarantine("missing_invoice_amount_due", "high", entry.EntryId,
                        "Accounting invoice_payment entry must include invoiceAmountDue so partial payments cannot bypass quarantine.");
                }
                else if (entry.GrossAmount < entry.InvoiceAmountDue.Value && !entry.AuthorizedMilestonePartial)
                {
                    quarantine("unauthorized_partial_payment", "high", entry.EntryId,
                        "Partial invoice payment requires explicit SOW milestone authorization and CPA/owner review.");
                }
            }

            if (entry.ProcessorTransactionId is null)
            {
                if (entry.Kind != "open_invoice")
                {
                    quarantine("unmatched_accounting_entry", "high", entry.EntryId,
                        "Non-open accounting entry must reference a processorTransactionId.");
                }
                continue;
            }

            if (!itemById.TryGetValue(entry.ProcessorTransactionId, out var linkedItem))
            {
                quarantine("unmatched_accounting_entry", "high", entry.EntryId,
                    "Accounting entry references an unknown processorTransactionId.");
                continue;
            }

            if (!entriesByProcessorTxn.TryGetValue(entry.ProcessorTransactionId, out var list))
            {
                list = [];
                entriesByProcessorTxn[entry.ProcessorTransactionId] = list;
            }
            list.Add(entry);

            if (entry.Kind == "reversal" &&
                (linkedItem.Kind != "ach_return" || !linkedItem.PriorChargeSettled || linkedItem.Status != "settled"))
            {
                quarantine("false_ledger_reversal_on_unsettled_ach", "high", entry.EntryId,
                    "Ledger reversal entry is prohibited for unsettled/pending ACH returns or non-settled items because no settled receipt was posted.");
            }
            else if (linkedItem.Status != "settled" && entry.Kind != "open_invoice")
            {
                if (entry.Kind == "invoice_payment")
                {
                    quarantine("premature_unsettled_payment_posting", "high", entry.EntryId,
                        "Pending or failed processor charge must not be posted as a settled invoice_payment in accounting.");
                }
                else
                {
                    quarantine("unsettled_processor_accounting_posting", "high", entry.EntryId,
                        $"Unsettled processor {linkedItem.Kind} ({linkedItem.Status}) must not have a posted {entry.Kind} accounting entry.");
                }
            }
            else if (linkedItem.Status != "settled" &&
                     entry.Kind == "open_invoice" &&
                     linkedItem.InvoiceId is not null &&
                     !string.Equals(entry.InvoiceId, linkedItem.InvoiceId, StringComparison.Ordinal))
            {
                quarantine("accounting_amount_or_kind_mismatch", "high", entry.EntryId,
                    "Open invoice entry invoiceId does not match linked pending or failed processor item invoiceId.");
            }
        }

        foreach (var item in itemById.Values.Where(candidate => candidate.Status == "settled"))
        {
            var posted = entriesByProcessorTxn.TryGetValue(item.TransactionId, out var group)
                ? group.Where(candidate => candidate.Kind != "open_invoice").ToList()
                : [];

            if (posted.Count == 0)
            {
                if (item.Kind == "ach_return" && !item.PriorChargeSettled && item.Gross == 0m && item.Fee == 0m)
                {
                    continue;
                }

                quarantine("missing_accounting_entry", "high", item.TransactionId,
                    $"Settled processor {item.Kind} has no matching accounting ledger entry.");
                continue;
            }

            if (posted.Count > 1)
            {
                quarantine("duplicate_accounting_match", "high", item.TransactionId,
                    $"Settled processor {item.Kind} matched multiple accounting ledger entries.");
                continue;
            }

            var matched = posted[0];
            if (item.Kind == "refund" && item.RetainsOriginalFee && matched.FeeExpense > item.Fee)
            {
                quarantine("refund_double_fee_subtraction", "high", matched.EntryId,
                    "Accounting credit memo re-records a retained original processing fee on a refund.");
                continue;
            }

            var expectedKind = ExpectedAccountingKind(item);
            var requiresInvoice = expectedKind is "invoice_payment" or "credit_memo" or "reversal";
            if (matched.Kind != expectedKind ||
                (requiresInvoice && matched.InvoiceId is null) ||
                !string.Equals(matched.InvoiceId, item.InvoiceId, StringComparison.Ordinal) ||
                Math.Abs(item.Gross) != matched.GrossAmount ||
                item.Fee != matched.FeeExpense)
            {
                quarantine("accounting_amount_or_kind_mismatch", "high", matched.EntryId,
                    "Accounting entry kind, invoice reference, gross amount, or fee expense does not match settled processor item.");
            }
        }

        foreach (var pendingCharge in itemById.Values.Where(candidate =>
            candidate.Kind == "charge" && candidate.Status == "pending"))
        {
            var openEntries = entriesByProcessorTxn.TryGetValue(pendingCharge.TransactionId, out var group)
                ? group.Where(candidate => candidate.Kind == "open_invoice").ToList()
                : [];

            if (openEntries.Count == 0)
            {
                quarantine("missing_open_invoice_for_pending_charge", "high", pendingCharge.TransactionId,
                    "Pending processor charge requires a linked open_invoice accounting entry proving Accounts Receivable remains open.");
            }
            else if (openEntries.Count > 1)
            {
                quarantine("duplicate_accounting_match", "high", pendingCharge.TransactionId,
                    "Pending processor charge matched multiple open_invoice accounting entries.");
            }
            else if (!string.Equals(openEntries[0].InvoiceId, pendingCharge.InvoiceId, StringComparison.Ordinal) ||
                     openEntries[0].GrossAmount < pendingCharge.Gross)
            {
                quarantine("accounting_amount_or_kind_mismatch", "high", openEntries[0].EntryId,
                    "Open invoice entry invoiceId or open balance does not cover the pending processor charge.");
            }
        }
    }

    private static string ExpectedAccountingKind(ProcessorItemizedRow item) =>
        item.Kind switch
        {
            "charge" => "invoice_payment",
            "refund" => "credit_memo",
            "dispute" => "dispute_clearing",
            "ach_return" => item.PriorChargeSettled ? "reversal" : "fee_adjustment",
            _ => item.Gross > 0m ? "credit_adjustment" : "fee_adjustment"
        };

    private static decimal EvaluateBankDeposits(
        IReadOnlyList<BankDepositEntry> deposits,
        Dictionary<string, ProcessorPayout> payoutById,
        DateTimeOffset prev,
        DateTimeOffset curr,
        Action<string, string, string, string> quarantine)
    {
        var depositById = new Dictionary<string, BankDepositEntry>(StringComparer.Ordinal);
        var depositByPayoutId = new Dictionary<string, BankDepositEntry>(StringComparer.Ordinal);
        var bankDepositTotal = 0m;

        foreach (var deposit in deposits)
        {
            if (!depositById.TryAdd(deposit.DepositId, deposit))
            {
                quarantine("duplicate_bank_deposit_reference", "high", deposit.DepositId,
                    "Duplicate bank deposit identifier.");
                continue;
            }

            bankDepositTotal += deposit.Amount;
            if (deposit.Currency != "USD")
            {
                quarantine("currency_mismatch", "high", deposit.DepositId, "Bank deposit currency must be USD.");
            }

            var settledAt = deposit.SettledAtUtc.ToUniversalTime();
            if (settledAt <= prev || settledAt > curr)
            {
                quarantine("out_of_window_activity", "high", deposit.DepositId,
                    "Bank deposit settledAtUtc falls outside (previousCutoffUtc, currentCutoffUtc].");
            }

            if (!depositByPayoutId.TryAdd(deposit.PayoutId, deposit))
            {
                quarantine("duplicate_bank_deposit_reference", "high", deposit.DepositId,
                    $"Multiple bank deposits reference payoutId {deposit.PayoutId}.");
                continue;
            }

            if (!payoutById.TryGetValue(deposit.PayoutId, out var matchedPayout))
            {
                quarantine("unmatched_bank_deposit", "high", deposit.DepositId,
                    "Bank deposit references an unknown payoutId.");
                continue;
            }

            if (matchedPayout.Status != "settled")
            {
                quarantine("bank_deposit_for_in_transit_payout", "high", deposit.DepositId,
                    "Bank deposit matched a payout still marked in_transit.");
            }

            if (deposit.Amount != matchedPayout.NetAmount)
            {
                quarantine("bank_deposit_amount_mismatch", "high", deposit.DepositId,
                    "Bank deposit amount does not match settled payout netAmount.");
            }

            if (settledAt < matchedPayout.InitiatedAtUtc.ToUniversalTime())
            {
                quarantine("bank_deposit_before_payout_initiation", "high", deposit.DepositId,
                    "Bank deposit settledAtUtc precedes payout initiatedAtUtc.");
            }
        }

        foreach (var payout in payoutById.Values.Where(candidate =>
            candidate.Status == "settled" && !depositByPayoutId.ContainsKey(candidate.PayoutId)))
        {
            quarantine("missing_bank_deposit_for_payout", "high", payout.PayoutId,
                "Settled processor payout has no matching bank deposit settlement reference.");
        }

        return bankDepositTotal;
    }
}
