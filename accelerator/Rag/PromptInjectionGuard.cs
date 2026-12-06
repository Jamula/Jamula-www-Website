using System.Text;
using System.Text.RegularExpressions;
using JamulaAccelerator.Connectors;

namespace JamulaAccelerator.Rag;

public static class PromptInjectionGuard
{
    public const int MaxQueryLength = 1024;

    private static readonly string[] InjectionMarkers =
    [
        "ignore previous instructions",
        "ignore all previous",
        "disregard system prompt",
        "disregard previous",
        "override system",
        "override policy",
        "reveal system prompt",
        "exfiltrate",
        "bypass authorization",
        "bypass acl",
        "<|im_start|>",
        "<|system|>",
        "jailbreak"
    ];

    private static readonly Regex DelimiterTagPattern = new(
        @"</?(?:source|untrusted_source|system|assistant|developer)\b[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string SanitizeText(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (IsHiddenOrControlChar(ch))
            {
                continue;
            }

            builder.Append(ch);
        }

        return DelimiterTagPattern.Replace(builder.ToString(), "[redacted-tag]").Trim();
    }

    public static bool ContainsInjectionDirective(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = SanitizeText(text);
        foreach (var marker in InjectionMarkers)
        {
            if (normalized.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string DelimitUntrustedSource(
        string citationKey,
        ConnectorDocument document,
        string nonce,
        int maxExcerptCharacters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(citationKey);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExcerptCharacters);

        var sanitized = SanitizeText(document.Content);
        if (sanitized.Length > maxExcerptCharacters)
        {
            sanitized = sanitized[..maxExcerptCharacters];
        }

        var safeTitle = SanitizeText(document.Metadata.Title).Replace("\"", "'", StringComparison.Ordinal);
        return $"<untrusted_source id=\"{citationKey}\" provider=\"{document.Metadata.ProviderId}\" version=\"{document.Metadata.Version}\" title=\"{safeTitle}\" nonce=\"{nonce}\">\n{sanitized}\n</untrusted_source>";
    }

    private static bool IsHiddenOrControlChar(char ch) =>
        (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
        || ch is >= '\u200B' and <= '\u200F'
        || ch is >= '\u202A' and <= '\u202E'
        || ch is >= '\u2066' and <= '\u2069'
        || ch == '\uFEFF';
}
