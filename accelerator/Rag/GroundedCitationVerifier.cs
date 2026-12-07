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

    private static readonly Regex PrimaryClauseSplitPattern = new(
        @"(?:[;:]|,\s+|、|(?<=ます|です|せん|ない)が|\b(?:but|while|whereas|yet|because|unless|although|though|when|whenever|if)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AndSplitPattern = new(
        @"\band\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ContractedNotPattern = new(
        @"n['\u2019]t\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CjkNegationSpanPattern = new(
        @"(?:ません|ない)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NegationBridgeWords = new(StringComparer.Ordinal)
    {
        "a", "an", "any", "are", "be", "been", "being", "ever", "is", "the", "to", "was", "were"
    };

    private static readonly HashSet<string> LeadingPrepositions = new(StringComparer.Ordinal)
    {
        "across", "after", "at", "before", "by", "during", "for", "from",
        "in", "into", "on", "through", "under", "with", "without"
    };

    private static readonly HashSet<string> PhraseBoundaryWords = new(StringComparer.Ordinal)
    {
        "and", "because", "but", "if", "or", "that", "unless", "when", "where", "which", "while", "who"
    };

    private static readonly HashSet<string> VerbPolarityWords = new(StringComparer.Ordinal)
    {
        "allow", "allowing", "allows", "block", "blocking", "blocks",
        "denies", "deny", "denying", "disable", "disables", "disabling",
        "enable", "enables", "enabling", "forbid", "forbids",
        "permit", "permits", "permitting", "prohibit", "prohibits"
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

    private sealed record PolarityOccurrence(
        int Axis,
        bool EffectivePos,
        string? GovernedTarget);

    private sealed record ClauseSemantics(
        HashSet<string> AllTokens,
        HashSet<string> AnchorTokens,
        HashSet<string> SubjectTokens,
        HashSet<string> RawSubjectWords,
        IReadOnlyList<PolarityOccurrence> Occurrences,
        int UnconsumedNegationCount,
        HashSet<string> UnconsumedNegatedTargets,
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
            var tiedBest = scored
                .Where(entry => entry.Score == maxScore)
                .Select(entry => entry.Clause)
                .ToArray();

            // Break ties using pre-predicate subject words (including modifiers like 'public' vs 'private' access).
            var bestClauses = tiedBest;
            if (tiedBest.Length > 1 && claimClause.RawSubjectWords.Count > 0)
            {
                var maxSubjectScore = tiedBest.Max(src => claimClause.RawSubjectWords.Count(src.RawSubjectWords.Contains));
                if (maxSubjectScore > 0)
                {
                    bestClauses = tiedBest
                        .Where(src => claimClause.RawSubjectWords.Count(src.RawSubjectWords.Contains) == maxSubjectScore)
                        .ToArray();
                }
            }

            var hasSecurityAssertion = claimClause.Occurrences.Count > 0
                || claimClause.UnconsumedNegationCount > 0
                || claimClause.WithoutScopedTokens.Count > 0;

            // Require explicit subject/role alignment whenever a claim clause asserts polarity or negation.
            if (hasSecurityAssertion
                && claimClause.SubjectTokens.Count > 0
                && bestClauses.Any(src => !claimClause.SubjectTokens.IsSubsetOf(src.AllTokens)))
            {
                return true;
            }

            foreach (var claimOcc in claimClause.Occurrences)
            {
                if (bestClauses.Any(src => !SupportsPolarityOccurrence(src.Occurrences, claimOcc)))
                {
                    return true;
                }
            }

            if (bestClauses.Any(src =>
                    src.UnconsumedNegationCount != claimClause.UnconsumedNegationCount
                    || !src.UnconsumedNegatedTargets.SetEquals(claimClause.UnconsumedNegatedTargets)))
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

    private static bool SupportsPolarityOccurrence(
        IReadOnlyList<PolarityOccurrence> sourceOccurrences,
        PolarityOccurrence claimOccurrence)
    {
        var sameAxis = sourceOccurrences
            .Where(occ => occ.Axis == claimOccurrence.Axis)
            .ToArray();
        if (sameAxis.Length == 0)
        {
            return false;
        }

        if (claimOccurrence.GovernedTarget is not null)
        {
            var sameTarget = sameAxis
                .Where(occ => string.Equals(occ.GovernedTarget, claimOccurrence.GovernedTarget, StringComparison.Ordinal))
                .ToArray();
            if (sameTarget.Length > 0)
            {
                return sameTarget.All(occ => occ.EffectivePos == claimOccurrence.EffectivePos);
            }

            if (sameAxis.All(occ => occ.GovernedTarget is not null))
            {
                return false;
            }
        }

        return sameAxis.All(occ => occ.EffectivePos == claimOccurrence.EffectivePos);
    }

    private static List<string> SplitIntoClauses(string text)
    {
        var primaryClauses = new List<string>();
        foreach (var rawParts in ExtractClaimSegments(text).Select(sentence =>
                     PrimaryClauseSplitPattern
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

                primaryClauses.Add(merged);
                pendingShort = null;
            }

            if (pendingShort is not null)
            {
                if (primaryClauses.Count > 0)
                {
                    primaryClauses[^1] = $"{primaryClauses[^1]} {pendingShort}";
                }
                else
                {
                    primaryClauses.Add(pendingShort);
                }
            }
        }

        return primaryClauses
            .SelectMany(ExpandCoordinatedAndClauses)
            .ToList();
    }

    private static IEnumerable<string> ExpandCoordinatedAndClauses(string clause)
    {
        var parts = AndSplitPattern
            .Split(clause)
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .ToArray();
        if (parts.Length <= 1)
        {
            return [clause];
        }

        var results = new List<string>();
        var pendingSubjects = new List<string>();
        string? lastSubjectPhrase = null;

        for (var i = 0; i < parts.Length; i++)
        {
            var current = parts[i];
            if (!HasPredicateIndicator(current))
            {
                if (results.Count > 0 && i == parts.Length - 1)
                {
                    results[^1] = $"{results[^1]} and {current}";
                }
                else
                {
                    pendingSubjects.Add(current);
                }

                continue;
            }

            if (pendingSubjects.Count > 0 && TrySplitSubjectAndPredicate(current, out var currentSubject, out var sharedPredicate))
            {
                foreach (var subj in pendingSubjects)
                {
                    results.Add($"{subj} {sharedPredicate}");
                }

                results.Add($"{currentSubject} {sharedPredicate}");
                lastSubjectPhrase = currentSubject;
                pendingSubjects.Clear();
            }
            else if (pendingSubjects.Count > 0)
            {
                var combined = $"{string.Join(" and ", pendingSubjects)} and {current}";
                results.Add(combined);
                if (TrySplitSubjectAndPredicate(combined, out var combSubj, out _))
                {
                    lastSubjectPhrase = combSubj;
                }

                pendingSubjects.Clear();
            }
            else if (StartsWithPredicateHead(current) && !string.IsNullOrEmpty(lastSubjectPhrase))
            {
                // Preserve shared subject across coordinated predicates ('Key Vault allows reads and denies writes').
                results.Add($"{lastSubjectPhrase} {current}");
            }
            else
            {
                results.Add(current);
                if (TrySplitSubjectAndPredicate(current, out var ownSubj, out _))
                {
                    lastSubjectPhrase = ownSubj;
                }
            }
        }

        if (pendingSubjects.Count > 0)
        {
            var joined = string.Join(" and ", pendingSubjects);
            if (results.Count > 0)
            {
                results[^1] = $"{results[^1]} and {joined}";
            }
            else
            {
                results.Add(joined);
            }
        }

        return results;
    }

    private static bool HasPredicateIndicator(string fragment)
    {
        var norm = NormalizeTextForTokens(fragment);
        if (CjkNegationSpanPattern.IsMatch(norm))
        {
            return true;
        }

        var words = AlphabeticWordPattern.Matches(norm).Select(m => m.Value).ToArray();
        return words.Any(word =>
            ClauseAuxiliaries.Contains(word)
            || PredicateNegationWords.Contains(word)
            || string.Equals(word, "without", StringComparison.Ordinal)
            || IsPolarityWord(word));
    }

    private static bool StartsWithPredicateHead(string fragment)
    {
        var norm = NormalizeTextForTokens(fragment);
        var first = AlphabeticWordPattern.Match(norm);
        if (!first.Success)
        {
            return false;
        }

        var word = first.Value;
        return ClauseAuxiliaries.Contains(word)
            || PredicateNegationWords.Contains(word)
            || VerbPolarityWords.Contains(word);
    }

    private static bool TrySplitSubjectAndPredicate(
        string clauseWithPredicate,
        out string subjectPhrase,
        out string predicatePhrase)
    {
        var norm = NormalizeTextForTokens(clauseWithPredicate);
        var matches = AlphabeticWordPattern.Matches(norm);
        for (var i = 0; i < matches.Count; i++)
        {
            var word = matches[i].Value;
            var isHead = ClauseAuxiliaries.Contains(word)
                || PredicateNegationWords.Contains(word)
                || IsPolarityWord(word);
            if (!isHead)
            {
                continue;
            }

            if (i == 0)
            {
                break;
            }

            var splitIndex = matches[i].Index;
            subjectPhrase = norm[..splitIndex].Trim();
            predicatePhrase = norm[splitIndex..].Trim();
            return subjectPhrase.Length > 0 && predicatePhrase.Length > 0;
        }

        subjectPhrase = string.Empty;
        predicatePhrase = string.Empty;
        return false;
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
        var danglingWithoutCount = 0;
        for (var i = 0; i < orderedWords.Length; i++)
        {
            if (!string.Equals(orderedWords[i], "without", StringComparison.Ordinal))
            {
                continue;
            }

            var capturedInPhrase = 0;
            for (var j = i + 1; j < Math.Min(orderedWords.Length, i + 8); j++)
            {
                var nextWord = orderedWords[j];
                if (LeadingPrepositions.Contains(nextWord)
                    || ClauseAuxiliaries.Contains(nextWord)
                    || PredicateNegationWords.Contains(nextWord)
                    || PhraseBoundaryWords.Contains(nextWord))
                {
                    break;
                }

                if (!StopWords.Contains(nextWord))
                {
                    withoutScoped.Add(nextWord);
                    capturedInPhrase++;
                }
            }

            if (capturedInPhrase == 0)
            {
                danglingWithoutCount++;
            }
        }

        var (occurrences, unconsumedNegationCount, unconsumedTargets, polarityWordSet) =
            ComputeClausePolarityProfile(normalized, orderedWords);

        var allTokens = ExtractBaseTokens(normalized);

        var anchorTokens = allTokens
            .Where(tok => !PredicateNegationWords.Contains(tok)
                && !string.Equals(tok, "without", StringComparison.Ordinal)
                && !polarityWordSet.Contains(tok))
            .ToHashSet(StringComparer.Ordinal);

        var (subjectTokens, rawSubjectWords) = ExtractSubjectTokens(orderedWords, polarityWordSet);

        return new ClauseSemantics(
            allTokens,
            anchorTokens,
            subjectTokens,
            rawSubjectWords,
            occurrences,
            unconsumedNegationCount + danglingWithoutCount,
            unconsumedTargets,
            withoutScoped);
    }

    private static (HashSet<string> SubjectTokens, HashSet<string> RawSubjectWords) ExtractSubjectTokens(
        string[] orderedWords,
        HashSet<string> polarityWordSet)
    {
        var subjectTokens = new HashSet<string>(StringComparer.Ordinal);
        var rawSubjectWords = new HashSet<string>(StringComparer.Ordinal);
        if (orderedWords.Length == 0)
        {
            return (subjectTokens, rawSubjectWords);
        }

        var startIndex = 0;
        if (LeadingPrepositions.Contains(orderedWords[0]))
        {
            // Skip leading prepositional adjuncts (for example 'In client environments') to reach the clause subject.
            startIndex = Math.Min(orderedWords.Length, 3);
        }

        var headIndex = -1;
        for (var i = startIndex; i < orderedWords.Length; i++)
        {
            var word = orderedWords[i];
            if (ClauseAuxiliaries.Contains(word) || PredicateNegationWords.Contains(word))
            {
                headIndex = i;
                break;
            }

            // A verb-like polarity token (enables/disables/allows/denies/permits/prohibits/blocks/forbids) also marks predicate start,
            // whereas attributive modifiers ('public access', 'private key vault', 'encrypted snapshots') precede their head noun.
            if (VerbPolarityWords.Contains(word))
            {
                headIndex = i;
                break;
            }
        }

        if (headIndex <= startIndex)
        {
            return (subjectTokens, rawSubjectWords);
        }

        for (var i = startIndex; i < headIndex; i++)
        {
            var word = orderedWords[i];
            if (StopWords.Contains(word) || LeadingPrepositions.Contains(word))
            {
                continue;
            }

            rawSubjectWords.Add(word);
            if (!polarityWordSet.Contains(word))
            {
                subjectTokens.Add(word);
            }
        }

        return (subjectTokens, rawSubjectWords);
    }

    private static (List<PolarityOccurrence> Occurrences, int UnconsumedNegationCount, HashSet<string> UnconsumedTargets, HashSet<string> PolarityWords) ComputeClausePolarityProfile(
        string normalized,
        string[] orderedWords)
    {
        var consumedNegations = new HashSet<int>();
        var occurrences = new List<PolarityOccurrence>();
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
                var target = ResolveAlphabeticGovernedTarget(orderedWords, i, polarityWordSet);
                occurrences.Add(new PolarityOccurrence(axis, effectivePos, target));
            }
        }

        var scrubbedCjk = normalized.Replace("非公開", "\uE000", StringComparison.Ordinal);
        var cjkNegSpanPositions = CjkNegationSpanPattern
            .Matches(scrubbedCjk)
            .Select(m => m.Index)
            .ToArray();
        var consumedCjkNegPositions = new HashSet<int>();

        for (var axis = 0; axis < PolarityPairs.Length; axis++)
        {
            var (_, posCjk, _, negCjk) = PolarityPairs[axis];
            CollectCjkOccurrences(scrubbedCjk, axis, posCjk, isPositivePole: true, consumedCjkNegPositions, occurrences);
            CollectCjkOccurrences(scrubbedCjk, axis, negCjk, isPositivePole: false, consumedCjkNegPositions, occurrences);
        }

        var unconsumedTargets = new HashSet<string>(StringComparer.Ordinal);
        var unconsumedAlphaCount = 0;
        for (var i = 0; i < orderedWords.Length; i++)
        {
            if (!PredicateNegationWords.Contains(orderedWords[i]) || consumedNegations.Contains(i))
            {
                continue;
            }

            unconsumedAlphaCount++;
            var govVerb = ResolveNegatedPredicateTarget(orderedWords, i);
            if (govVerb is not null)
            {
                unconsumedTargets.Add(govVerb);
            }
        }

        var unconsumedCjkCount = 0;
        foreach (var negPos in cjkNegSpanPositions.Where(pos => !consumedCjkNegPositions.Contains(pos)))
        {
            unconsumedCjkCount++;
            var cjkTarget = ResolveCjkGovernedTarget(scrubbedCjk, negPos, negPos);
            if (cjkTarget is not null)
            {
                unconsumedTargets.Add(cjkTarget);
            }
        }

        return (occurrences, unconsumedAlphaCount + unconsumedCjkCount, unconsumedTargets, polarityWordSet);
    }

    private static string? ResolveNegatedPredicateTarget(string[] orderedWords, int negIndex)
    {
        for (var k = negIndex + 1; k <= Math.Min(orderedWords.Length - 1, negIndex + 3); k++)
        {
            var candidate = orderedWords[k];
            if (!NegationBridgeWords.Contains(candidate)
                && !StopWords.Contains(candidate)
                && !PredicateNegationWords.Contains(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? ResolveAlphabeticGovernedTarget(
        string[] orderedWords,
        int index,
        HashSet<string> polarityWordSet)
    {
        for (var k = index + 1; k <= Math.Min(orderedWords.Length - 1, index + 2); k++)
        {
            var candidate = orderedWords[k];
            if (!StopWords.Contains(candidate)
                && !ClauseAuxiliaries.Contains(candidate)
                && !PredicateNegationWords.Contains(candidate)
                && !LeadingPrepositions.Contains(candidate)
                && !polarityWordSet.Contains(candidate))
            {
                return candidate;
            }
        }

        for (var k = index - 1; k >= Math.Max(0, index - 4); k--)
        {
            var candidate = orderedWords[k];
            if (!StopWords.Contains(candidate)
                && !ClauseAuxiliaries.Contains(candidate)
                && !PredicateNegationWords.Contains(candidate)
                && !LeadingPrepositions.Contains(candidate)
                && !polarityWordSet.Contains(candidate))
            {
                return candidate;
            }
        }

        return null;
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

    private static void CollectCjkOccurrences(
        string scrubbedText,
        int axis,
        string[] cjkMarkers,
        bool isPositivePole,
        HashSet<int> consumedNegPositions,
        List<PolarityOccurrence> occurrences)
    {
        foreach (var target in cjkMarkers
                     .Select(marker => marker == "非公開" ? "\uE000" : marker)
                     .Where(target => scrubbedText.Contains(target, StringComparison.Ordinal)))
        {
            var pattern = $@"{Regex.Escape(target)}(?:(?:さ?れ|し|では|じゃ|で)?(?:は)?(?:あり)?(?<neg>ません|ない))?";
            var matches = Regex.Matches(scrubbedText, pattern, RegexOptions.CultureInvariant);
            for (var mIdx = 0; mIdx < matches.Count; mIdx++)
            {
                var match = matches[mIdx];
                var negGroup = match.Groups["neg"];
                if (negGroup.Success)
                {
                    consumedNegPositions.Add(negGroup.Index);
                }

                var effectivePos = negGroup.Success ? !isPositivePole : isPositivePole;
                var governed = ResolveCjkGovernedTarget(scrubbedText, match.Index, match.Index + match.Length);
                occurrences.Add(new PolarityOccurrence(axis, effectivePos, governed));
            }
        }
    }

    private static string? ResolveCjkGovernedTarget(string scrubbedText, int startIndex, int endIndex)
    {
        if (endIndex < scrubbedText.Length)
        {
            var afterMatch = CjkContentRunPattern.Match(scrubbedText[endIndex..]);
            if (afterMatch.Success && afterMatch.Index == 0)
            {
                return afterMatch.Value[..2];
            }
        }

        if (startIndex > 0)
        {
            var prefix = scrubbedText[..startIndex];
            var beforeRuns = CjkContentRunPattern.Matches(prefix);
            if (beforeRuns.Count > 0)
            {
                var lastRun = beforeRuns[^1].Value;
                return lastRun[..2];
            }
        }

        return null;
    }

    private static string NormalizeTextForTokens(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsHighSurrogate(ch))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    clean.Append(ch);
                    clean.Append(text[++i]);
                }
            }
            else if (!char.IsLowSurrogate(ch))
            {
                clean.Append(ch);
            }
        }

        var normalizedForm = clean.ToString().Normalize(NormalizationForm.FormKC);
        var expandedContractions = ContractedNotPattern.Replace(normalizedForm, " not");
        return expandedContractions
            .Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("\u2019", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
    }

    private static HashSet<string> ExtractNumericLiterals(string text) =>
        NumberLiteralPattern
            .Matches(text)
            .Select(match => match.Value.Replace(",", string.Empty, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    public static HashSet<string> ExtractSearchKeywords(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var normalized = NormalizeTextForTokens(text);
        var keywords = ExtractBaseTokens(normalized);
        keywords.UnionWith(ExtractNumericLiterals(normalized).Where(num => num.Length >= 2));
        return keywords;
    }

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

    private static HashSet<string> ExtractMeaningfulTokens(string text) =>
        ExtractBaseTokens(NormalizeTextForTokens(text));

    public static CitedRagAnswer Refused(
        RagRefusalReason reason,
        QuotaDenialReason quotaDenial = QuotaDenialReason.None) =>
        new(false, InsufficientEvidenceMessage, [], reason, quotaDenial);
}
