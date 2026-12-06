using System.Text.RegularExpressions;
using JamulaAccelerator.Connectors;

namespace JamulaAccelerator.Rag;

public enum RagRefusalReason
{
    None,
    Unauthorized,
    InvalidQuery,
    PromptInjectionDetected,
    QuotaOrKillSwitch,
    NoAuthorizedSources,
    UngroundedResponse
}

public sealed record RagCitation(
    string CitationKey,
    string ProviderId,
    string SourceId,
    string Title,
    string Version,
    string CanonicalUri,
    string AclFingerprint);

public sealed record CitedRagAnswer(
    bool Answered,
    string Text,
    IReadOnlyList<RagCitation> Citations,
    RagRefusalReason RefusalReason,
    QuotaDenialReason QuotaDenial = QuotaDenialReason.None);

public static class GroundedCitationVerifier
{
    public const string InsufficientEvidenceMessage =
        "Insufficient authorized evidence to provide a verified cited answer.";

    private static readonly Regex CitationTagPattern = new(
        @"\[source:([A-Za-z0-9._:\-]+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static CitedRagAnswer Verify(
        string? rawModelOutput,
        IReadOnlyDictionary<string, ConnectorDocument> authorizedSources,
        string requestNonce)
    {
        ArgumentNullException.ThrowIfNull(authorizedSources);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestNonce);

        var trimmed = rawModelOutput?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return Refused(RagRefusalReason.UngroundedResponse);
        }

        if (trimmed.Contains(requestNonce, StringComparison.Ordinal)
            || PromptInjectionGuard.ContainsInjectionDirective(trimmed))
        {
            return Refused(RagRefusalReason.PromptInjectionDetected);
        }

        var matches = CitationTagPattern.Matches(trimmed);
        if (matches.Count == 0)
        {
            return Refused(RagRefusalReason.UngroundedResponse);
        }

        var verifiedCitations = new List<RagCitation>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in matches)
        {
            var key = match.Groups[1].Value;
            if (!authorizedSources.TryGetValue(key, out var document))
            {
                // Fail closed when the model fabricates or cites any non-retrieved/unauthorized source.
                return Refused(RagRefusalReason.UngroundedResponse);
            }

            if (seen.Add(key))
            {
                verifiedCitations.Add(new RagCitation(
                    key,
                    document.Metadata.ProviderId,
                    document.Metadata.SourceId,
                    document.Metadata.Title,
                    document.Metadata.Version,
                    document.Metadata.CanonicalUri,
                    document.AclFingerprint));
            }
        }

        return new CitedRagAnswer(true, trimmed, verifiedCitations, RagRefusalReason.None);
    }

    public static CitedRagAnswer Refused(
        RagRefusalReason reason,
        QuotaDenialReason quotaDenial = QuotaDenialReason.None) =>
        new(false, InsufficientEvidenceMessage, [], reason, quotaDenial);
}
