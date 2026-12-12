using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JamulaMcp;

public sealed record ApprovalMetadata(
    string Status,
    string Approver,
    string ApprovedDate,
    string? Provenance = null,
    string? Scope = null);

public sealed record DisciplineMetadata(
    string Name,
    IReadOnlyList<string> Highlights);

public sealed record CorePageMetadata(
    string Id,
    string Title,
    string CanonicalUrl,
    string Summary);

public sealed record BaselineMetadata(
    string Id,
    string Name,
    string OperatorName,
    string Founder,
    string Title,
    string PageTitle,
    string MetaDescription,
    string CanonicalUrl,
    string LlmsIndexUrl,
    string LlmsFullUrl,
    string InquiryEmail,
    string PublishedDate,
    string Summary,
    string OverviewSummary,
    string Body,
    string OfferingLead,
    string ResponsibleAiSummary,
    IReadOnlyList<DisciplineMetadata> Disciplines,
    IReadOnlyList<CorePageMetadata> CorePages);

public sealed record CorpusEntry(
    string Id,
    string Title,
    string CanonicalUrl,
    string PublishedDate,
    string Summary,
    string Body,
    string? Sha256 = null,
    ApprovalMetadata? Approval = null);

public sealed record CorpusMatch(
    string Id,
    string Title,
    string CanonicalUrl,
    string Excerpt,
    int Score);

public sealed class PublicCorpus
{
    public const int MaxFileBytes = 256 * 1024;
    public const int MaxQueryLength = 512;
    public const int MaxExcerptLength = 280;
    private const string CanonicalOrigin = "https://jamula.net/";

    private static readonly Regex SafeSlug = new(@"^[a-z0-9-]+$", RegexOptions.Compiled);
    private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
    private static readonly Regex Sha256Hex = new(@"^[0-9a-f]{64}$", RegexOptions.Compiled);
    private static readonly Regex WordTokenizer = new(@"[a-z0-9]{2,}", RegexOptions.Compiled);

    public string ManifestVersion { get; }
    public ApprovalMetadata? OwnerApproval { get; }
    public BaselineMetadata? Baseline { get; }
    public IReadOnlyList<CorpusEntry> Entries { get; }
    public IReadOnlyList<string> ExcludedEntryIds { get; }

    public PublicCorpus(
        IEnumerable<CorpusEntry> entries,
        string manifestVersion = "custom",
        ApprovalMetadata? ownerApproval = null,
        BaselineMetadata? baseline = null,
        IEnumerable<string>? excludedEntryIds = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Entries = entries.ToArray();
        ManifestVersion = manifestVersion;
        OwnerApproval = ownerApproval;
        Baseline = baseline;
        ExcludedEntryIds = excludedEntryIds?.ToArray() ?? [];
    }

    public static string ComputeNormalizedSha256(string rawContent)
    {
        var normalized = rawContent.Replace("\r\n", "\n", StringComparison.Ordinal);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Resolves and loads the single owner-approved publication manifest from either a manifest
    /// file path, a content directory containing publication-manifest.json, or a tech subdirectory
    /// whose parent contains publication-manifest.json.
    /// </summary>
    public static PublicCorpus LoadFromDirectory(string corpusOrManifestPath, string? trustedRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(corpusOrManifestPath);
        var fullPath = Path.GetFullPath(corpusOrManifestPath);
        if (File.Exists(fullPath))
        {
            return LoadFromManifest(fullPath, trustedRoot);
        }

        var dirInfo = new DirectoryInfo(fullPath);
        if (!dirInfo.Exists)
        {
            throw new DirectoryNotFoundException($"Public corpus path not found: '{fullPath}'.");
        }

        AssertNotReparsePoint(dirInfo, "Public corpus directory");
        var directManifest = Path.Join(fullPath, "publication-manifest.json");
        if (File.Exists(directManifest))
        {
            return LoadFromManifest(directManifest, trustedRoot);
        }

        var parentManifest = Path.GetFullPath(Path.Join(fullPath, "..", "publication-manifest.json"));
        if (File.Exists(parentManifest))
        {
            return LoadFromManifest(parentManifest, trustedRoot);
        }

        throw new FileNotFoundException(
            $"Approved publication manifest not found for corpus directory '{fullPath}'.",
            directManifest);
    }

    public static PublicCorpus LoadFromManifest(string manifestPath, string? trustedRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        var fullManifestPath = Path.GetFullPath(manifestPath);
        var manifestInfo = new FileInfo(fullManifestPath);
        if (!manifestInfo.Exists)
        {
            throw new FileNotFoundException($"Publication manifest not found: '{fullManifestPath}'.", fullManifestPath);
        }

        var contentDir = manifestInfo.Directory!;
        var effectiveRoot = ResolveTrustedPublicationRoot(fullManifestPath, trustedRoot);
        AssertPathWithinRootNoReparsePoints(fullManifestPath, effectiveRoot, "Publication manifest");
        var manifestRaw = ReadBoundedFileText(fullManifestPath, "Publication manifest");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(manifestRaw);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Publication manifest is malformed JSON: {ex.Message}", ex);
        }

        using (document)
        {
            var root = RequireObject(document.RootElement, "manifest");
            if (!root.TryGetProperty("schemaVersion", out var schemaProp) ||
                schemaProp.ValueKind != JsonValueKind.Number ||
                !schemaProp.TryGetInt32(out var schemaVersion) ||
                schemaVersion != 1)
            {
                throw new InvalidDataException("Publication manifest schemaVersion must be 1.");
            }

            var manifestVersion = RequireString(root, "manifestVersion", "manifest");
            var ownerApprovalObj = RequireObjectProperty(root, "ownerApproval", "manifest");
            if (RequireString(ownerApprovalObj, "status", "manifest.ownerApproval") != "approved")
            {
                throw new InvalidDataException("Publication manifest lacks explicit owner approval.");
            }

            var ownerApproval = new ApprovalMetadata(
                Status: "approved",
                Approver: RequireString(ownerApprovalObj, "approver", "manifest.ownerApproval"),
                ApprovedDate: RequireIsoDate(ownerApprovalObj, "approvedDate", "manifest.ownerApproval"),
                Scope: RequireString(ownerApprovalObj, "scope", "manifest.ownerApproval"));

            var baseline = ParseBaseline(RequireObjectProperty(root, "baseline", "manifest"));
            if (!root.TryGetProperty("entries", out var entriesProp) || entriesProp.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("manifest.entries must be a JSON array.");
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var publishedNotes = new List<CorpusEntry>();
            var excludedIds = new List<string>();

            var index = 0;
            foreach (var rawEntry in entriesProp.EnumerateArray())
            {
                var label = $"manifest.entries[{index++}]";
                var entryObj = RequireObject(rawEntry, label);
                var id = RequireString(entryObj, "id", label);
                if (!SafeSlug.IsMatch(id) || id == "overview" || !seenIds.Add(id))
                {
                    throw new InvalidDataException($"Manifest entry '{id}' has an unsafe, reserved, or duplicate id.");
                }

                if (RequireString(entryObj, "kind", label) != "tech-note")
                {
                    throw new InvalidDataException($"Manifest entry '{id}' has unsupported kind.");
                }

                var sourcePath = RequireString(entryObj, "sourcePath", label);
                var expectedSourcePath = $"tech/{id}.md";
                if (sourcePath != expectedSourcePath)
                {
                    throw new InvalidDataException($"Manifest entry '{id}' sourcePath must equal '{expectedSourcePath}'.");
                }

                var canonicalUrl = RequireCanonicalUrl(entryObj, "canonicalUrl", label);
                var expectedCanonicalUrl = $"https://jamula.net/tech/{id}/";
                if (canonicalUrl != expectedCanonicalUrl)
                {
                    throw new InvalidDataException($"Manifest entry '{id}' canonicalUrl must equal '{expectedCanonicalUrl}'.");
                }

                var publishedDate = RequireIsoDate(entryObj, "publishedDate", label);
                var sha256 = RequireString(entryObj, "sha256", label);
                if (!Sha256Hex.IsMatch(sha256))
                {
                    throw new InvalidDataException($"Manifest entry '{id}' sha256 must be 64 lowercase hex characters.");
                }

                var status = RequireString(entryObj, "status", label);
                if (status is not ("published" or "draft" or "withdrawn"))
                {
                    throw new InvalidDataException($"Manifest entry '{id}' has unsupported publication status.");
                }

                var approvalObj = RequireObjectProperty(entryObj, "approval", label);
                var approvalStatus = RequireString(approvalObj, "status", $"{label}.approval");
                if (approvalStatus is not ("approved" or "pending" or "revoked"))
                {
                    throw new InvalidDataException($"Manifest entry '{id}' has unsupported approval status.");
                }

                if (status is "draft" or "withdrawn")
                {
                    excludedIds.Add(id);
                    continue;
                }

                if (approvalStatus != "approved")
                {
                    throw new InvalidDataException($"Manifest entry '{id}' is marked published without explicit approval.");
                }

                var approval = new ApprovalMetadata(
                    Status: "approved",
                    Approver: RequireString(approvalObj, "approver", $"{label}.approval"),
                    ApprovedDate: RequireIsoDate(approvalObj, "approvedDate", $"{label}.approval"),
                    Provenance: RequireString(approvalObj, "provenance", $"{label}.approval"));

                var techDir = new DirectoryInfo(Path.Join(contentDir.FullName, "tech"));
                if (!techDir.Exists)
                {
                    throw new FileNotFoundException($"Public tech directory not found for entry '{id}'.", techDir.FullName);
                }

                var entryFullPath = Path.GetFullPath(Path.Join(contentDir.FullName, sourcePath));
                var entryFile = new FileInfo(entryFullPath);
                if (!entryFile.Exists)
                {
                    throw new FileNotFoundException($"Published entry '{id}' file is missing.", entryFile.FullName);
                }

                AssertPathWithinRootNoReparsePoints(entryFullPath, effectiveRoot, $"Published entry '{id}'");
                var rawMarkdown = ReadBoundedFileText(entryFullPath, $"Published entry '{id}'");
                var actualSha256 = ComputeNormalizedSha256(rawMarkdown);
                if (!string.Equals(actualSha256, sha256, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Published entry '{id}' failed SHA-256 digest verification.");
                }

                publishedNotes.Add(ParseMarkdownFile(id, rawMarkdown, publishedDate, sha256, approval));
            }

            var baselineEntry = new CorpusEntry(
                Id: baseline.Id,
                Title: baseline.Title,
                CanonicalUrl: baseline.CanonicalUrl,
                PublishedDate: baseline.PublishedDate,
                Summary: baseline.OverviewSummary,
                Body: baseline.Body);

            var sortedNotes = publishedNotes
                .OrderByDescending(entry => entry.PublishedDate, StringComparer.Ordinal)
                .ThenBy(entry => entry.Id, StringComparer.Ordinal);

            return new PublicCorpus(
                new[] { baselineEntry }.Concat(sortedNotes),
                manifestVersion,
                ownerApproval,
                baseline,
                excludedIds);
        }
    }

    public IReadOnlyList<CorpusEntry> ListTechNotes() =>
        Entries.Where(entry => entry.Id != "overview")
            .OrderByDescending(entry => entry.PublishedDate, StringComparer.Ordinal)
            .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<CorpusMatch> Search(string query, int maxResults = 5)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > MaxQueryLength)
        {
            throw new ArgumentException($"Query must be non-empty and at most {MaxQueryLength} characters.", nameof(query));
        }

        if (maxResults is < 1 or > 10)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResults), "maxResults must be between 1 and 10.");
        }

        var terms = Tokenize(query);
        if (terms.Count == 0)
        {
            return [];
        }

        var results = new List<CorpusMatch>();
        foreach (var entry in Entries)
        {
            var titleLower = entry.Title.ToLowerInvariant();
            var summaryLower = entry.Summary.ToLowerInvariant();
            var bodyLower = entry.Body.ToLowerInvariant();

            var score = 0;
            foreach (var term in terms)
            {
                if (titleLower.Contains(term, StringComparison.Ordinal)) score += 4;
                if (summaryLower.Contains(term, StringComparison.Ordinal)) score += 2;
                if (bodyLower.Contains(term, StringComparison.Ordinal)) score += 1;
            }

            if (score > 0)
            {
                results.Add(new CorpusMatch(
                    entry.Id,
                    entry.Title,
                    entry.CanonicalUrl,
                    BuildExcerpt(entry.Body, terms),
                    score));
            }
        }

        return results
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Id, StringComparer.Ordinal)
            .Take(maxResults)
            .ToArray();
    }

    private static string ResolveTrustedPublicationRoot(string fullManifestPath, string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            return Path.GetFullPath(explicitRoot);
        }

        var contentDir = Path.GetDirectoryName(fullManifestPath)!;
        var srcDir = Path.GetDirectoryName(contentDir);
        var wwwDir = srcDir is null ? null : Path.GetDirectoryName(srcDir);
        var repoRoot = wwwDir is null ? null : Path.GetDirectoryName(wwwDir);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (repoRoot is not null &&
            string.Equals(Path.GetFileName(contentDir), "content", comparison) &&
            string.Equals(Path.GetFileName(srcDir), "src", comparison) &&
            string.Equals(Path.GetFileName(wwwDir), "www", comparison))
        {
            return repoRoot;
        }

        return contentDir;
    }

    private static void AssertPathWithinRootNoReparsePoints(string targetPath, string trustedRoot, string label)
    {
        var resolvedRoot = Path.GetFullPath(trustedRoot);
        var resolvedTarget = Path.GetFullPath(targetPath);
        var relative = Path.GetRelativePath(resolvedRoot, resolvedTarget);
        if (relative == ".." ||
            relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
            relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
        {
            throw new InvalidDataException($"{label} escapes trusted publication root.");
        }

        AssertNotReparsePoint(new DirectoryInfo(resolvedRoot), label);
        if (relative == ".")
        {
            return;
        }

        var segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        var current = resolvedRoot;
        for (var i = 0; i < segments.Length; i++)
        {
            current = Path.Join(current, segments[i]);
            FileSystemInfo info = i == segments.Length - 1 && File.Exists(current)
                ? new FileInfo(current)
                : new DirectoryInfo(current);
            AssertNotReparsePoint(info, label);
        }
    }

    private static string ReadBoundedFileText(string fullPath, string label)
    {
        using var stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= 0 || stream.Length > MaxFileBytes)
        {
            throw new InvalidDataException($"{label} has an invalid byte length ({stream.Length}).");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static void AssertNotReparsePoint(FileSystemInfo info, string label)
    {
        if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException($"{label} must not be a symlink or reparse point.");
        }
    }

    private static JsonElement RequireObject(JsonElement element, string label)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{label} must be a JSON object.");
        }

        return element;
    }

    private static JsonElement RequireObjectProperty(JsonElement parent, string name, string label)
    {
        if (!parent.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{label}.{name} must be a JSON object.");
        }

        return prop;
    }

    private static string RequireString(JsonElement parent, string name, string label)
    {
        if (!parent.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"{label}.{name} must be a non-empty string.");
        }

        var value = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            throw new InvalidDataException($"{label}.{name} must be a non-empty string.");
        }

        return value;
    }

    private static string RequireIsoDate(JsonElement parent, string name, string label)
    {
        var value = RequireString(parent, name, label);
        if (!IsoDate.IsMatch(value))
        {
            throw new InvalidDataException($"{label}.{name} must be formatted as YYYY-MM-DD.");
        }

        return value;
    }

    private static string RequireCanonicalUrl(JsonElement parent, string name, string label)
    {
        var value = RequireString(parent, name, label);
        if (!value.StartsWith(CanonicalOrigin, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{label}.{name} must use canonical origin {CanonicalOrigin}.");
        }

        return value;
    }

    private static BaselineMetadata ParseBaseline(JsonElement baseline)
    {
        var canonicalUrl = RequireCanonicalUrl(baseline, "canonicalUrl", "manifest.baseline");
        if (canonicalUrl != CanonicalOrigin)
        {
            throw new InvalidDataException($"manifest.baseline.canonicalUrl must equal {CanonicalOrigin}.");
        }

        if (!baseline.TryGetProperty("disciplines", out var disciplinesProp) ||
            disciplinesProp.ValueKind != JsonValueKind.Array ||
            disciplinesProp.GetArrayLength() == 0)
        {
            throw new InvalidDataException("manifest.baseline.disciplines must be a non-empty array.");
        }

        var disciplines = new List<DisciplineMetadata>();
        foreach (var item in disciplinesProp.EnumerateArray())
        {
            var obj = RequireObject(item, "manifest.baseline.disciplines[]");
            var name = RequireString(obj, "name", "manifest.baseline.disciplines[]");
            if (!obj.TryGetProperty("highlights", out var highlightsProp) ||
                highlightsProp.ValueKind != JsonValueKind.Array ||
                highlightsProp.GetArrayLength() == 0)
            {
                throw new InvalidDataException("manifest.baseline.disciplines[].highlights must be a non-empty array.");
            }

            var highlights = highlightsProp.EnumerateArray()
                .Select(h => h.ValueKind == JsonValueKind.String ? h.GetString()?.Trim() : null)
                .Select(text => !string.IsNullOrEmpty(text)
                    ? text
                    : throw new InvalidDataException("manifest.baseline.disciplines[].highlights must contain non-empty strings."))
                .ToList();

            disciplines.Add(new DisciplineMetadata(name, highlights));
        }

        if (!baseline.TryGetProperty("corePages", out var corePagesProp) ||
            corePagesProp.ValueKind != JsonValueKind.Array ||
            corePagesProp.GetArrayLength() == 0)
        {
            throw new InvalidDataException("manifest.baseline.corePages must be a non-empty array.");
        }

        var corePages = corePagesProp.EnumerateArray()
            .Select(item => RequireObject(item, "manifest.baseline.corePages[]"))
            .Select(obj => new CorePageMetadata(
                RequireString(obj, "id", "manifest.baseline.corePages[]"),
                RequireString(obj, "title", "manifest.baseline.corePages[]"),
                RequireCanonicalUrl(obj, "canonicalUrl", "manifest.baseline.corePages[]"),
                RequireString(obj, "summary", "manifest.baseline.corePages[]")))
            .ToList();

        return new BaselineMetadata(
            Id: RequireString(baseline, "id", "manifest.baseline"),
            Name: RequireString(baseline, "name", "manifest.baseline"),
            OperatorName: RequireString(baseline, "operatorName", "manifest.baseline"),
            Founder: RequireString(baseline, "founder", "manifest.baseline"),
            Title: RequireString(baseline, "title", "manifest.baseline"),
            PageTitle: RequireString(baseline, "pageTitle", "manifest.baseline"),
            MetaDescription: RequireString(baseline, "metaDescription", "manifest.baseline"),
            CanonicalUrl: canonicalUrl,
            LlmsIndexUrl: RequireCanonicalUrl(baseline, "llmsIndexUrl", "manifest.baseline"),
            LlmsFullUrl: RequireCanonicalUrl(baseline, "llmsFullUrl", "manifest.baseline"),
            InquiryEmail: RequireString(baseline, "inquiryEmail", "manifest.baseline"),
            PublishedDate: RequireIsoDate(baseline, "publishedDate", "manifest.baseline"),
            Summary: RequireString(baseline, "summary", "manifest.baseline"),
            OverviewSummary: RequireString(baseline, "overviewSummary", "manifest.baseline"),
            Body: RequireString(baseline, "body", "manifest.baseline"),
            OfferingLead: RequireString(baseline, "offeringLead", "manifest.baseline"),
            ResponsibleAiSummary: RequireString(baseline, "responsibleAiSummary", "manifest.baseline"),
            Disciplines: disciplines,
            CorePages: corePages);
    }

    private static CorpusEntry ParseMarkdownFile(
        string slug,
        string raw,
        string expectedPublishedDate,
        string sha256,
        ApprovalMetadata approval)
    {
        var normalized = raw.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Corpus entry '{slug}' is missing YAML frontmatter.");
        }

        var closingIndex = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        if (closingIndex < 0)
        {
            throw new InvalidDataException($"Corpus entry '{slug}' has unterminated YAML frontmatter.");
        }

        var frontmatter = normalized[4..closingIndex];
        var body = normalized[(closingIndex + 5)..].Trim();
        var fields = ParseFrontmatterFields(slug, frontmatter);

        if (fields.TryGetValue("draft", out var draftFlag))
        {
            if (draftFlag.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Corpus entry '{slug}' is flagged draft in Markdown frontmatter.");
            }

            if (!draftFlag.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Corpus entry '{slug}' has unsupported draft frontmatter value.");
            }
        }

        if (!fields.TryGetValue("title", out var title) || string.IsNullOrWhiteSpace(title) ||
            !fields.TryGetValue("description", out var description) || string.IsNullOrWhiteSpace(description) ||
            !fields.TryGetValue("publishedDate", out var date) || !IsoDate.IsMatch(date) ||
            !fields.TryGetValue("summary", out var summary) || string.IsNullOrWhiteSpace(summary) ||
            string.IsNullOrWhiteSpace(body))
        {
            throw new InvalidDataException($"Corpus entry '{slug}' is missing required metadata or body content.");
        }

        if (!string.Equals(date, expectedPublishedDate, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Corpus entry '{slug}' frontmatter publishedDate mismatches manifest.");
        }

        return new CorpusEntry(
            Id: slug,
            Title: title,
            CanonicalUrl: $"https://jamula.net/tech/{slug}/",
            PublishedDate: date,
            Summary: summary,
            Body: body,
            Sha256: sha256,
            Approval: approval);
    }

    private static Dictionary<string, string> ParseFrontmatterFields(string slug, string frontmatter)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        string? activeBlockKey = null;
        var activeBlockJoin = " ";
        var blockLines = new List<string>();

        void FlushBlock()
        {
            if (activeBlockKey is not null)
            {
                fields[activeBlockKey] = string.Join(activeBlockJoin, blockLines).Trim();
                activeBlockKey = null;
                blockLines.Clear();
            }
        }

        foreach (var rawLine in frontmatter.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(rawLine) || rawLine.TrimStart().StartsWith('#'))
            {
                continue;
            }

            if (activeBlockKey is not null && (rawLine.StartsWith("  ", StringComparison.Ordinal) || rawLine.StartsWith('\t')))
            {
                blockLines.Add(rawLine.Trim());
                continue;
            }

            FlushBlock();
            var colon = rawLine.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw new InvalidDataException($"Corpus entry '{slug}' contains malformed frontmatter line.");
            }

            var key = rawLine[..colon].Trim();
            var rawValue = rawLine[(colon + 1)..].Trim();
            if (rawValue is ">" or ">-" or "|" or "|-")
            {
                activeBlockKey = key;
                activeBlockJoin = rawValue.StartsWith('|') ? "\n" : " ";
                continue;
            }

            fields[key] = UnquoteYamlScalar(rawValue, slug);
        }

        FlushBlock();
        return fields;
    }

    private static string UnquoteYamlScalar(string rawValue, string slug)
    {
        if (rawValue.StartsWith('\''))
        {
            var sb = new StringBuilder();
            for (var i = 1; i < rawValue.Length; i++)
            {
                if (rawValue[i] == '\'')
                {
                    if (i + 1 < rawValue.Length && rawValue[i + 1] == '\'')
                    {
                        sb.Append('\'');
                        i++;
                        continue;
                    }

                    var trailing = rawValue[(i + 1)..].Trim();
                    if (trailing.Length == 0 || trailing.StartsWith('#'))
                    {
                        return sb.ToString();
                    }

                    throw new InvalidDataException($"Corpus entry '{slug}' contains malformed frontmatter line.");
                }

                sb.Append(rawValue[i]);
            }

            throw new InvalidDataException($"Corpus entry '{slug}' contains malformed frontmatter line.");
        }

        if (rawValue.StartsWith('"'))
        {
            var sb = new StringBuilder();
            for (var i = 1; i < rawValue.Length; i++)
            {
                if (rawValue[i] == '\\' && i + 1 < rawValue.Length)
                {
                    sb.Append(rawValue[i + 1]);
                    i++;
                    continue;
                }

                if (rawValue[i] == '"')
                {
                    var trailing = rawValue[(i + 1)..].Trim();
                    if (trailing.Length == 0 || trailing.StartsWith('#'))
                    {
                        return sb.ToString();
                    }

                    throw new InvalidDataException($"Corpus entry '{slug}' contains malformed frontmatter line.");
                }

                sb.Append(rawValue[i]);
            }

            throw new InvalidDataException($"Corpus entry '{slug}' contains malformed frontmatter line.");
        }

        return Regex.Replace(rawValue, @"(?:^|\s)#.*$", string.Empty).Trim();
    }

    private static HashSet<string> Tokenize(string text) =>
        WordTokenizer.Matches(text.ToLowerInvariant())
            .Select(m => m.Value)
            .ToHashSet(StringComparer.Ordinal);

    private static string BuildExcerpt(string body, HashSet<string> terms)
    {
        var clean = Regex.Replace(body, @"\s+", " ").Trim();
        if (clean.Length <= MaxExcerptLength)
        {
            return clean;
        }

        var lower = clean.ToLowerInvariant();
        var firstHit = terms
            .Select(term => lower.IndexOf(term, StringComparison.Ordinal))
            .Where(idx => idx >= 0)
            .DefaultIfEmpty(0)
            .Min();

        var start = Math.Max(0, Math.Min(firstHit, clean.Length - MaxExcerptLength));
        return clean.Substring(start, MaxExcerptLength).Trim() + "...";
    }
}
