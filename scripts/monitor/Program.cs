// Jamula hostname uptime and apex A-record drift monitor.
//
// Usage:
//   JamulaMonitor                           — run live DNS + HTTPS checks
//   JamulaMonitor --self-test               — run offline monitor self-tests
//   JamulaMonitor --audit-readiness [--json] — run read-only post-release readiness audit
//
// Exit codes:
//   0  All required checks passed (may include ADVISORY/WARN findings in --audit-readiness)
//   1  DNS: no IPv4 A record resolved for apex host
//   2  DNS: A record mismatch — IP drift detected
//   3  HTTPS / global budget: request failed or timed out
//   4  HTTPS: non-200 status code
//   5  Canonical: no <link rel="canonical"> tag in response HTML
//   6  Canonical: tag found but href attribute is absent or empty
//   7  Canonical: href value does not match expected canonical URL
//   8  HTTP-to-HTTPS: redirect is missing or violates the same-host policy
//   9  Content: expected successful-page content is absent
//  10  Not found: expected HTTP 404 experience is absent
//  11  Readiness: /release.json failed, invalid, or diverged across the 4 HTTPS origins
//  12  Readiness: core canonical route (/robots.txt, /sitemap-index.xml, /llms.txt, /tech/) failed
//  13  Readiness: required domain DNS posture (MX, v=spf1, google-site-verification) failed

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// ── Entry point ───────────────────────────────────────────────────────────────

return await MonitorCli.ExecuteAsync(args);

static class MonitorCli
{
    public const string UsageText = "Usage: JamulaMonitor [--self-test | --audit-readiness [--json]]";

    public static Task<int> ExecuteAsync(string[] args) =>
        ExecuteAsync(
            args,
            Monitor.RunAsync,
            ReadinessAuditor.RunAsync,
            Process.Start,
            TimeSpan.FromSeconds(110),
            Console.Error);

    internal static Task<int> ExecuteAsync(
        string[] args,
        Func<CancellationToken, Task<int>> runMonitorAsync,
        Func<ProcessStartInfo, Process?> startProcess,
        TimeSpan budget,
        TextWriter errorOutput) =>
        ExecuteAsync(
            args,
            runMonitorAsync,
            ReadinessAuditor.RunAsync,
            startProcess,
            budget,
            errorOutput);

    internal static async Task<int> ExecuteAsync(
        string[] args,
        Func<CancellationToken, Task<int>> runMonitorAsync,
        Func<bool, CancellationToken, Task<int>> runAuditAsync,
        Func<ProcessStartInfo, Process?> startProcess,
        TimeSpan budget,
        TextWriter errorOutput)
    {
        if (args.Length == 1 && args[0] == "--self-test")
            return await RunSelfTestsAsync(startProcess, errorOutput);

        bool isAudit = args is ["--audit-readiness"] or ["--audit-readiness", "--json"];
        if (args.Length > 0 && !isAudit)
        {
            errorOutput.WriteLine(UsageText);
            return 64;
        }

        using var cts = new CancellationTokenSource(budget);
        try
        {
            return isAudit
                ? await runAuditAsync(args.Length == 2, cts.Token)
                : await runMonitorAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            errorOutput.WriteLine("::error::Monitor timed out (110-second global budget exceeded).");
            return 3;
        }
    }

    internal static async Task<int> RunSelfTestsAsync(
        Func<ProcessStartInfo, Process?> startProcess,
        TextWriter errorOutput)
    {
        string projectPath = Path.GetFullPath(Path.Join(
            AppContext.BaseDirectory, "..", "..", "..", "tests", "JamulaMonitor.Tests.csproj"));
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(projectPath)!
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(projectPath);
        startInfo.ArgumentList.Add("--configuration");
        startInfo.ArgumentList.Add("Release");

        try
        {
            using Process? process = startProcess(startInfo);
            if (process is null)
            {
                errorOutput.WriteLine("Unable to start monitor self-test runner.");
                return 1;
            }

            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            errorOutput.WriteLine($"Unable to start monitor self-test runner: {ex.Message}");
            return 1;
        }
    }
}

// ── Configuration ─────────────────────────────────────────────────────────────

static class Config
{
    public const string ApexHost = "jamula.net";
    public const string ApprovedIp = "20.109.133.32"; // approved Azure Static Web Apps inbound IP
    public const string ExpectedCanonical = "https://jamula.net/";
    public const string ExpectedHomeTitle = "AI Strategy, Custom Software & Cloud Consulting — Jamula";
    public const string ExpectedHomeContent = "AI strategy.";
    public const string ExpectedNotFoundTitle = "Page not found — Jamula";
    public const string ExpectedNotFoundContent = "Return to the home page";
    public const string UpgradePath = "/__jamula_monitor_path_check__";
    public const string UpgradeQuery = "jamula-monitor=1";
    public const string NotFoundPath = "/__jamula_monitor_not_found__";
    public static readonly string[] ApprovedHosts =
    [
        "jamula.net",
        "www.jamula.net",
        "jamula.com",
        "www.jamula.com"
    ];
    public static readonly string[] AuditDomains =
    [
        "jamula.net",
        "jamula.com"
    ];
}

// ── Result types ──────────────────────────────────────────────────────────────

enum CanonicalResult
{
    Ok,
    Absent,       // no <link rel="canonical"> tag found
    MalformedHref // tag found but href attribute missing or empty
}

// ── Canonical extraction (pure, network-free, testable) ───────────────────────

static class CanonicalParser
{
    private static readonly Regex LinkTag =
        new(@"<link\b[^>]*/?>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex RelCanonical =
        new(@"(?<![a-zA-Z0-9\-])rel\s*=\s*([""'])canonical\1", RegexOptions.IgnoreCase);

    private static readonly Regex HrefAttr =
        new(@"(?<![a-zA-Z0-9\-])href\s*=\s*([""'])([^""']*)\1", RegexOptions.IgnoreCase);

    public static (CanonicalResult Result, string? Href) Extract(string html)
    {
        var canonicalTag = LinkTag.Matches(html)
            .Cast<Match>()
            .FirstOrDefault(m => RelCanonical.IsMatch(m.Value));

        if (canonicalTag is null)
            return (CanonicalResult.Absent, null);

        var hrefMatch = HrefAttr.Match(canonicalTag.Value);
        if (!hrefMatch.Success || string.IsNullOrEmpty(hrefMatch.Groups[2].Value))
            return (CanonicalResult.MalformedHref, null);

        return (CanonicalResult.Ok, hrefMatch.Groups[2].Value);
    }
}

// ── Monitor ───────────────────────────────────────────────────────────────────

static class Monitor
{
    private static readonly Regex HtmlTitle =
        new(@"<title\b[^>]*>(.*?)</title\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public static Task<int> RunAsync(CancellationToken ct) =>
        RunAsync(ct, ResolveHostAddressesAsync, CreateProductionHandler, Console.Out, Console.Error);

    internal static async Task<int> RunAsync(
        CancellationToken ct,
        Func<string, AddressFamily, CancellationToken, Task<IPAddress[]>> resolveHostAddressesAsync,
        Func<HttpMessageHandler> createHandler,
        TextWriter output,
        TextWriter errorOutput)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await resolveHostAddressesAsync(
                Config.ApexHost, AddressFamily.InterNetwork, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (SocketException ex)
        {
            errorOutput.WriteLine(
                $"::error::DNS: resolution failed for {Config.ApexHost}: {ex.Message}");
            return 1;
        }

        var ipv4Addresses = addresses
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.ToString())
            .Distinct()
            .OrderBy(a => a)
            .ToList();

        if (ipv4Addresses.Count == 0)
        {
            errorOutput.WriteLine(
                $"::error::DNS: {Config.ApexHost} returned no IPv4 A record (empty response).");
            return 1;
        }

        if (ipv4Addresses.Count != 1 || ipv4Addresses[0] != Config.ApprovedIp)
        {
            errorOutput.WriteLine(
                $"::error::DNS drift: {Config.ApexHost} resolves to [{string.Join(", ", ipv4Addresses)}] — "
                + $"expected exactly [{Config.ApprovedIp}].");
            return 2;
        }

        output.WriteLine($"DNS OK: {Config.ApexHost} → {ipv4Addresses[0]}");

        using HttpMessageHandler handler = createHandler();
        using var client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        return await CheckApprovedHostsAsync(client, Config.ApprovedHosts, output, ct);
    }

    private static Task<IPAddress[]> ResolveHostAddressesAsync(
        string host,
        AddressFamily addressFamily,
        CancellationToken ct) =>
        Dns.GetHostAddressesAsync(host, addressFamily, ct);

    internal static HttpMessageHandler CreateProductionHandler() =>
        new HttpClientHandler
        {
            AllowAutoRedirect = false
        };

    public static async Task<int> CheckApprovedHostsAsync(
        HttpClient client,
        IReadOnlyList<string> hosts,
        TextWriter output,
        CancellationToken ct)
    {
        int firstFailure = 0;
        foreach (string host in hosts)
        {
            int hostResult = await CheckHostAsync(client, host, output, ct);
            if (firstFailure == 0 && hostResult != 0)
                firstFailure = hostResult;
        }

        if (firstFailure == 0)
            output.WriteLine("All approved hostname checks passed.");

        return firstFailure;
    }

    private static async Task<int> CheckHostAsync(
        HttpClient client,
        string host,
        TextWriter output,
        CancellationToken ct)
    {
        int firstFailure = 0;
        void Fail(int code, string invariant, string detail)
        {
            output.WriteLine($"::error::{host}: {invariant}: {detail}");
            if (firstFailure == 0)
                firstFailure = code;
        }

        string? homeHtml = null;
        Uri homeUri = new($"https://{host}/");
        try
        {
            using var response = await client.GetAsync(homeUri, ct);
            int statusCode = (int)response.StatusCode;
            if (statusCode != 200)
            {
                Fail(4, "HTTPS", $"{homeUri} returned HTTP {statusCode}; expected 200.");
            }
            else
            {
                homeHtml = await response.Content.ReadAsStringAsync(ct);
                output.WriteLine($"HTTPS OK: {homeUri} → HTTP 200");
            }
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            Fail(3, "HTTPS", $"request to {homeUri} timed out: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            Fail(3, "HTTPS", $"request to {homeUri} failed (including TLS validation): {ex.Message}");
        }

        if (homeHtml is not null)
        {
            Match titleMatch = HtmlTitle.Match(homeHtml);
            string title = titleMatch.Success
                ? WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim())
                : string.Empty;
            if (title != Config.ExpectedHomeTitle
                || !homeHtml.Contains(Config.ExpectedHomeContent, StringComparison.Ordinal))
            {
                Fail(9, "page content",
                    $"expected title '{Config.ExpectedHomeTitle}' and content "
                    + $"'{Config.ExpectedHomeContent}'.");
            }
            else
            {
                output.WriteLine($"Page content OK: {host}");
            }

            var (canonicalResult, href) = CanonicalParser.Extract(homeHtml);
            switch (canonicalResult)
            {
                case CanonicalResult.Absent:
                    Fail(5, "canonical URL", "no <link rel=\"canonical\"> tag found.");
                    break;
                case CanonicalResult.MalformedHref:
                    Fail(6, "canonical URL", "the canonical link has an absent or empty href.");
                    break;
                default:
                    if (href != Config.ExpectedCanonical)
                    {
                        Fail(7, "canonical URL",
                            $"got '{href}', expected '{Config.ExpectedCanonical}'.");
                    }
                    else
                    {
                        output.WriteLine($"Canonical OK: {href}");
                    }
                    break;
            }
        }

        await CheckHttpUpgradeAsync(client, host, output, ct, Fail);
        await CheckNotFoundAsync(client, host, output, ct, Fail);
        return firstFailure;
    }

    private static async Task CheckHttpUpgradeAsync(
        HttpClient client,
        string host,
        TextWriter output,
        CancellationToken ct,
        Action<int, string, string> fail)
    {
        var requestUri = new UriBuilder(Uri.UriSchemeHttp, host)
        {
            Path = Config.UpgradePath,
            Query = Config.UpgradeQuery
        }.Uri;

        try
        {
            using var response = await client.GetAsync(requestUri, ct);
            Uri? location = response.Headers.Location is null
                ? null
                : new Uri(requestUri, response.Headers.Location);
            bool validRedirect = IsRedirect(response.StatusCode)
                && location is not null
                && location.Scheme == Uri.UriSchemeHttps
                && string.Equals(location.Host, host, StringComparison.OrdinalIgnoreCase)
                && location.Port == 443
                && location.AbsolutePath == requestUri.AbsolutePath
                && location.Query == requestUri.Query;

            if (!validRedirect)
            {
                fail(8, "HTTP-to-HTTPS upgrade",
                    $"{requestUri} returned HTTP {(int)response.StatusCode} with "
                    + $"Location '{response.Headers.Location?.ToString() ?? "(absent)"}'; "
                    + "expected HTTPS on the same hostname with the same path and query.");
                return;
            }

            output.WriteLine($"HTTP upgrade OK: {requestUri} → {location}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            fail(8, "HTTP-to-HTTPS upgrade", $"request to {requestUri} timed out: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            fail(8, "HTTP-to-HTTPS upgrade", $"request to {requestUri} failed: {ex.Message}");
        }
    }

    private static async Task CheckNotFoundAsync(
        HttpClient client,
        string host,
        TextWriter output,
        CancellationToken ct,
        Action<int, string, string> fail)
    {
        Uri notFoundUri = new($"https://{host}{Config.NotFoundPath}");
        try
        {
            using var response = await client.GetAsync(notFoundUri, ct);
            string html = await response.Content.ReadAsStringAsync(ct);
            Match titleMatch = HtmlTitle.Match(html);
            string title = titleMatch.Success
                ? WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim())
                : string.Empty;
            if ((int)response.StatusCode != 404
                || title != Config.ExpectedNotFoundTitle
                || !html.Contains(Config.ExpectedNotFoundContent, StringComparison.Ordinal))
            {
                fail(10, "404 experience",
                    $"{notFoundUri} returned HTTP {(int)response.StatusCode}; expected HTTP 404 "
                    + $"with title '{Config.ExpectedNotFoundTitle}' and '{Config.ExpectedNotFoundContent}' content.");
                return;
            }

            output.WriteLine($"404 experience OK: {host}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            fail(10, "404 experience", $"request to {notFoundUri} timed out: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            fail(10, "404 experience", $"request to {notFoundUri} failed: {ex.Message}");
        }
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
}

// ── Read-only post-release readiness audit (--audit-readiness) ────────────────

enum DnsRecordType : ushort
{
    Cname = 5,
    Mx = 15,
    Txt = 16
}

enum DnsLookupStatus
{
    NoError,
    NxDomain,
    Error
}

sealed record DnsQueryResult(
    DnsLookupStatus Status,
    IReadOnlyList<string> Records,
    string? Diagnostic = null);

sealed record ReadinessFinding(
    string CheckId,
    string Target,
    string Status,
    string Severity,
    string Detail);

sealed record CoreRouteSpec(
    string CheckId,
    string Path,
    string[] AllowedMediaTypes,
    string[] RequiredMarkers,
    string? ExpectedCanonicalUrl = null);

static class ReadinessAuditor
{
    private static readonly Regex SemverPattern =
        new(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant);

    private static readonly Regex RevisionShaPattern =
        new(@"\A[0-9a-f]{40}\z", RegexOptions.CultureInvariant);

    internal static readonly CoreRouteSpec[] CoreRoutes =
    [
        new(
            "route-robots-txt",
            "/robots.txt",
            ["text/plain"],
            ["User-agent: *", "Sitemap: https://jamula.net/sitemap-index.xml"]),
        new(
            "route-sitemap-index",
            "/sitemap-index.xml",
            ["application/xml", "text/xml"],
            ["<sitemapindex", "https://jamula.net/sitemap-0.xml"]),
        new(
            "route-llms-txt",
            "/llms.txt",
            ["text/plain"],
            ["# Jamula", "Canonical site: https://jamula.net/", "## Technical Notes"]),
        new(
            "route-tech-index",
            "/tech/",
            ["text/html"],
            ["Technical notes", "/llms.txt"],
            "https://jamula.net/tech/")
    ];

    public static Task<int> RunAsync(bool jsonOutput, CancellationToken ct) =>
        RunAsync(
            jsonOutput,
            ct,
            Monitor.CreateProductionHandler,
            DnsWireClient.QueryLiveAsync,
            Console.Out);

    internal static async Task<int> RunAsync(
        bool jsonOutput,
        CancellationToken ct,
        Func<HttpMessageHandler> createHandler,
        Func<string, DnsRecordType, CancellationToken, Task<DnsQueryResult>> queryDnsAsync,
        TextWriter output)
    {
        var findings = new List<ReadinessFinding>();
        int firstFailure = 0;

        void RecordFailure(int exitCode, string checkId, string target, string detail)
        {
            findings.Add(new ReadinessFinding(checkId, target, "FAIL", "ERROR", detail));
            if (firstFailure == 0)
                firstFailure = exitCode;
        }

        string? convergedVersion = null;
        string? convergedRevision = null;
        bool releaseConverged = false;

        using (HttpMessageHandler handler = createHandler())
        using (var client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(8)
        })
        {
            var observedReleases = new List<(string Host, string Version, string Revision)>();
            foreach (string host in Config.ApprovedHosts)
            {
                Uri releaseUri = new($"https://{host}/release.json");
                var releaseCheck = await CheckReleaseOriginAsync(client, releaseUri, ct);
                if (releaseCheck.Error is not null)
                {
                    RecordFailure(11, "release-json", releaseUri.AbsoluteUri, releaseCheck.Error);
                }
                else
                {
                    observedReleases.Add((host, releaseCheck.Version!, releaseCheck.Revision!));
                    findings.Add(new ReadinessFinding(
                        "release-json",
                        releaseUri.AbsoluteUri,
                        "PASS",
                        "INFO",
                        $"HTTP 200 {releaseCheck.MediaType} version={releaseCheck.Version} revision={releaseCheck.Revision}"));
                }
            }

            var distinctReleases = observedReleases
                .Select(item => (item.Version, item.Revision))
                .Distinct()
                .ToList();

            if (observedReleases.Count == Config.ApprovedHosts.Length && distinctReleases.Count == 1)
            {
                releaseConverged = true;
                (convergedVersion, convergedRevision) = distinctReleases[0];
                findings.Add(new ReadinessFinding(
                    "release-convergence",
                    "all-4-origins",
                    "PASS",
                    "INFO",
                    $"All 4 HTTPS origins serve identical version={convergedVersion} revision={convergedRevision}."));
            }
            else
            {
                string summary = observedReleases.Count == 0
                    ? "no origins returned a valid /release.json payload"
                    : string.Join(", ", observedReleases.Select(r => $"{r.Host}={r.Version}@{r.Revision}"));
                RecordFailure(
                    11,
                    "release-convergence",
                    "all-4-origins",
                    $"Expected identical /release.json across all {Config.ApprovedHosts.Length} origins; observed [{summary}].");
            }

            foreach (CoreRouteSpec route in CoreRoutes)
            {
                Uri routeUri = new($"https://{Config.ApexHost}{route.Path}");
                string? routeError = await CheckCoreRouteAsync(client, routeUri, route, ct);
                if (routeError is not null)
                {
                    RecordFailure(12, route.CheckId, routeUri.AbsoluteUri, routeError);
                }
                else
                {
                    findings.Add(new ReadinessFinding(
                        route.CheckId,
                        routeUri.AbsoluteUri,
                        "PASS",
                        "INFO",
                        "HTTP 200 with expected content-type and markers."));
                }
            }
        }

        foreach (string domain in Config.AuditDomains)
        {
            await CheckDomainDnsPostureAsync(domain, queryDnsAsync, findings, RecordFailure, ct);
        }

        int passCount = findings.Count(f => f.Status == "PASS");
        int warnCount = findings.Count(f => f.Status == "WARN");
        int failCount = findings.Count(f => f.Status == "FAIL");
        string overallStatus = failCount > 0
            ? "FAIL"
            : warnCount > 0
                ? "WARN"
                : "PASS";

        if (jsonOutput)
        {
            WriteJsonReport(
                output,
                overallStatus,
                firstFailure,
                releaseConverged,
                convergedVersion,
                convergedRevision,
                passCount,
                warnCount,
                failCount,
                findings);
        }
        else
        {
            WriteTextReport(
                output,
                overallStatus,
                releaseConverged,
                convergedVersion,
                convergedRevision,
                passCount,
                warnCount,
                failCount,
                findings);
        }

        return firstFailure;
    }

    private static async Task<(string? Version, string? Revision, string? MediaType, string? Error)> CheckReleaseOriginAsync(
        HttpClient client,
        Uri releaseUri,
        CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync(releaseUri, ct);
            int statusCode = (int)response.StatusCode;
            if (statusCode != 200)
                return (null, null, null, $"returned HTTP {statusCode}; expected 200.");

            string mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                return (null, null, null,
                    $"unexpected content-type '{(mediaType.Length == 0 ? "(absent)" : mediaType)}'; expected application/json.");
            }

            string payload = await response.Content.ReadAsStringAsync(ct);
            var parsed = TryParseReleasePayload(payload);
            return parsed.Error is not null
                ? (null, null, null, parsed.Error)
                : (parsed.Version, parsed.Revision, mediaType, null);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            return (null, null, null, $"request timed out: {ex.Message}");
        }
        catch (HttpRequestException ex)
        {
            return (null, null, null, $"request failed: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            return (null, null, null, $"response decoding failed: {ex.Message}");
        }
    }

    internal static (string? Version, string? Revision, string? Error) TryParseReleasePayload(string payload)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return (null, null, "/release.json root must be a JSON object.");

            string? version = document.RootElement.TryGetProperty("version", out JsonElement vProp)
                && vProp.ValueKind == JsonValueKind.String
                    ? vProp.GetString()
                    : null;
            if (version is null || !SemverPattern.IsMatch(version))
                return (null, null, "missing or invalid semver 'version' property.");

            string? revision = document.RootElement.TryGetProperty("revision", out JsonElement rProp)
                && rProp.ValueKind == JsonValueKind.String
                    ? rProp.GetString()
                    : null;
            if (revision is null || !RevisionShaPattern.IsMatch(revision))
                return (null, null, "missing or invalid 40-char lowercase hex 'revision' property.");

            return (version, revision, null);
        }
        catch (JsonException ex)
        {
            return (null, null, $"malformed JSON: {ex.Message}");
        }
    }

    private static async Task<string?> CheckCoreRouteAsync(
        HttpClient client,
        Uri routeUri,
        CoreRouteSpec spec,
        CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync(routeUri, ct);
            int statusCode = (int)response.StatusCode;
            if (statusCode != 200)
                return $"returned HTTP {statusCode}; expected 200.";

            string mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!spec.AllowedMediaTypes.Any(expected =>
                    string.Equals(mediaType, expected, StringComparison.OrdinalIgnoreCase)))
            {
                return $"unexpected content-type '{(mediaType.Length == 0 ? "(absent)" : mediaType)}'; "
                    + $"expected [{string.Join(", ", spec.AllowedMediaTypes)}].";
            }

            string body = await response.Content.ReadAsStringAsync(ct);
            foreach (string marker in spec.RequiredMarkers)
            {
                if (!body.Contains(marker, StringComparison.Ordinal))
                    return $"missing expected content marker '{marker}'.";
            }

            if (spec.ExpectedCanonicalUrl is not null)
            {
                var (canonicalResult, canonicalHref) = CanonicalParser.Extract(body);
                if (canonicalResult != CanonicalResult.Ok || canonicalHref != spec.ExpectedCanonicalUrl)
                {
                    return $"expected canonical '{spec.ExpectedCanonicalUrl}', "
                        + $"got '{canonicalHref ?? canonicalResult.ToString()}'.";
                }
            }

            return null;
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            return $"request timed out: {ex.Message}";
        }
        catch (HttpRequestException ex)
        {
            return $"request failed: {ex.Message}";
        }
        catch (InvalidOperationException ex)
        {
            return $"response decoding failed: {ex.Message}";
        }
    }

    private static async Task CheckDomainDnsPostureAsync(
        string domain,
        Func<string, DnsRecordType, CancellationToken, Task<DnsQueryResult>> queryDnsAsync,
        List<ReadinessFinding> findings,
        Action<int, string, string, string> recordFailure,
        CancellationToken ct)
    {
        DnsQueryResult mxResult = await queryDnsAsync(domain, DnsRecordType.Mx, ct);
        var validMx = mxResult.Status == DnsLookupStatus.NoError
            ? mxResult.Records.Where(IsNonNullMxRecord).ToList()
            : [];
        if (mxResult.Status != DnsLookupStatus.NoError || validMx.Count == 0)
        {
            string reason = mxResult.Status == DnsLookupStatus.Error
                ? $"MX query error: {mxResult.Diagnostic ?? "lookup failed"}"
                : $"no active MX record found ({mxResult.Status}).";
            recordFailure(13, "dns-mx", domain, reason);
        }
        else
        {
            findings.Add(new ReadinessFinding(
                "dns-mx",
                domain,
                "PASS",
                "INFO",
                $"MX present ({validMx.Count} record(s): {string.Join("; ", validMx)})."));
        }

        DnsQueryResult txtResult = await queryDnsAsync(domain, DnsRecordType.Txt, ct);
        if (txtResult.Status == DnsLookupStatus.Error)
        {
            string errorDetail = $"TXT query error: {txtResult.Diagnostic ?? "lookup failed"}";
            recordFailure(13, "dns-spf", domain, errorDetail);
            recordFailure(13, "dns-google-site-verification", domain, errorDetail);
        }
        else
        {
            var spfRecords = txtResult.Records.Where(IsSpfRecord).ToList();
            if (spfRecords.Count == 0)
            {
                recordFailure(13, "dns-spf", domain, "missing v=spf1 TXT record.");
            }
            else if (spfRecords.Count > 1)
            {
                recordFailure(
                    13,
                    "dns-spf",
                    domain,
                    $"multiple v=spf1 TXT records ({spfRecords.Count} found; RFC 7208 permerror).");
            }
            else
            {
                findings.Add(new ReadinessFinding(
                    "dns-spf",
                    domain,
                    "PASS",
                    "INFO",
                    $"SPF TXT present ({spfRecords[0]})."));
            }

            int gsvCount = txtResult.Records.Count(IsGoogleSiteVerificationRecord);
            if (gsvCount == 0)
            {
                recordFailure(
                    13,
                    "dns-google-site-verification",
                    domain,
                    "missing google-site-verification TXT record.");
            }
            else
            {
                findings.Add(new ReadinessFinding(
                    "dns-google-site-verification",
                    domain,
                    "PASS",
                    "INFO",
                    $"google-site-verification TXT present ({gsvCount} record(s))."));
            }
        }

        string dmarcHost = $"_dmarc.{domain}";
        DnsQueryResult dmarcResult = await queryDnsAsync(dmarcHost, DnsRecordType.Txt, ct);
        if (dmarcResult.Status == DnsLookupStatus.Error)
        {
            recordFailure(
                13,
                "dns-dmarc",
                dmarcHost,
                $"DMARC TXT query error: {dmarcResult.Diagnostic ?? "lookup failed"}");
            return;
        }

        var dmarcVersionRecords = dmarcResult.Status == DnsLookupStatus.NoError
            ? dmarcResult.Records.Where(HasDmarcVersionTag).ToList()
            : [];
        if (dmarcResult.Status == DnsLookupStatus.NxDomain || dmarcVersionRecords.Count == 0)
        {
            string stateLabel = dmarcResult.Status == DnsLookupStatus.NxDomain
                ? "NXDOMAIN"
                : "no v=DMARC1 TXT record";
            findings.Add(new ReadinessFinding(
                "dns-dmarc",
                dmarcHost,
                "WARN",
                "ADVISORY",
                $"Missing _dmarc TXT policy ({stateLabel}); publish v=DMARC1 TXT before external inquiry cutover."));
        }
        else if (dmarcVersionRecords.Count > 1)
        {
            findings.Add(new ReadinessFinding(
                "dns-dmarc",
                dmarcHost,
                "WARN",
                "ADVISORY",
                $"Invalid _dmarc TXT posture (multiple v=DMARC1 records: {dmarcVersionRecords.Count}); publish a single v=DMARC1 TXT policy before external inquiry cutover."));
        }
        else if (!IsDmarcRecord(dmarcVersionRecords[0]))
        {
            findings.Add(new ReadinessFinding(
                "dns-dmarc",
                dmarcHost,
                "WARN",
                "ADVISORY",
                "Invalid _dmarc TXT policy (malformed v=DMARC1 record); fix DMARC tag syntax before external inquiry cutover."));
        }
        else
        {
            findings.Add(new ReadinessFinding(
                "dns-dmarc",
                dmarcHost,
                "PASS",
                "INFO",
                $"DMARC TXT present ({dmarcVersionRecords[0]})."));
        }
    }

    private static bool IsNonNullMxRecord(string record)
    {
        if (record.Length == 0 || !record.Equals(record.Trim(), StringComparison.Ordinal))
            return false;

        int space = record.IndexOf(' ');
        string exchange;
        if (space >= 0)
        {
            if (!ushort.TryParse(record[..space], out _))
                return false;
            exchange = record[(space + 1)..];
        }
        else
        {
            if (ushort.TryParse(record, out _))
                return false;
            exchange = record;
        }

        if (exchange.EndsWith('.'))
            exchange = exchange[..^1];
        if (exchange.Length is 0 or > 253)
            return false;

        foreach (string label in exchange.Split('.'))
        {
            if (label.Length is 0 or > 63
                || !char.IsAsciiLetterOrDigit(label[0])
                || !char.IsAsciiLetterOrDigit(label[^1]))
            {
                return false;
            }

            if (label.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-'))
                return false;
        }

        return true;
    }

    private static bool IsSpfRecord(string record) =>
        record.Equals("v=spf1", StringComparison.OrdinalIgnoreCase)
        || record.StartsWith("v=spf1 ", StringComparison.OrdinalIgnoreCase);

    private static bool IsGoogleSiteVerificationRecord(string record) =>
        record.StartsWith("google-site-verification=", StringComparison.Ordinal)
        && record.Length > "google-site-verification=".Length;

    internal static bool HasDmarcVersionTag(string record)
    {
        ReadOnlySpan<char> firstSegment = record.AsSpan().Trim(" \t");
        int semi = firstSegment.IndexOf(';');
        if (semi >= 0)
            firstSegment = firstSegment[..semi];

        return TrySplitDmarcTag(firstSegment, out ReadOnlySpan<char> key, out ReadOnlySpan<char> val)
            && key.Equals("v", StringComparison.OrdinalIgnoreCase)
            && val.Equals("DMARC1", StringComparison.Ordinal);
    }

    internal static bool IsDmarcRecord(string record)
    {
        ReadOnlySpan<char> trimmed = record.AsSpan().Trim(" \t");
        if (trimmed.EndsWith(';'))
            trimmed = trimmed[..^1].TrimEnd(" \t");

        string[] rawTags = trimmed.ToString().Split(';');
        if (rawTags.Length < 2)
            return false;

        var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rawTags.Length; i++)
        {
            if (!TrySplitDmarcTag(rawTags[i], out ReadOnlySpan<char> keySpan, out ReadOnlySpan<char> valSpan))
                return false;

            string key = keySpan.ToString();
            string val = valSpan.ToString();
            if (!seenTags.Add(key))
                return false;

            bool isValidTag = i switch
            {
                0 => key.Equals("v", StringComparison.OrdinalIgnoreCase)
                    && val.Equals("DMARC1", StringComparison.Ordinal),
                1 => key.Equals("p", StringComparison.OrdinalIgnoreCase)
                    && IsDmarcPolicy(val),
                _ => IsValidOptionalDmarcTag(key, val)
            };
            if (!isValidTag)
                return false;
        }

        return true;
    }

    private static bool TrySplitDmarcTag(
        ReadOnlySpan<char> rawTag,
        out ReadOnlySpan<char> key,
        out ReadOnlySpan<char> val)
    {
        int eq = rawTag.IndexOf('=');
        if (eq < 0)
        {
            key = default;
            val = default;
            return false;
        }

        key = rawTag[..eq].Trim(" \t");
        val = rawTag[(eq + 1)..].Trim(" \t");
        return IsDmarcTagName(key) && IsDmarcTagValue(val);
    }

    private static bool IsDmarcTagName(ReadOnlySpan<char> key)
    {
        if (key.IsEmpty || !char.IsAsciiLetter(key[0]))
            return false;

        for (int i = 1; i < key.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(key[i]) && key[i] != '_')
                return false;
        }

        return true;
    }

    private static bool IsDmarcTagValue(ReadOnlySpan<char> val)
    {
        if (val.IsEmpty)
            return false;

        for (int i = 0; i < val.Length; i++)
        {
            if (val[i] is < ' ' or > '~')
                return false;
        }

        return true;
    }

    private static bool IsDmarcPolicy(string val) =>
        val.Equals("none", StringComparison.OrdinalIgnoreCase)
        || val.Equals("quarantine", StringComparison.OrdinalIgnoreCase)
        || val.Equals("reject", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidOptionalDmarcTag(string key, string val)
    {
        if (key.Equals("sp", StringComparison.OrdinalIgnoreCase))
            return IsDmarcPolicy(val);
        if (key.Equals("adkim", StringComparison.OrdinalIgnoreCase)
            || key.Equals("aspf", StringComparison.OrdinalIgnoreCase))
        {
            return val.Equals("r", StringComparison.OrdinalIgnoreCase)
                || val.Equals("s", StringComparison.OrdinalIgnoreCase);
        }
        if (key.Equals("pct", StringComparison.OrdinalIgnoreCase))
        {
            return val.Length is >= 1 and <= 3
                && int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out int pct)
                && pct <= 100;
        }
        if (key.Equals("ri", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out _);
        if (key.Equals("fo", StringComparison.OrdinalIgnoreCase))
            return val.Split(':').All(IsDmarcFailureOption);
        if (key.Equals("rf", StringComparison.OrdinalIgnoreCase))
            return val.Split(':').All(IsDmarcReportFormat);
        if (key.Equals("rua", StringComparison.OrdinalIgnoreCase)
            || key.Equals("ruf", StringComparison.OrdinalIgnoreCase))
        {
            return val.Split(',').All(IsValidDmarcUri);
        }

        return true;
    }

    private static bool IsDmarcFailureOption(string option)
    {
        ReadOnlySpan<char> trimmed = option.AsSpan().Trim(" \t");
        return trimmed.Length == 1 && "01dsDS".Contains(trimmed[0]);
    }

    private static bool IsDmarcReportFormat(string format)
    {
        ReadOnlySpan<char> trimmed = format.AsSpan().Trim(" \t");
        if (trimmed.IsEmpty || !char.IsAsciiLetterOrDigit(trimmed[0]) || !char.IsAsciiLetterOrDigit(trimmed[^1]))
            return false;

        for (int i = 1; i < trimmed.Length - 1; i++)
        {
            if (!char.IsAsciiLetterOrDigit(trimmed[i]) && trimmed[i] != '-')
                return false;
        }

        return true;
    }

    private static bool IsValidDmarcUri(string item)
    {
        ReadOnlySpan<char> trimmed = item.AsSpan().Trim(" \t");
        int bang = trimmed.LastIndexOf('!');
        if (bang >= 0)
        {
            ReadOnlySpan<char> sizeSpec = trimmed[(bang + 1)..];
            if (!sizeSpec.IsEmpty && "kmgtKMGT".Contains(sizeSpec[^1]))
                sizeSpec = sizeSpec[..^1];
            if (!ulong.TryParse(sizeSpec, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return false;
            trimmed = trimmed[..bang];
        }

        return Uri.TryCreate(trimmed.ToString(), UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "mailto" or "https" or "http"
            && (uri.Scheme != "mailto" || uri.UserInfo.Length > 0);
    }

    private static void WriteTextReport(
        TextWriter output,
        string overallStatus,
        bool releaseConverged,
        string? version,
        string? revision,
        int passCount,
        int warnCount,
        int failCount,
        IReadOnlyList<ReadinessFinding> findings)
    {
        foreach (ReadinessFinding finding in findings)
        {
            string prefix = finding.Status == "FAIL" ? "::error::" : string.Empty;
            output.WriteLine(
                $"{prefix}[{finding.Status}] [{finding.Severity}] {finding.CheckId} ({finding.Target}): {finding.Detail}");
        }

        string releaseLabel = releaseConverged ? $"{version}@{revision}" : "diverged";
        output.WriteLine(
            $"Readiness audit summary: status={overallStatus} release={releaseLabel} pass={passCount} warn={warnCount} fail={failCount}");
    }

    private static void WriteJsonReport(
        TextWriter output,
        string overallStatus,
        int exitCode,
        bool releaseConverged,
        string? version,
        string? revision,
        int passCount,
        int warnCount,
        int failCount,
        IReadOnlyList<ReadinessFinding> findings)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("overallStatus", overallStatus);
            writer.WriteNumber("exitCode", exitCode);
            writer.WriteStartObject("convergedRelease");
            writer.WriteBoolean("converged", releaseConverged);
            writer.WriteString("version", version);
            writer.WriteString("revision", revision);
            writer.WriteEndObject();
            writer.WriteStartObject("counts");
            writer.WriteNumber("pass", passCount);
            writer.WriteNumber("warn", warnCount);
            writer.WriteNumber("fail", failCount);
            writer.WriteEndObject();
            writer.WriteStartArray("findings");
            foreach (ReadinessFinding finding in findings)
            {
                writer.WriteStartObject();
                writer.WriteString("checkId", finding.CheckId);
                writer.WriteString("target", finding.Target);
                writer.WriteString("status", finding.Status);
                writer.WriteString("severity", finding.Severity);
                writer.WriteString("detail", finding.Detail);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        output.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
    }
}

// ── Minimal RFC 1035 MX/TXT wire client (zero third-party dependencies) ───────

static class DnsWireClient
{
    private const string TruncatedDiagnostic = "DNS UDP response truncated.";
    private static readonly TimeSpan DefaultLookupTimeout = TimeSpan.FromSeconds(6);

    public static Task<DnsQueryResult> QueryLiveAsync(
        string domain,
        DnsRecordType recordType,
        CancellationToken ct) =>
        QueryAcrossServersAsync(
            domain,
            recordType,
            SelectDnsServers(
                NetworkInterface.GetAllNetworkInterfaces()
                    .Select(ni => (
                        Equals(ni.OperationalStatus, OperationalStatus.Up),
                        (IEnumerable<IPAddress>)ni.GetIPProperties().DnsAddresses))),
            SendUdpAsync,
            SendTcpAsync,
            DefaultLookupTimeout,
            ct);

    internal static ushort CreateQueryId() =>
        (ushort)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);

    internal static IReadOnlyList<IPAddress> SelectDnsServers(
        IEnumerable<(bool IsUp, IEnumerable<IPAddress> Addresses)> adapters)
    {
        var activeAddresses = adapters
            .Where(adapter => adapter.IsUp)
            .SelectMany(adapter => adapter.Addresses)
            .ToList();

        var ordered = activeAddresses
            .Where(ip =>
                ip.AddressFamily == AddressFamily.InterNetwork
                && !ip.Equals(IPAddress.Any)
                && !ip.Equals(IPAddress.Broadcast))
            .Concat(activeAddresses.Where(ip =>
                ip.AddressFamily == AddressFamily.InterNetworkV6
                && !ip.Equals(IPAddress.IPv6Any)
                && !ip.IsIPv6SiteLocal
                && (!ip.IsIPv6LinkLocal || ip.ScopeId != 0)))
            .Distinct()
            .ToList();

        return ordered.Count > 0 ? ordered : [IPAddress.Parse("1.1.1.1")];
    }

    internal static async Task<DnsQueryResult> QueryAcrossServersAsync(
        string domain,
        DnsRecordType recordType,
        IReadOnlyList<IPAddress> servers,
        Func<IPEndPoint, byte[], CancellationToken, Task<byte[]>> sendUdpAsync,
        Func<IPEndPoint, byte[], CancellationToken, Task<byte[]>> sendTcpAsync,
        TimeSpan lookupTimeout,
        CancellationToken ct)
    {
        if (servers.Count == 0)
            return new DnsQueryResult(DnsLookupStatus.Error, [], "No DNS resolvers available.");

        var stopwatch = Stopwatch.StartNew();
        DnsQueryResult lastResult = new(DnsLookupStatus.Error, [], "DNS query timed out.");
        for (int i = 0; i < servers.Count; i++)
        {
            TimeSpan remaining = lookupTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
                break;

            TimeSpan attemptTimeout = remaining / (servers.Count - i);
            IPEndPoint endpoint = new(servers[i], 53);
            ushort queryId = CreateQueryId();
            lastResult = await QueryWithTransportAsync(
                domain,
                recordType,
                queryId,
                (packet, token) => sendUdpAsync(endpoint, packet, token),
                (packet, token) => sendTcpAsync(endpoint, packet, token),
                attemptTimeout,
                ct);
            if (lastResult.Status != DnsLookupStatus.Error)
                return lastResult;
        }

        return lastResult;
    }

    internal static async Task<DnsQueryResult> QueryWithTransportAsync(
        string domain,
        DnsRecordType recordType,
        ushort queryId,
        Func<byte[], CancellationToken, Task<byte[]>> sendUdpAsync,
        Func<byte[], CancellationToken, Task<byte[]>> sendTcpAsync,
        TimeSpan queryTimeout,
        CancellationToken ct)
    {
        byte[] query = BuildQuery(queryId, domain, recordType);
        using var queryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        queryCts.CancelAfter(queryTimeout);
        try
        {
            byte[] udpPacket = await sendUdpAsync(query, queryCts.Token);
            DnsQueryResult parsed = ParseResponse(udpPacket, queryId, domain, recordType);
            if (parsed.Status == DnsLookupStatus.Error && parsed.Diagnostic == TruncatedDiagnostic)
            {
                byte[] tcpPacket = await sendTcpAsync(query, queryCts.Token);
                return ParseResponse(tcpPacket, queryId, domain, recordType);
            }

            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS query timed out.");
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return new DnsQueryResult(DnsLookupStatus.Error, [], ex.Message);
        }
    }

    internal static byte[] BuildQuery(ushort queryId, string domain, DnsRecordType recordType)
    {
        string normalized = NormalizeDomainName(domain);
        string[] labels = normalized.Split('.', StringSplitOptions.RemoveEmptyEntries);
        using var buffer = new MemoryStream(64);
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header[0..2], queryId);
        BinaryPrimitives.WriteUInt16BigEndian(header[2..4], 0x0100); // RD=1
        BinaryPrimitives.WriteUInt16BigEndian(header[4..6], 1);      // QDCOUNT=1
        BinaryPrimitives.WriteUInt16BigEndian(header[10..12], 1);    // ARCOUNT=1 (EDNS0 OPT)
        buffer.Write(header);

        foreach (byte[] ascii in labels.Select(Encoding.ASCII.GetBytes))
        {
            buffer.WriteByte((byte)ascii.Length);
            buffer.Write(ascii);
        }
        buffer.WriteByte(0); // root label

        Span<byte> footer = stackalloc byte[15];
        BinaryPrimitives.WriteUInt16BigEndian(footer[0..2], (ushort)recordType);
        BinaryPrimitives.WriteUInt16BigEndian(footer[2..4], 1); // CLASS IN
        footer[4] = 0; // EDNS0 root name
        BinaryPrimitives.WriteUInt16BigEndian(footer[5..7], 41);   // OPT pseudo-RR
        BinaryPrimitives.WriteUInt16BigEndian(footer[7..9], 4096); // 4096-byte UDP payload
        buffer.Write(footer);
        return buffer.ToArray();
    }

    private static string NormalizeDomainName(string domain) =>
        domain.Trim().TrimEnd('.');

    internal static DnsQueryResult ParseResponse(
        ReadOnlySpan<byte> packet,
        ushort expectedId,
        string expectedDomain,
        DnsRecordType expectedType)
    {
        if (packet.Length < 12)
            return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS packet shorter than 12-byte header.");

        ushort id = BinaryPrimitives.ReadUInt16BigEndian(packet[0..2]);
        if (id != expectedId)
            return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS transaction ID mismatch.");

        if ((packet[2] & 0x80) == 0)
            return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS packet is not a response.");

        ushort questionCount = BinaryPrimitives.ReadUInt16BigEndian(packet[4..6]);
        if (questionCount != 1)
            return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS question count mismatch.");

        int offset = 12;
        if (!TryReadName(packet, ref offset, packet.Length, out string questionName) || offset + 4 > packet.Length)
            return new DnsQueryResult(DnsLookupStatus.Error, [], "Malformed DNS question section.");

        ushort qType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
        ushort qClass = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 2, 2));
        offset += 4;

        if (!questionName.Equals(NormalizeDomainName(expectedDomain), StringComparison.OrdinalIgnoreCase)
            || qType != (ushort)expectedType
            || qClass != 1)
        {
            return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS question mismatch.");
        }

        if ((packet[2] & 0x02) != 0)
            return new DnsQueryResult(DnsLookupStatus.Error, [], TruncatedDiagnostic);

        int rcode = packet[3] & 0x0F;
        if (rcode == 3)
            return new DnsQueryResult(DnsLookupStatus.NxDomain, []);
        if (rcode != 0)
            return new DnsQueryResult(DnsLookupStatus.Error, [], $"DNS server returned RCODE {rcode}.");

        ushort answerCount = BinaryPrimitives.ReadUInt16BigEndian(packet[6..8]);

        var typedRecords = new List<(string Owner, string Value)>();
        var cnameRecords = new List<(string Owner, string Target)>();
        for (int a = 0; a < answerCount; a++)
        {
            if (!TryReadName(packet, ref offset, packet.Length, out string answerOwner)
                || offset + 10 > packet.Length)
            {
                return new DnsQueryResult(DnsLookupStatus.Error, [], "Malformed DNS answer header.");
            }

            ushort rrType = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            ushort rrClass = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 2, 2));
            ushort rdLength = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 8, 2));
            offset += 10;
            int rdataEnd = offset + rdLength;
            if (rdataEnd > packet.Length)
                return new DnsQueryResult(DnsLookupStatus.Error, [], "DNS answer RDATA exceeds packet length.");

            if (rrClass == 1 && rrType == (ushort)DnsRecordType.Cname)
            {
                if (!TryReadCnameRdata(packet, offset, rdataEnd, out string target))
                    return new DnsQueryResult(DnsLookupStatus.Error, [], "Malformed DNS CNAME RDATA.");
                cnameRecords.Add((answerOwner, target));
            }
            else if (rrClass == 1 && rrType == (ushort)expectedType)
            {
                if (expectedType == DnsRecordType.Txt)
                {
                    if (!TryReadTxtRdata(packet, offset, rdataEnd, out string txt))
                        return new DnsQueryResult(DnsLookupStatus.Error, [], "Malformed DNS TXT RDATA.");
                    typedRecords.Add((answerOwner, txt));
                }
                else
                {
                    if (!TryReadMxRdata(packet, offset, rdataEnd, out string mx))
                        return new DnsQueryResult(DnsLookupStatus.Error, [], "Malformed DNS MX RDATA.");
                    typedRecords.Add((answerOwner, mx));
                }
            }

            offset = rdataEnd;
        }

        string acceptedOwner = NormalizeDomainName(expectedDomain);
        var visitedOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            acceptedOwner
        };
        var cnameSourceOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            string[] targets = cnameRecords
                .Where(record => acceptedOwner.Equals(record.Owner, StringComparison.OrdinalIgnoreCase))
                .Select(record => record.Target)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (targets.Length == 0)
                break;
            if (targets.Length > 1)
            {
                return new DnsQueryResult(
                    DnsLookupStatus.Error,
                    [],
                    $"DNS CNAME chain branches at {acceptedOwner}.");
            }

            cnameSourceOwners.Add(acceptedOwner);
            string target = targets[0];
            if (target.Length == 0 || !visitedOwners.Add(target))
            {
                return new DnsQueryResult(
                    DnsLookupStatus.Error,
                    [],
                    $"DNS CNAME chain is cyclic or targets the root at {acceptedOwner}.");
            }

            acceptedOwner = target;
        }

        if (typedRecords.Any(record => cnameSourceOwners.Contains(record.Owner)))
        {
            return new DnsQueryResult(
                DnsLookupStatus.Error,
                [],
                "DNS response contains requested data at a CNAME source owner.");
        }

        string[] acceptedRecords = typedRecords
            .Where(record => acceptedOwner.Equals(record.Owner, StringComparison.OrdinalIgnoreCase))
            .Select(record => record.Value)
            .ToArray();
        return new DnsQueryResult(DnsLookupStatus.NoError, acceptedRecords);
    }

    private static bool TryReadTxtRdata(
        ReadOnlySpan<byte> packet,
        int offset,
        int rdataEnd,
        out string value)
    {
        var sb = new StringBuilder();
        int cursor = offset;
        while (cursor < rdataEnd)
        {
            int segmentLength = packet[cursor++];
            if (cursor + segmentLength > rdataEnd)
            {
                value = string.Empty;
                return false;
            }
            sb.Append(Encoding.UTF8.GetString(packet.Slice(cursor, segmentLength)));
            cursor += segmentLength;
        }

        value = sb.ToString();
        return true;
    }

    private static bool TryReadMxRdata(
        ReadOnlySpan<byte> packet,
        int offset,
        int rdataEnd,
        out string value)
    {
        if (offset + 3 > rdataEnd)
        {
            value = string.Empty;
            return false;
        }

        ushort preference = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
        int nameOffset = offset + 2;
        if (!TryReadName(packet, ref nameOffset, rdataEnd, out string exchange) || nameOffset != rdataEnd)
        {
            value = string.Empty;
            return false;
        }

        value = exchange.Length == 0 ? $"{preference} ." : $"{preference} {exchange}";
        return true;
    }

    private static bool TryReadCnameRdata(
        ReadOnlySpan<byte> packet,
        int offset,
        int rdataEnd,
        out string target)
    {
        int nameOffset = offset;
        if (TryReadName(packet, ref nameOffset, rdataEnd, out target))
            return nameOffset == rdataEnd;

        target = string.Empty;
        return false;
    }

    private static bool TryReadName(
        ReadOnlySpan<byte> packet,
        ref int offset,
        int initialLimit,
        out string name)
    {
        var labels = new List<string>();
        int cursor = offset;
        int limit = initialLimit;
        bool jumped = false;
        int jumps = 0;

        while (true)
        {
            if (cursor >= limit)
            {
                name = string.Empty;
                return false;
            }

            byte len = packet[cursor];
            if (len == 0)
            {
                cursor++;
                if (!jumped)
                    offset = cursor;
                name = string.Join('.', labels);
                return true;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (cursor + 1 >= limit || ++jumps > 16)
                {
                    name = string.Empty;
                    return false;
                }

                int pointer = ((len & 0x3F) << 8) | packet[cursor + 1];
                if (!jumped)
                    offset = cursor + 2;
                jumped = true;
                limit = packet.Length;
                cursor = pointer;
                continue;
            }

            if ((len & 0xC0) != 0 || cursor + 1 + len > limit)
            {
                name = string.Empty;
                return false;
            }

            labels.Add(FormatDnsLabel(packet.Slice(cursor + 1, len)));
            cursor += 1 + len;
        }
    }

    private static string FormatDnsLabel(ReadOnlySpan<byte> label)
    {
        var formatted = new StringBuilder(label.Length);
        foreach (byte value in label)
        {
            if (value is >= 0x21 and <= 0x7E
                && value != (byte)'.'
                && value != (byte)'\\')
            {
                formatted.Append((char)value);
                continue;
            }

            formatted.Append('\\');
            formatted.Append(value.ToString("D3", CultureInfo.InvariantCulture));
        }

        return formatted.ToString();
    }

    private static async Task<byte[]> SendUdpAsync(
        IPEndPoint endpoint,
        byte[] query,
        CancellationToken ct)
    {
        using var udp = new UdpClient(endpoint.AddressFamily);
        udp.Connect(endpoint);
        await udp.SendAsync(query, ct);
        return (await udp.ReceiveAsync(ct)).Buffer;
    }

    private static async Task<byte[]> SendTcpAsync(
        IPEndPoint endpoint,
        byte[] query,
        CancellationToken ct)
    {
        using var tcp = new TcpClient(endpoint.AddressFamily);
        await tcp.ConnectAsync(endpoint.Address, endpoint.Port, ct);
        await using NetworkStream stream = tcp.GetStream();
        return await ExchangeTcpFrameAsync(stream, stream, query, ct);
    }

    internal static async Task<byte[]> ExchangeTcpFrameAsync(
        Stream writeStream,
        Stream readStream,
        byte[] query,
        CancellationToken ct)
    {
        byte[] lenBuf = [(byte)(query.Length >> 8), (byte)query.Length];
        await writeStream.WriteAsync(lenBuf, ct);
        await writeStream.WriteAsync(query, ct);
        await readStream.ReadExactlyAsync(lenBuf, ct);
        byte[] response = new byte[(lenBuf[0] << 8) | lenBuf[1]];
        await readStream.ReadExactlyAsync(response, ct);
        return response;
    }
}
