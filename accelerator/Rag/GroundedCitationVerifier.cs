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
        @"(?:(?<=[.!?])\s+|(?<=[。！？])\s*)(?!\s*\[source:)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ClauseSplitPattern = new(
        @"(?:[;:]|,\s+|、|\b(?:and|but|while|whereas|yet)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NegationBridgeWords = new(StringComparer.Ordinal)
    {
        "a", "an", "any", "are", "be", "been", "being", "ever", "is", "the", "to", "was", "were"
    };

    private static readonly HashSet<string> LeadingPrepositions = new(StringComparer.Ordinal)
    {
        "across", "after", "at", "before", "by", "during", "for", "from",
        "in", "into", "on", "through", "under", "with", "without"
    };

    private static readonly HashSet<string> ClauseAuxiliaries = new(StringComparer.Ordinal)
    {
        "are", "be", "can", "could", "did", "do", "does", "had", "has",
        "have", "is", "may", "might", "must", "should", "was", "were", "will", "would"
    };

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

    private static readonly HashSet<string> PredicateNegationWords = new(StringComparer.Ordinal)
    {
        "not", "never", "no", "none", "neither", "nor",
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

    private sealed record ClauseSemantics(
        HashSet<string> AllTokens,
        HashSet<string> AnchorTokens,
        (bool HasPos, bool HasNeg)[] AxisPoles,
        bool UnconsumedNegation,
        HashSet<string> WithoutScopedTokens);

    private static bool HasPolarityOrNegationContradiction(
        string claimWithoutCitations,
        HashSet<string> claimTokens,
        IReadOnlyList<string> sanitizedSources)
    {
        _ = claimTokens;
        var sourceClauses = sanitizedSources
            .SelectMany(SplitIntoClauses)
            .Select(AnalyzeClause)
            .Where(clause => clause.AllTokens.Count > 0)
            .ToArray();
        if (sourceClauses.Length == 0)
        {
            return true;
        }

        var fullSourceSemantics = AnalyzeClause(string.Join(" ", sanitizedSources));
        var claimClauses = SplitIntoClauses(claimWithoutCitations)
            .Select(AnalyzeClause)
            .Where(clause => clause.AllTokens.Count > 0)
            .ToArray();

        foreach (var claimClause in claimClauses)
        {
            var probeTokens = claimClause.AnchorTokens.Count > 0
                ? claimClause.AnchorTokens
                : claimClause.AllTokens;

            var scored = sourceClauses
                .Select(src => (Clause: src, Score: probeTokens.Count(src.AllTokens.Contains)))
                .Where(entry => entry.Score > 0)
                .ToArray();
            if (scored.Length == 0)
            {
                return true;
            }

            var maxScore = scored.Max(entry => entry.Score);
            var bestClauses = scored
                .Where(entry => entry.Score == maxScore)
                .Select(entry => entry.Clause)
                .ToArray();

            for (var axis = 0; axis < PolarityPairs.Length; axis++)
            {
                var (claimPos, claimNeg) = claimClause.AxisPoles[axis];
                if (!claimPos && !claimNeg)
                {
                    continue;
                }

                // Fail closed if a single unsplit clause still mixes opposite poles on the same axis.
                if (claimPos && claimNeg)
                {
                    return true;
                }

                var bestWithAxis = bestClauses
                    .Where(src => src.AxisPoles[axis].HasPos || src.AxisPoles[axis].HasNeg)
                    .ToArray();

                if (bestWithAxis.Length > 0)
                {
                    if (claimPos && bestWithAxis.Any(src => !src.AxisPoles[axis].HasPos || src.AxisPoles[axis].HasNeg))
                    {
                        return true;
                    }

                    if (claimNeg && bestWithAxis.Any(src => !src.AxisPoles[axis].HasNeg || src.AxisPoles[axis].HasPos))
                    {
                        return true;
                    }
                }
                else
                {
                    var (fullPos, fullNeg) = fullSourceSemantics.AxisPoles[axis];
                    if ((claimPos && !fullPos && fullNeg) || (claimNeg && !fullNeg && fullPos))
                    {
                        return true;
                    }
                }
            }

            if (bestClauses.Any(src => src.UnconsumedNegation != claimClause.UnconsumedNegation))
            {
                return true;
            }

            if (claimClause.WithoutScopedTokens.Any(tok => !bestClauses.Any(src => src.WithoutScopedTokens.Contains(tok))))
            {
                return true;
            }

            if (bestClauses.Any(src => src.WithoutScopedTokens.Any(tok =>
                    claimClause.AllTokens.Contains(tok) && !claimClause.WithoutScopedTokens.Contains(tok))))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> SplitIntoClauses(string text)
    {
        var clauses = new List<string>();
        foreach (var rawParts in ExtractClaimSegments(text).Select(sentence =>
                     ClauseSplitPattern
                         .Split(sentence)
                         .Select(part => part.Trim())
                         .Where(part => part.Length > 0)
                         .ToArray()))
        {
            string? pendingShort = null;
            foreach (var part in rawParts)
            {
                var merged = pendingShort is null ? part : $"{pendingShort} {part}";
                if (!IsStandaloneClauseFragment(merged))
                {
                    pendingShort = merged;
                    continue;
                }

                clauses.Add(merged);
                pendingShort = null;
            }

            if (pendingShort is not null)
            {
                if (clauses.Count > 0)
                {
                    clauses[^1] = $"{clauses[^1]} {pendingShort}";
                }
                else
                {
                    clauses.Add(pendingShort);
                }
            }
        }

        return clauses;
    }

    private static bool IsStandaloneClauseFragment(string candidate)
    {
        var normalized = NormalizeTextForTokens(candidate);
        if (ExtractBaseTokens(normalized).Count < 2)
        {
            return false;
        }

        var words = AlphabeticWordPattern
            .Matches(normalized)
            .Select(match => match.Value)
            .ToArray();
        if (words.Length > 0 && LeadingPrepositions.Contains(words[0]))
        {
            return words.Any(word =>
                ClauseAuxiliaries.Contains(word)
                || PredicateNegationWords.Contains(word)
                || IsPolarityWord(word));
        }

        return true;
    }

    private static bool IsPolarityWord(string word) =>
        PolarityPairs.Any(pair =>
            pair.PositiveWords.Contains(word, StringComparer.Ordinal)
            || pair.NegativeWords.Contains(word, StringComparer.Ordinal));

    private static ClauseSemantics AnalyzeClause(string clause)
    {
        var normalized = NormalizeTextForTokens(clause);
        var orderedWords = AlphabeticWordPattern
            .Matches(normalized)
            .Select(match => match.Value)
            .ToArray();

        var withoutScoped = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < orderedWords.Length; i++)
        {
            if (string.Equals(orderedWords[i], "without", StringComparison.Ordinal))
            {
                for (var j = i + 1; j < Math.Min(orderedWords.Length, i + 3); j++)
                {
                    if (!StopWords.Contains(orderedWords[j]) && !PredicateNegationWords.Contains(orderedWords[j]))
                    {
                        withoutScoped.Add(orderedWords[j]);
                    }
                }
            }
        }

        var (axisPoles, unconsumedNegation, polarityWordSet) = ComputeClausePolarityProfile(normalized, orderedWords);

        var allTokens = ExtractBaseTokens(normalized);
        AppendCanonicalPoleTokens(allTokens, axisPoles);

        var anchorTokens = ExtractBaseTokens(normalized)
            .Where(tok => !PredicateNegationWords.Contains(tok)
                && !string.Equals(tok, "without", StringComparison.Ordinal)
                && !polarityWordSet.Contains(tok))
            .ToHashSet(StringComparer.Ordinal);

        return new ClauseSemantics(allTokens, anchorTokens, axisPoles, unconsumedNegation, withoutScoped);
    }

    private static ((bool HasPos, bool HasNeg)[] AxisPoles, bool UnconsumedNegation, HashSet<string> PolarityWords) ComputeClausePolarityProfile(
        string normalized,
        string[] orderedWords)
    {
        var consumedNegations = new HashSet<int>();
        var axisPoles = new (bool HasPos, bool HasNeg)[PolarityPairs.Length];
        var polarityWordSet = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (posWords, _, negWords, _) in PolarityPairs)
        {
            polarityWordSet.UnionWith(posWords);
            polarityWordSet.UnionWith(negWords);
        }

        for (var i = 0; i < orderedWords.Length; i++)
        {
            var word = orderedWords[i];
            for (var axis = 0; axis < PolarityPairs.Length; axis++)
            {
                var (posWords, _, negWords, _) = PolarityPairs[axis];
                var isPosWord = posWords.Contains(word, StringComparer.Ordinal);
                var isNegWord = !isPosWord && negWords.Contains(word, StringComparer.Ordinal);
                if (!isPosWord && !isNegWord)
                {
                    continue;
                }

                var negIdx = TryBindPrecedingNegation(orderedWords, i, consumedNegations);
                var effectivePos = negIdx >= 0 ? isNegWord : isPosWord;
                var current = axisPoles[axis];
                axisPoles[axis] = effectivePos
                    ? (true, current.HasNeg)
                    : (current.HasPos, true);
            }
        }

        var scrubbedCjk = normalized.Replace("非公開", "\uE000", StringComparison.Ordinal);
        var cjkClauseNegated = CjkNegationSuffixes.Any(suffix => scrubbedCjk.Contains(suffix, StringComparison.Ordinal));
        var consumedCjkNegation = false;

        for (var axis = 0; axis < PolarityPairs.Length; axis++)
        {
            var (_, posCjk, _, negCjk) = PolarityPairs[axis];
            var (posHit, posNegatedHit) = EvaluateCjkMarkers(scrubbedCjk, posCjk);
            var (negHit, negNegatedHit) = EvaluateCjkMarkers(scrubbedCjk, negCjk);
            if (posNegatedHit || negNegatedHit)
            {
                consumedCjkNegation = true;
            }

            var current = axisPoles[axis];
            axisPoles[axis] = (
                current.HasPos || posHit || negNegatedHit,
                current.HasNeg || negHit || posNegatedHit);
        }

        var unconsumedAlphaNegation = orderedWords
            .Select((word, idx) => (Word: word, Index: idx))
            .Any(item => PredicateNegationWords.Contains(item.Word) && !consumedNegations.Contains(item.Index));
        var unconsumedNegation = unconsumedAlphaNegation || (cjkClauseNegated && !consumedCjkNegation);

        return (axisPoles, unconsumedNegation, polarityWordSet);
    }

    private static int TryBindPrecedingNegation(
        string[] orderedWords,
        int targetIndex,
        HashSet<int> consumedNegations)
    {
        var minIndex = Math.Max(0, targetIndex - 3);
        for (var i = targetIndex - 1; i >= minIndex; i--)
        {
            var candidate = orderedWords[i];
            if (PredicateNegationWords.Contains(candidate))
            {
                if (consumedNegations.Add(i))
                {
                    return i;
                }

                return -1;
            }

            if (!NegationBridgeWords.Contains(candidate))
            {
                return -1;
            }
        }

        return -1;
    }

    private static (bool UnnegatedHit, bool NegatedHit) EvaluateCjkMarkers(
        string scrubbedText,
        string[] cjkMarkers)
    {
        bool unnegated = false;
        bool negated = false;
        foreach (var target in cjkMarkers
                     .Select(marker => marker == "非公開" ? "\uE000" : marker)
                     .Where(target => scrubbedText.Contains(target, StringComparison.Ordinal)))
        {
            if (Regex.IsMatch(
                    scrubbedText,
                    $@"{Regex.Escape(target)}(?:さ?れ|し|では|じゃ|で)?(?:は)?(?:あり)?(?:ません|ない)",
                    RegexOptions.CultureInvariant))
            {
                negated = true;
            }
            else
            {
                unnegated = true;
            }
        }

        return (unnegated, negated);
    }

    private static void AppendCanonicalPoleTokens(
        HashSet<string> tokens,
        (bool HasPos, bool HasNeg)[] axisPoles)
    {
        for (var axis = 0; axis < axisPoles.Length; axis++)
        {
            if (axisPoles[axis].HasPos)
            {
                tokens.Add($"__pole_{axis}_pos");
            }

            if (axisPoles[axis].HasNeg)
            {
                tokens.Add($"__pole_{axis}_neg");
            }
        }
    }

    private static string NormalizeTextForTokens(string text) =>
        text.Normalize(NormalizationForm.FormKC)
            .Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("\u2019", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();

    private static HashSet<string> ExtractNumericLiterals(string text) =>
        NumberLiteralPattern
            .Matches(text)
            .Select(match => match.Value.Replace(",", string.Empty, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> ExtractBaseTokens(string normalized)
    {
        var tokens = AlphabeticWordPattern
            .Matches(normalized)
            .Select(match => match.Value)
            .Where(token => !StopWords.Contains(token))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var run in CjkContentRunPattern.Matches(normalized).Select(match => match.Value))
        {
            for (var i = 0; i <= run.Length - 2; i++)
            {
                tokens.Add(run.Substring(i, 2));
            }
        }

        return tokens;
    }

    private static HashSet<string> ExtractMeaningfulTokens(string text)
    {
        var tokens = ExtractBaseTokens(NormalizeTextForTokens(text));
        foreach (var (axisPoles, _, _) in SplitIntoClauses(text).Select(clause =>
                 {
                     var norm = NormalizeTextForTokens(clause);
                     var words = AlphabeticWordPattern.Matches(norm).Select(m => m.Value).ToArray();
                     return ComputeClausePolarityProfile(norm, words);
                 }))
        {
            AppendCanonicalPoleTokens(tokens, axisPoles);
        }

        return tokens;
    }

    public static CitedRagAnswer Refused(
        RagRefusalReason reason,
        QuotaDenialReason quotaDenial = QuotaDenialReason.None) =>
        new(false, InsufficientEvidenceMessage, [], reason, quotaDenial);
}
