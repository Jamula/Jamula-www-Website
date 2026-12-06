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

    private static readonly Regex SentenceSplitPattern = new(
        @"(?<=[.!?])\s+(?!\[source:)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NumberLiteralPattern = new(
        @"\d+(?:[.,]\d+)*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex WordTokenPattern = new(
        @"[A-Za-z][A-Za-z0-9]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "an", "and", "are", "as", "at", "be", "been", "being", "by",
        "can", "could", "did", "do", "does", "for", "from", "had", "has",
        "have", "in", "into", "is", "it", "its", "may", "might", "must",
        "of", "on", "or", "our", "should", "that", "the", "their", "them",
        "there", "these", "they", "this", "to", "was", "we", "were", "will",
        "with", "would"
    };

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

        var claims = ExtractClaimSegments(trimmed);
        if (claims.Count == 0)
        {
            return Refused(RagRefusalReason.UngroundedResponse);
        }

        var verifiedCitations = new List<RagCitation>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claim in claims)
        {
            var citedKeys = CitationTagPattern
                .Matches(claim)
                .Select(match => match.Groups[1].Value)
                .ToArray();
            if (citedKeys.Length == 0)
            {
                return Refused(RagRefusalReason.UngroundedResponse);
            }

            var citedDocs = new List<ConnectorDocument>(citedKeys.Length);
            foreach (var key in citedKeys)
            {
                if (!authorizedSources.TryGetValue(key, out var document))
                {
                    // Fail closed when the model fabricates or cites any non-retrieved/unauthorized source.
                    return Refused(RagRefusalReason.UngroundedResponse);
                }

                citedDocs.Add(document);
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

            if (!IsClaimSupportedBySources(claim, citedDocs))
            {
                return Refused(RagRefusalReason.UngroundedResponse);
            }
        }

        return new CitedRagAnswer(true, trimmed, verifiedCitations, RagRefusalReason.None);
    }

    private static List<string> ExtractClaimSegments(string text)
    {
        var segments = new List<string>();
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            foreach (var sentence in SentenceSplitPattern.Split(line))
            {
                var candidate = sentence.Trim();
                if (candidate.Length > 0)
                {
                    segments.Add(candidate);
                }
            }
        }

        return segments;
    }

    private static bool IsClaimSupportedBySources(string claim, IReadOnlyList<ConnectorDocument> citedDocs)
    {
        var claimWithoutCitations = CitationTagPattern.Replace(claim, " ");
        var claimNumbers = ExtractNumericLiterals(claimWithoutCitations);
        var claimTokens = ExtractMeaningfulTokens(claimWithoutCitations);
        if (claimTokens.Count == 0)
        {
            return false;
        }

        var sourceNumbers = new HashSet<string>(StringComparer.Ordinal);
        var sourceTokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var doc in citedDocs)
        {
            var sanitized = PromptInjectionGuard.SanitizeText(doc.Content);
            sourceNumbers.UnionWith(ExtractNumericLiterals(sanitized));
            sourceTokens.UnionWith(ExtractMeaningfulTokens(sanitized));
        }

        if (claimNumbers.Any(number => !sourceNumbers.Contains(number)))
        {
            return false;
        }

        var overlap = claimTokens.Count(sourceTokens.Contains);
        return overlap * 2 >= claimTokens.Count || (claimTokens.Count >= 2 && overlap >= 2);
    }

    private static HashSet<string> ExtractNumericLiterals(string text) =>
        NumberLiteralPattern
            .Matches(text)
            .Select(match => match.Value.Replace(",", string.Empty, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> ExtractMeaningfulTokens(string text) =>
        WordTokenPattern
            .Matches(text)
            .Select(match => match.Value.ToLowerInvariant())
            .Where(token => !StopWords.Contains(token))
            .ToHashSet(StringComparer.Ordinal);

    public static CitedRagAnswer Refused(
        RagRefusalReason reason,
        QuotaDenialReason quotaDenial = QuotaDenialReason.None) =>
        new(false, InsufficientEvidenceMessage, [], reason, quotaDenial);
}
