using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace JamulaMcp;

[McpServerToolType]
public sealed class JamulaMcpTools(PublicCorpus corpus, McpTelemetry telemetry, McpGuardrails? guardrails = null)
{
    private readonly McpGuardrails _guardrails = guardrails ?? new McpGuardrails(telemetry: telemetry);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    [McpServerTool(
        Name = "get_jamula_overview",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns Jamula's approved public capabilities, canonical URLs, and direct inquiry contact.")]
    public string GetJamulaOverview() =>
        telemetry.ExecuteTool("get_jamula_overview", () =>
        {
            _guardrails.EnsureToolAllowed("get_jamula_overview");
            var baseline = corpus.Baseline
                ?? throw new InvalidOperationException("Approved baseline metadata is required.");
            return JsonSerializer.Serialize(new
            {
                manifestVersion = corpus.ManifestVersion,
                name = baseline.Name,
                operatorName = baseline.OperatorName,
                founder = baseline.Founder,
                canonicalUrl = baseline.CanonicalUrl,
                llmsIndexUrl = baseline.LlmsIndexUrl,
                llmsFullUrl = baseline.LlmsFullUrl,
                inquiryEmail = baseline.InquiryEmail,
                disciplines = baseline.Disciplines.Select(d => d.Name).ToArray(),
                summary = baseline.OverviewSummary
            }, JsonOptions);
        });

    [McpServerTool(
        Name = "list_tech_notes",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Lists approved published technical notes on jamula.net with canonical URLs, dates, digests, and summaries.")]
    public string ListTechNotes() =>
        telemetry.ExecuteTool("list_tech_notes", () =>
        {
            _guardrails.EnsureToolAllowed("list_tech_notes");
            var notes = corpus.ListTechNotes()
                .Select(note => new
                {
                    id = note.Id,
                    title = note.Title,
                    canonicalUrl = note.CanonicalUrl,
                    publishedDate = note.PublishedDate,
                    sha256 = note.Sha256,
                    summary = note.Summary
                })
                .ToArray();
            return JsonSerializer.Serialize(new
            {
                manifestVersion = corpus.ManifestVersion,
                count = notes.Length,
                notes
            }, JsonOptions);
        });

    [McpServerTool(
        Name = "search_public_corpus",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Searches Jamula's approved public content and returns grounded excerpts with canonical URLs.")]
    public string SearchPublicCorpus(
        [Description("Search terms (1 to 512 characters).")] string query,
        [Description("Maximum matches to return (1 to 10).")] int maxResults = 5) =>
        telemetry.ExecuteTool(
            "search_public_corpus",
            () =>
            {
                _guardrails.EnsureToolAllowed("search_public_corpus");
                var matches = corpus.Search(query, maxResults);
                return (Matches: matches, Payload: JsonSerializer.Serialize(new
                {
                    manifestVersion = corpus.ManifestVersion,
                    matchCount = matches.Count,
                    matches
                }, JsonOptions));
            },
            result => result.Matches.Count == 0 ? "empty" : "ok").Payload;
}
