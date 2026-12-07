using System.Text;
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
        @"(?:(?<=[.!?])\s+|(?<=[。！？])\s*)(?!\[source:)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NumberLiteralPattern = new(
        @"\d+(?:[.,]\d+)*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AlphabeticWordPattern = new(
        @"[\p{L}-[\u3040-\u30FF\u3400-\u4DBF\u4E00-\u9FFF\uAC00-\uD7AF]][\p{L}\p{M}\p{N}-[\u3040-\u30FF\u3400-\u4DBF\u4E00-\u9FFF\uAC00-\uD7AF]]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CjkContentRunPattern = new(
        @"[\u30A0-\u30FF\u3400-\u4DBF\u4E00-\u9FFF\uAC00-\uD7AF]{2,}",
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

    private static readonly HashSet<string> NegationWords = new(StringComparer.Ordinal)
    {
        "not", "never", "no", "none", "neither", "nor", "without",
        "cannot", "cant", "wont", "isnt", "arent", "doesnt", "dont",
        "didnt", "shouldnt", "mustnt"
    };

    private static readonly string[] CjkNegationSuffixes =
    [
        "ません",
        "ない"
    ];

    private static readonly (string[] PositiveWords, string[] PositiveCjk, string[] NegativeWords, string[] NegativeCjk)[] PolarityPairs =
    [
        (
            ["enable", "enabled", "enables", "enabling"],
            ["有効"],
            ["disable", "disabled", "disables", "disabling"],
            ["無効"]
        ),
        (
            ["allow", "allowed", "allows", "allowing", "permit", "permitted", "permits", "permitting"],
            ["許可"],
            ["deny", "denied", "denies", "denying", "block", "blocked", "blocks", "blocking", "prohibit", "prohibited", "prohibits", "forbid", "forbidden", "forbids"],
            ["禁止", "拒否"]
        ),
        (
            ["public", "publicly", "external", "externally"],
            ["公開"],
            ["private", "privately", "internal", "internally"],
            ["非公開"]
        ),
        (
            ["true"],
            [],
            ["false"],
            []
        ),
        (
            ["encrypted", "encryption"],
            ["暗号化"],
            ["unencrypted", "plaintext", "cleartext"],
            ["平文"]
        ),
        (
            ["readonly"],
            [],
            ["writable", "readwrite"],
            []
        )
    ];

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

        var sanitizedSources = new List<string>(citedDocs.Count);
        var sourceNumbers = new HashSet<string>(StringComparer.Ordinal);
        var sourceTokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var doc in citedDocs)
        {
            var sanitized = PromptInjectionGuard.SanitizeText(doc.Content);
            sanitizedSources.Add(sanitized);
            sourceNumbers.UnionWith(ExtractNumericLiterals(sanitized));
            sourceTokens.UnionWith(ExtractMeaningfulTokens(sanitized));
        }

        if (claimNumbers.Any(number => !sourceNumbers.Contains(number)))
        {
            return false;
        }

        var overlap = claimTokens.Count(sourceTokens.Contains);
        var lexicallySupported = overlap * 2 >= claimTokens.Count || (claimTokens.Count >= 2 && overlap >= 2);
        return lexicallySupported
            && !HasPolarityOrNegationContradiction(claimWithoutCitations, claimTokens, sanitizedSources);
    }

    private static bool HasPolarityOrNegationContradiction(
        string claimWithoutCitations,
        HashSet<string> claimTokens,
        IReadOnlyList<string> sanitizedSources)
    {
        var claimNormalized = NormalizeTextForTokens(claimWithoutCitations);
        var claimWords = ExtractSurfaceWords(claimNormalized);
        var coreClaimTokens = claimTokens
            .Where(token => !NegationWords.Contains(token))
            .ToHashSet(StringComparer.Ordinal);

        var supportingUnits = new List<string>();
        if (coreClaimTokens.Count > 0)
        {
            foreach (var source in sanitizedSources)
            {
                foreach (var sentence in ExtractClaimSegments(source))
                {
                    var sentenceTokens = ExtractMeaningfulTokens(sentence);
                    var matchedCore = coreClaimTokens.Count(sentenceTokens.Contains);
                    if (matchedCore * 2 >= coreClaimTokens.Count)
                    {
                        supportingUnits.Add(sentence);
                    }
                }
            }
        }

        if (supportingUnits.Count == 0)
        {
            supportingUnits.Add(string.Join(" ", sanitizedSources));
        }

        var combinedSupportNorm = NormalizeTextForTokens(string.Join(" ", supportingUnits));
        var combinedSupportWords = ExtractSurfaceWords(combinedSupportNorm);

        foreach (var (posWords, posCjk, negWords, negCjk) in PolarityPairs)
        {
            var claimPos = MatchesPole(claimWords, claimNormalized, posWords, posCjk);
            var claimNeg = MatchesPole(claimWords, claimNormalized, negWords, negCjk);
            var srcPos = MatchesPole(combinedSupportWords, combinedSupportNorm, posWords, posCjk);
            var srcNeg = MatchesPole(combinedSupportWords, combinedSupportNorm, negWords, negCjk);

            if ((claimPos && !srcPos && srcNeg) || (claimNeg && !srcNeg && srcPos))
            {
                return true;
            }
        }

        var claimNegated = HasNegationMarker(claimWords, claimNormalized);
        return !supportingUnits.Any(unit =>
        {
            var unitNorm = NormalizeTextForTokens(unit);
            return HasNegationMarker(ExtractSurfaceWords(unitNorm), unitNorm) == claimNegated;
        });
    }

    private static bool MatchesPole(
        HashSet<string> surfaceWords,
        string normalizedText,
        string[] words,
        string[] cjkMarkers)
    {
        if (words.Any(surfaceWords.Contains))
        {
            return true;
        }

        if (cjkMarkers.Length == 0)
        {
            return false;
        }

        var scrubbedText = normalizedText.Replace("非公開", "\uE000", StringComparison.Ordinal);
        foreach (var marker in cjkMarkers)
        {
            var target = marker == "非公開" ? "\uE000" : marker;
            if (scrubbedText.Contains(target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNegationMarker(HashSet<string> surfaceWords, string normalizedText) =>
        surfaceWords.Overlaps(NegationWords)
        || CjkNegationSuffixes.Any(suffix => normalizedText.Contains(suffix, StringComparison.Ordinal));

    private static string NormalizeTextForTokens(string text) =>
        text.Normalize(NormalizationForm.FormKC)
            .Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("\u2019", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();

    private static HashSet<string> ExtractSurfaceWords(string normalizedLower) =>
        AlphabeticWordPattern
            .Matches(normalizedLower)
            .Select(match => match.Value)
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> ExtractNumericLiterals(string text) =>
        NumberLiteralPattern
            .Matches(text)
            .Select(match => match.Value.Replace(",", string.Empty, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> ExtractMeaningfulTokens(string text)
    {
        var normalized = NormalizeTextForTokens(text);
        var tokens = ExtractSurfaceWords(normalized)
            .Where(token => !StopWords.Contains(token))
            .ToHashSet(StringComparer.Ordinal);

        foreach (Match match in CjkContentRunPattern.Matches(normalized))
        {
            var run = match.Value;
            for (var i = 0; i <= run.Length - 2; i++)
            {
                tokens.Add(run.Substring(i, 2));
            }
        }

        return tokens;
    }

    public static CitedRagAnswer Refused(
        RagRefusalReason reason,
        QuotaDenialReason quotaDenial = QuotaDenialReason.None) =>
        new(false, InsufficientEvidenceMessage, [], reason, quotaDenial);
}
