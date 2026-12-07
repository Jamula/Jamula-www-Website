using System.Security;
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

        var sanitized = TruncateAtScalarBoundary(SanitizeText(document.Content), maxExcerptCharacters);

        var safeId = EscapeXmlAttribute(citationKey);
        var safeProvider = EscapeXmlAttribute(document.Metadata.ProviderId);
        var safeVersion = EscapeXmlAttribute(document.Metadata.Version);
        var safeTitle = EscapeXmlAttribute(document.Metadata.Title);
        var safeNonce = EscapeXmlAttribute(nonce);
        return $"<untrusted_source id=\"{safeId}\" provider=\"{safeProvider}\" version=\"{safeVersion}\" title=\"{safeTitle}\" nonce=\"{safeNonce}\">\n{sanitized}\n</untrusted_source>";
    }

    public static string TruncateAtScalarBoundary(string text, int maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCharacters);

        if (text.Length <= maxCharacters)
        {
            return text;
        }

        var end = maxCharacters;
        if (char.IsHighSurrogate(text[end - 1]))
        {
            end--;
        }

        return text[..end];
    }

    private static string EscapeXmlAttribute(string raw)
    {
        var sanitized = SanitizeText(raw)
            .Replace('\r', ' ')
            .Replace('\n', ' ');
        return SecurityElement.Escape(sanitized)!;
    }

    private static bool IsHiddenOrControlChar(char ch) =>
        (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
        || ch is >= '\u200B' and <= '\u200F'
        || ch is >= '\u202A' and <= '\u202E'
        || ch is >= '\u2066' and <= '\u2069'
        || ch == '\uFEFF';
}
