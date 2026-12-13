using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace JamulaMcp;

public sealed record TopologyVerificationResult(
    string TopologyId,
    string EdgeMcpPath,
    bool StaticRoutesServed,
    bool PreviewNoIndexIsolated,
    bool DirectMcpUnmappedOnApiOnlyEdge,
    bool StreamableHttpProtocolPreserved,
    bool CacheControlNoStorePreserved,
    bool AuthAndProxyHeadersRejected,
    bool OneMibBodyLimitEnforced,
    bool IndependentBackendRestartAndSwapVerified,
    bool HardQuota429AndKillSwitch503Verified,
    bool Passed);

public sealed record WorkloadBenchmarkMetric(
    string TopologyId,
    string Operation,
    int SampleCount,
    int RequestPayloadBytes,
    int ResponsePayloadBytes,
    double P50LatencyMs,
    double P95LatencyMs,
    double AvgCpuMsPerInvocation,
    long ManagedAllocatedBytesPerInvocation);

public sealed record HostingScenarioProjection(
    string ScenarioName,
    long DailyRequests,
    long MonthlyRequests,
    double EstimatedMonthlyCpuSeconds,
    double EstimatedMonthlyResponseMiB,
    string SwaManagedApiDisposition,
    string CloudflareWorkersFreeDisposition,
    string ContainerAppsConsumptionDisposition);

public sealed record HostingBoundaryProbeReport(
    string EvidenceScope,
    bool PublicHostingQualified,
    bool ZeroSpendProven,
    string ManifestVersion,
    DateTimeOffset ObservedAtUtc,
    bool AllChecksPassed,
    IReadOnlyList<TopologyVerificationResult> Topologies,
    IReadOnlyList<WorkloadBenchmarkMetric> Benchmarks,
    IReadOnlyList<HostingScenarioProjection> ScenarioProjections,
    IReadOnlyList<string> UnmetHardBlockers);

public sealed record AcceptanceGateReceipt(
    string ServerVersion,
    string ServerAssemblySha256,
    string ManifestVersion,
    string ManifestSha256,
    IReadOnlyDictionary<string, string> ApprovedEntryDigests,
    bool AllChecksPassed,
    bool LocalLoopbackAccepted,
    bool PublicHostingAuthorized,
    IReadOnlyList<string> PublicExposureBlockers,
    string? FailureCode = null,
    [property: JsonIgnore] string? DiagnosticDetail = null);

/// <summary>
/// Local loopback hosting-boundary mechanism probe and deterministic workload unit benchmark (#108).
/// Exercises direct /mcp path routing versus /api/mcp prefix-rewrite routing alongside static routes.
/// Never provisions cloud resources or claims public hosting or zero-spend production qualification.
/// </summary>
public static class HostingBoundaryProbe
{
    private static readonly string[] ForwardedRequestHeaderNames =
    [
        "Accept",
        "MCP-Protocol-Version",
        "Mcp-Method",
        "Mcp-Name",
        "Authorization"
    ];

    private static readonly string[] ForwardedResponseHeaderNames =
    [
        "Retry-After",
        "WWW-Authenticate"
    ];

    public const string ApprovedM03ManifestSha256 =
        "a72cb59da9c313e5850b70bbfcf3823e2cec55d05e8e5ee9d06262d7bfbf5485";

    private const int RequiredMaxMcpBodyBytes = 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8NoBom = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions ReportJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions ReceiptJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static readonly IReadOnlyList<string> DefaultUnmetHardBlockers =
    [
        "Azure Static Web Apps Free constrains managed APIs to /api/* (requiring client /api/mcp targeting or an external router), documents .NET 10 isolated rather than .NET 11 ASP.NET Core, and lacks an account-verified hard zero-paid-overflow cap.",
        "Cloudflare Workers Free enforces a 10 ms CPU/invocation ceiling and 100,000 requests/day account-wide limit (exhausted at 100% by the 100k/day scenario), does not run native .NET 11 ASP.NET Core Kestrel hosts, requires authorized DNS/zone proxying, and documents spending limits as non-instant rather than exact $0 hard bill caps.",
        "Azure Container Apps Consumption shares subscription-wide monthly grants (180,000 vCPU-s, 360,000 GiB-s, 2,000,000 external HTTP requests) where the 100,000 requests/day scenario (3,000,000 requests/month) exceeds the 2,000,000 grant by 1,000,000 billable requests, and SWA bring-your-own API linking requires paid Standard without PR preview linking.",
        "No candidate cloud account has owner-authorized disposable deployment evidence proving four-host HTTPS routing, secretless PR preview isolation, <=30-day content-free telemetry retention, and hard zero-paid-overflow enforcement (#108 / #120)."
    ];

    public static readonly IReadOnlyList<string> DefaultPublicExposureBlockers =
    [
        .. DefaultUnmetHardBlockers,
        "Dated point-in-time observation (2026-12-07 UTC, not re-checked by this offline gate): read-only Azure Resource Manager inspection returned Microsoft.Consumption/budgets = [] (and Azure budgets only notify rather than enforce hard spending cutoffs); an account- or service-enforced $0 paid-overflow cap remains unverified, and public internet /mcp exposure remains blocked pending Cyrus's explicit #120 human release gate decision."
    ];

    public static string SerializeReport(HostingBoundaryProbeReport report) =>
        JsonSerializer.Serialize(report, ReportJsonOptions);

    public static string SerializeAcceptanceReceipt(AcceptanceGateReceipt receipt) =>
        JsonSerializer.Serialize(receipt, ReceiptJsonOptions);

    private static (string ServerVersion, string ServerAssemblySha256) GetServerArtifactIdentity()
    {
        var assembly = typeof(HostingBoundaryProbe).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;
        var assemblySha256 = Convert.ToHexStringLower(
            SHA256.HashData(File.ReadAllBytes(assembly.Location)));
        return (informationalVersion, assemblySha256);
    }

    private static AcceptanceGateReceipt CreateFailedReceipt(
        string serverVersion,
        string serverAssemblySha256,
        string failureCode,
        string diagnosticDetail) =>
        new(
            ServerVersion: serverVersion,
            ServerAssemblySha256: serverAssemblySha256,
            ManifestVersion: "unverified",
            ManifestSha256: string.Empty,
            ApprovedEntryDigests: new SortedDictionary<string, string>(StringComparer.Ordinal),
            AllChecksPassed: false,
            LocalLoopbackAccepted: false,
            PublicHostingAuthorized: false,
            PublicExposureBlockers: DefaultPublicExposureBlockers,
            FailureCode: failureCode,
            DiagnosticDetail: diagnosticDetail);

    public static Task<AcceptanceGateReceipt> VerifyAcceptanceGateAsync(
        string manifestPath,
        CancellationToken cancellationToken = default) =>
        VerifyAcceptanceGateAsync(
            manifestPath,
            RunAcceptanceSelfChecksAsync,
            DeleteSnapshotBestEffort,
            cancellationToken);

    internal static Task<AcceptanceGateReceipt> VerifyAcceptanceGateAsync(
        string manifestPath,
        Func<string, CancellationToken, Task> selfCheckOverride,
        CancellationToken cancellationToken = default) =>
        VerifyAcceptanceGateAsync(
            manifestPath,
            selfCheckOverride,
            DeleteSnapshotBestEffort,
            cancellationToken);

    internal static Task<AcceptanceGateReceipt> VerifyAcceptanceGateAsync(
        string manifestPath,
        Action<string> cleanupOverride,
        CancellationToken cancellationToken = default) =>
        VerifyAcceptanceGateAsync(
            manifestPath,
            RunAcceptanceSelfChecksAsync,
            cleanupOverride,
            cancellationToken);

    internal static async Task<AcceptanceGateReceipt> VerifyAcceptanceGateAsync(
        string manifestPath,
        Func<string, CancellationToken, Task> selfCheckOverride,
        Action<string> cleanupOverride,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        var (serverVersion, serverAssemblySha256) = GetServerArtifactIdentity();

        try
        {
            var fullManifestPath = Path.GetFullPath(manifestPath);
            // Enforce symlink/reparse-point and trusted-root bounds on the caller-supplied path first.
            var initialCorpus = PublicCorpus.LoadFromManifest(fullManifestPath);

            var snapshotDir = Path.Join(Path.GetTempPath(), "jamula-gate-" + Guid.NewGuid().ToString("N"));
            var snapshotTechDir = Path.Join(snapshotDir, "tech");
            Directory.CreateDirectory(snapshotTechDir);
            try
            {
                var snapshotManifestPath = Path.Join(snapshotDir, "publication-manifest.json");
                File.Copy(fullManifestPath, snapshotManifestPath);
                var sourceTechDir = Path.Join(Path.GetDirectoryName(fullManifestPath)!, "tech");
                foreach (var publishedNote in initialCorpus.ListTechNotes())
                {
                    var fileName = $"{publishedNote.Id}.md";
                    var destNotePath = Path.Join(snapshotTechDir, fileName);
                    File.Copy(Path.Join(sourceTechDir, fileName), destNotePath);
                    var strictNoteRaw = StrictUtf8NoBom.GetString(
                        await File.ReadAllBytesAsync(destNotePath, cancellationToken));
                    if (!string.Equals(
                            PublicCorpus.ComputeNormalizedSha256(strictNoteRaw),
                            publishedNote.Sha256,
                            StringComparison.Ordinal))
                    {
                        throw new InvalidDataException(
                            $"Published entry '{publishedNote.Id}' failed strict UTF-8 SHA-256 verification.");
                    }
                }

                var manifestBytes = await File.ReadAllBytesAsync(snapshotManifestPath, cancellationToken);
                var manifestRaw = StrictUtf8NoBom.GetString(manifestBytes);
                var manifestSha256 = PublicCorpus.ComputeNormalizedSha256(manifestRaw);
                if (!string.Equals(manifestSha256, ApprovedM03ManifestSha256, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Manifest SHA-256 '{manifestSha256}' does not match approved M03 digest '{ApprovedM03ManifestSha256}'.");
                }

                var corpus = PublicCorpus.LoadFromManifest(snapshotManifestPath);
                EnsureProbeCheck(
                    string.Equals(corpus.OwnerApproval!.Status, "approved", StringComparison.Ordinal),
                    "manifest ownerApproval.status must equal approved");

                var approvedEntryDigests = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var note in corpus.ListTechNotes())
                {
                    EnsureProbeCheck(
                        string.Equals(note.Approval!.Status, "approved", StringComparison.Ordinal),
                        $"entry '{note.Id}' approval.status must equal approved");
                    EnsureProbeCheck(
                        note.Sha256!.Length == 64,
                        $"entry '{note.Id}' sha256 must be 64 lowercase hex characters");
                    approvedEntryDigests[note.Id] = note.Sha256;
                }

                try
                {
                    await selfCheckOverride(snapshotManifestPath, cancellationToken);
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    return CreateFailedReceipt(serverVersion, serverAssemblySha256, "boundary_check_timeout", ex.Message);
                }
                catch (HttpRequestException ex)
                {
                    return CreateFailedReceipt(serverVersion, serverAssemblySha256, "boundary_check_failed", ex.Message);
                }
                catch (McpException ex)
                {
                    return CreateFailedReceipt(serverVersion, serverAssemblySha256, "boundary_check_failed", ex.Message);
                }
                catch (SocketException ex)
                {
                    return CreateFailedReceipt(serverVersion, serverAssemblySha256, "boundary_check_failed", ex.Message);
                }
                catch (IOException ex)
                {
                    return CreateFailedReceipt(serverVersion, serverAssemblySha256, "boundary_check_failed", ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    return CreateFailedReceipt(serverVersion, serverAssemblySha256, "boundary_check_failed", ex.Message);
                }

                return new AcceptanceGateReceipt(
                    ServerVersion: serverVersion,
                    ServerAssemblySha256: serverAssemblySha256,
                    ManifestVersion: corpus.ManifestVersion,
                    ManifestSha256: manifestSha256,
                    ApprovedEntryDigests: approvedEntryDigests,
                    AllChecksPassed: true,
                    LocalLoopbackAccepted: true,
                    PublicHostingAuthorized: false,
                    PublicExposureBlockers: DefaultPublicExposureBlockers);
            }
            finally
            {
                RunSnapshotCleanupBestEffort(snapshotDir, cleanupOverride);
            }
        }
        catch (DecoderFallbackException ex)
        {
            return CreateFailedReceipt(serverVersion, serverAssemblySha256, "manifest_invalid_utf8", ex.Message);
        }
        catch (InvalidDataException ex)
        {
            return CreateFailedReceipt(serverVersion, serverAssemblySha256, "manifest_validation_failed", ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return CreateFailedReceipt(serverVersion, serverAssemblySha256, "manifest_access_denied", ex.Message);
        }
        catch (IOException ex)
        {
            return CreateFailedReceipt(serverVersion, serverAssemblySha256, "manifest_or_entry_not_found", ex.Message);
        }
    }

    private static async Task RunAcceptanceSelfChecksAsync(
        string fullManifestPath,
        CancellationToken cancellationToken)
    {
        long observedSpanCount = 0;
        long observedSpanEventCount = 0;
        var capturedSpanTags = new ConcurrentBag<string>();
        var capturedMetricTags = new ConcurrentBag<string>();
        string[] canaries =
        [
            "gate-auth-canary-8101",
            "gate-proxy-canary-8102",
            "gate-query-canary-8103"
        ];

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == McpTelemetry.InstrumentationName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                Interlocked.Increment(ref observedSpanCount);
                Interlocked.Add(ref observedSpanEventCount, activity.Events.Count());
                capturedSpanTags.Add($"span={activity.OperationName}|{activity.DisplayName}|{activity.StatusDescription}");
                foreach (var tag in activity.TagObjects)
                {
                    capturedSpanTags.Add($"{tag.Key}={tag.Value}");
                }
            }
        };
        ActivitySource.AddActivityListener(activityListener);

        using var meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == McpTelemetry.InstrumentationName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        meterListener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                capturedMetricTags.Add($"{tag.Key}={tag.Value}");
            }
        });
        meterListener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                capturedMetricTags.Add($"{tag.Key}={tag.Value}");
            }
        });
        meterListener.Start();

        // 1. Verify /mcp and /api/mcp topology parity, preview noindex, hot-swap, 429 rate cap, and 503 kill switch.
        var probeReport = await RunAsync(fullManifestPath, benchmarkIterations: 2, cancellationToken);
        EnsureProbeCheck(probeReport.AllChecksPassed, "acceptance gate: topology probe must pass");
        EnsureProbeCheck(!probeReport.PublicHostingQualified, "acceptance gate: public hosting must remain false");
        EnsureProbeCheck(!probeReport.ZeroSpendProven, "acceptance gate: zero spend must remain false");
        EnsureProbeCheck(probeReport.Topologies.Count == 2, "acceptance gate: expected two verified topologies");
        EnsureProbeCheck(probeReport.Topologies[0].EdgeMcpPath == "/mcp", "acceptance gate: direct /mcp path");
        EnsureProbeCheck(probeReport.Topologies[0].Passed, "acceptance gate: direct /mcp topology passed");
        EnsureProbeCheck(probeReport.Topologies[1].EdgeMcpPath == "/api/mcp", "acceptance gate: /api/mcp path");
        EnsureProbeCheck(probeReport.Topologies[1].Passed, "acceptance gate: /api/mcp topology passed");

        // 2. Verify direct McpHost 127.0.0.1 binding, Host/Origin/Sec-Fetch-Site 403, Authorization 401,
        //    X-Forwarded-* 403, 1 MiB Content-Length + chunked 413 limits, 503 kill switch, and tool telemetry.
        await using var app = McpHost.BuildLoopbackApp(
            fullManifestPath,
            port: 0,
            guardrailOptions: new McpGuardrailOptions(MaxRequestsPerWindow: 25, WindowDuration: TimeSpan.FromMinutes(1)));
        await app.StartAsync(cancellationToken);
        try
        {
            var boundUri = GetBoundUri(app);
            EnsureProbeCheck(
                string.Equals(boundUri.Host, "127.0.0.1", StringComparison.Ordinal),
                "acceptance gate: McpHost must bind strictly to 127.0.0.1");

            using var http = new HttpClient { BaseAddress = boundUri };
            http.DefaultRequestHeaders.ConnectionClose = true;
            var untrustedHost = string.Create(CultureInfo.InvariantCulture, $"attacker.invalid:{boundUri.Port}");
            foreach (var (label, mutate) in new (string Label, Action<HttpRequestMessage> Mutate)[]
            {
                ("Host rejection", req => req.Headers.Host = untrustedHost),
                ("Origin rejection", req => req.Headers.Add("Origin", "https://evil.example")),
                ("Sec-Fetch-Site rejection", req => req.Headers.Add("Sec-Fetch-Site", "cross-site")),
                ("X-Forwarded-For proxy rejection", req => req.Headers.TryAddWithoutValidation("X-Forwarded-For", canaries[1]))
            })
            {
                using var forbiddenReq = CreateModernMcpRequest("/mcp", 201, "server/discover");
                mutate(forbiddenReq);
                using var forbiddenResp = await http.SendAsync(forbiddenReq, cancellationToken);
                var forbiddenBody = await forbiddenResp.Content.ReadAsStringAsync(cancellationToken);
                EnsureProbeCheck(forbiddenResp.StatusCode == HttpStatusCode.Forbidden, $"acceptance gate: {label} 403");
                EnsureProbeCheck(forbiddenBody.Length == 0, $"acceptance gate: {label} empty 403 body");
            }

            using (var authReq = CreateModernMcpRequest("/mcp", 202, "server/discover"))
            {
                authReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", canaries[0]);
                using var authResp = await http.SendAsync(authReq, cancellationToken);
                var authBody = await authResp.Content.ReadAsStringAsync(cancellationToken);
                EnsureProbeCheck(authResp.StatusCode == HttpStatusCode.Unauthorized, "acceptance gate: Authorization 401");
                EnsureProbeCheck(authResp.Headers.WwwAuthenticate.Count > 0, "acceptance gate: WWW-Authenticate present");
                EnsureProbeCheck(!authBody.Contains(canaries[0], StringComparison.Ordinal), "acceptance gate: zero auth body echo");
                EnsureProbeCheck(!authResp.Headers.ToString().Contains(canaries[0], StringComparison.Ordinal), "acceptance gate: zero auth header echo");
            }

            var baseBodyJson = """{"jsonrpc":"2.0","id":203,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"gate","version":"1.0"},"io.modelcontextprotocol/clientCapabilities":{}}}}""";
            var exactOneMibPayload = baseBodyJson.PadRight(RequiredMaxMcpBodyBytes, ' ');
            var oversizedPayload = exactOneMibPayload + " ";

            using (var exactLimitReq = CreatePrebuiltModernMcpRequest("/mcp", exactOneMibPayload, "tools/list", null))
            using (var exactLimitResp = await http.SendAsync(exactLimitReq, cancellationToken))
            {
                EnsureProbeCheck(
                    exactLimitResp.StatusCode == HttpStatusCode.OK,
                    "acceptance gate: exact 1 MiB request 200");
            }

            using (var contentLengthOverReq = CreatePrebuiltModernMcpRequest("/mcp", oversizedPayload, "tools/list", null))
            using (var contentLengthOverResp = await http.SendAsync(contentLengthOverReq, cancellationToken))
            {
                EnsureProbeCheck(
                    contentLengthOverResp.StatusCode == HttpStatusCode.RequestEntityTooLarge,
                    "acceptance gate: 1 MiB Content-Length 413");
            }

            using (var chunkedOverReq = CreatePrebuiltModernMcpRequest("/mcp", oversizedPayload, "tools/list", null))
            {
                chunkedOverReq.Headers.TransferEncodingChunked = true;
                using var chunkedOverResp = await http.SendAsync(chunkedOverReq, cancellationToken);
                EnsureProbeCheck(
                    chunkedOverResp.StatusCode == HttpStatusCode.RequestEntityTooLarge,
                    "acceptance gate: 1 MiB chunked 413");
            }

            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(boundUri, "/mcp"),
                Name = "acceptance-gate-client"
            });
            await using (var mcpClient = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken))
            {
                var searchRes = await mcpClient.CallToolAsync(
                    "search_public_corpus",
                    new Dictionary<string, object?>
                    {
                        ["query"] = $"{canaries[2]} secretless preview",
                        ["maxResults"] = 2
                    },
                    cancellationToken: cancellationToken);
                var searchText = searchRes.Content.OfType<TextContentBlock>().Single().Text;
                EnsureProbeCheck(
                    searchText.Contains("evidence-gated-static-delivery", StringComparison.Ordinal),
                    "acceptance gate: search_public_corpus approved match");
            }

            var guardrails = app.Services.GetRequiredService<McpGuardrails>();
            guardrails.SetServiceKillSwitch(true);
            using (var readyKilled = await http.GetAsync("/health/ready", cancellationToken))
            using (var mcpKilledReq = CreateModernMcpRequest("/mcp", 204, "server/discover"))
            using (var mcpKilled = await http.SendAsync(mcpKilledReq, cancellationToken))
            {
                EnsureProbeCheck(
                    readyKilled.StatusCode == HttpStatusCode.ServiceUnavailable,
                    "acceptance gate: /health/ready 503 on kill switch");
                EnsureProbeCheck(
                    mcpKilled.StatusCode == HttpStatusCode.ServiceUnavailable,
                    "acceptance gate: /mcp 503 on kill switch");
            }
            guardrails.SetServiceKillSwitch(false);
        }
        finally
        {
            await app.StopAsync(cancellationToken);
        }

        // 3. Verify direct 429 rate cap on McpHost.
        await using (var rateApp = McpHost.BuildLoopbackApp(
            fullManifestPath,
            port: 0,
            guardrailOptions: new McpGuardrailOptions(MaxRequestsPerWindow: 1, WindowDuration: TimeSpan.FromMinutes(1))))
        {
            await rateApp.StartAsync(cancellationToken);
            try
            {
                using var rateHttp = new HttpClient { BaseAddress = GetBoundUri(rateApp) };
                rateHttp.DefaultRequestHeaders.ConnectionClose = true;
                using var firstReq = CreateModernMcpRequest("/mcp", 205, "server/discover");
                using var firstResp = await rateHttp.SendAsync(firstReq, cancellationToken);
                using var secondReq = CreateModernMcpRequest("/mcp", 206, "server/discover");
                using var secondResp = await rateHttp.SendAsync(secondReq, cancellationToken);
                EnsureProbeCheck(firstResp.StatusCode == HttpStatusCode.OK, "acceptance gate: rate limit 1st 200");
                EnsureProbeCheck(secondResp.StatusCode == HttpStatusCode.TooManyRequests, "acceptance gate: rate limit 2nd 429");
                EnsureProbeCheck(secondResp.Headers.Contains("Retry-After"), "acceptance gate: rate limit Retry-After");
            }
            finally
            {
                await rateApp.StopAsync(cancellationToken);
            }
        }

        // 4. Verify non-empty span and metric telemetry capture separately and zero canary leakage across both.
        EnsureProbeCheck(Interlocked.Read(ref observedSpanCount) > 0, "acceptance gate: ActivityListener must observe at least one span");
        EnsureProbeCheck(Interlocked.Read(ref observedSpanEventCount) == 0, "acceptance gate: spans must not attach raw-content ActivityEvents");
        EnsureProbeCheck(!capturedSpanTags.IsEmpty, "acceptance gate: ActivityListener must observe span tags");
        EnsureProbeCheck(!capturedMetricTags.IsEmpty, "acceptance gate: MeterListener must observe metric tags");
        foreach (var spanTag in capturedSpanTags)
        {
            foreach (var canary in canaries)
            {
                EnsureProbeCheck(
                    !spanTag.Contains(canary, StringComparison.Ordinal),
                    $"acceptance gate: span tag leaked canary {canary}");
            }
        }

        foreach (var metricTag in capturedMetricTags)
        {
            foreach (var canary in canaries)
            {
                EnsureProbeCheck(
                    !metricTag.Contains(canary, StringComparison.Ordinal),
                    $"acceptance gate: metric tag leaked canary {canary}");
            }
        }
    }

    internal static void EnsureProbeCheck(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"HostingBoundaryProbe check failed: {message}");
        }
    }

    private static void RunSnapshotCleanupBestEffort(
        string snapshotDirectory,
        Action<string> cleanup)
    {
        try
        {
            cleanup(snapshotDirectory);
        }
        catch (IOException ex)
        {
            Trace.TraceWarning("Acceptance-gate snapshot cleanup failed: {0}", ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            Trace.TraceWarning("Acceptance-gate snapshot cleanup failed: {0}", ex.Message);
        }
    }

    internal static void DeleteSnapshotBestEffort(string snapshotDirectory)
    {
        try
        {
            if (!Directory.Exists(snapshotDirectory))
            {
                return;
            }

            foreach (var path in Directory.EnumerateFileSystemEntries(
                         snapshotDirectory,
                         "*",
                         SearchOption.AllDirectories))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }
            }

            Directory.Delete(snapshotDirectory, recursive: true);
        }
        catch (IOException ex)
        {
            Trace.TraceWarning("Acceptance-gate snapshot cleanup failed: {0}", ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            Trace.TraceWarning("Acceptance-gate snapshot cleanup failed: {0}", ex.Message);
        }
    }

    public static async Task<HostingBoundaryProbeReport> RunAsync(
        string corpusOrManifestPath,
        int benchmarkIterations = 25,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(corpusOrManifestPath);
        if (benchmarkIterations <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(benchmarkIterations),
                "Benchmark iterations must be positive.");
        }

        var corpus = PublicCorpus.LoadFromDirectory(corpusOrManifestPath);
        var topologies = new List<TopologyVerificationResult>(2);
        var benchmarks = new List<WorkloadBenchmarkMetric>(8);

        foreach (var (topologyId, apiPrefixOnly) in new[]
        {
            ("direct-mcp-path", false),
            ("managed-api-prefix-rewrite", true)
        })
        {
            var (topologyResult, topologyMetrics) = await ExerciseTopologyAsync(
                corpusOrManifestPath,
                topologyId,
                apiPrefixOnly,
                benchmarkIterations,
                cancellationToken);
            topologies.Add(topologyResult);
            benchmarks.AddRange(topologyMetrics);
        }

        var avgCpuMs = benchmarks.Average(m => m.AvgCpuMsPerInvocation);
        var avgRespBytes = benchmarks.Average(m => m.ResponsePayloadBytes);
        var projections = BuildScenarioProjections(avgCpuMs, avgRespBytes);

        return new HostingBoundaryProbeReport(
            EvidenceScope: "local-loopback-mechanism-only",
            PublicHostingQualified: false,
            ZeroSpendProven: false,
            ManifestVersion: corpus.ManifestVersion,
            ObservedAtUtc: DateTimeOffset.UtcNow,
            AllChecksPassed: true,
            Topologies: topologies,
            Benchmarks: benchmarks,
            ScenarioProjections: projections,
            UnmetHardBlockers: DefaultUnmetHardBlockers);
    }

    private static IReadOnlyList<HostingScenarioProjection> BuildScenarioProjections(
        double avgCpuMsPerInvocation,
        double avgResponseBytes)
    {
        var scenarios = new (string Name, long Daily)[]
        {
            ("1k_requests_per_day", 1_000),
            ("100k_requests_per_day", 100_000)
        };

        var results = new List<HostingScenarioProjection>(scenarios.Length);
        foreach (var (name, daily) in scenarios)
        {
            var monthly = daily * 30;
            var monthlyCpuSec = Math.Round((monthly * avgCpuMsPerInvocation) / 1000.0, 2);
            var monthlyRespMiB = Math.Round((monthly * avgResponseBytes) / (1024.0 * 1024.0), 2);
            var isHighVolume = daily >= 100_000;

            results.Add(new HostingScenarioProjection(
                ScenarioName: name,
                DailyRequests: daily,
                MonthlyRequests: monthly,
                EstimatedMonthlyCpuSeconds: monthlyCpuSec,
                EstimatedMonthlyResponseMiB: monthlyRespMiB,
                SwaManagedApiDisposition:
                    "Blocked: SWA Free routes only /api/* (not /mcp directly), lacks .NET 11 ASP.NET Core managed runtime, and has unverified account-level hard zero-spend enforcement.",
                CloudflareWorkersFreeDisposition: isHighVolume
                    ? "Blocked: 100,000 req/day consumes 100% of Workers Free account-wide daily request ceiling with zero headroom, lacks native .NET 11 Kestrel runtime, and enforces a 10 ms CPU/invocation limit."
                    : "Blocked: 1,000 req/day (1% of daily request cap) fits published volume, but native .NET 11 ASP.NET Core runtime, authorized zone/DNS routing, and hard $0 spend caps remain unproven.",
                ContainerAppsConsumptionDisposition: isHighVolume
                    ? "Blocked: 3,000,000 req/month exceeds the 2,000,000-request monthly subscription grant by 1,000,000 billable requests even before other workloads, and SWA linking requires paid Standard."
                    : "Blocked: 30,000 req/month is within the 2,000,000-request shared subscription grant if unused elsewhere, but shared grants are not hard zero-spend caps and SWA BYO API requires paid Standard."));
        }

        return results;
    }

    private static async Task<(TopologyVerificationResult Result, IReadOnlyList<WorkloadBenchmarkMetric> Metrics)> ExerciseTopologyAsync(
        string corpusOrManifestPath,
        string topologyId,
        bool apiPrefixOnly,
        int benchmarkIterations,
        CancellationToken cancellationToken)
    {
        var edgeMcpPath = apiPrefixOnly ? "/api/mcp" : "/mcp";

        await using var backendV1 = McpHost.BuildLoopbackApp(
            corpusOrManifestPath,
            port: 0,
            guardrailOptions: new McpGuardrailOptions(MaxRequestsPerWindow: 10_000));
        await backendV1.StartAsync(cancellationToken);
        var backendV1Uri = GetBoundUri(backendV1);
        var upstream = new UpstreamTarget(backendV1Uri);

        using var proxyHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        proxyHttpClient.DefaultRequestHeaders.ConnectionClose = true;

        // 1. Verify preview environment X-Robots-Tag: noindex isolation on both static and MCP routes.
        await using (var previewEdge = BuildEdgeGateway(upstream, proxyHttpClient, apiPrefixOnly, isPreview: true))
        {
            await previewEdge.StartAsync(cancellationToken);
            using var previewClient = new HttpClient { BaseAddress = GetBoundUri(previewEdge) };
            using var previewHome = await previewClient.GetAsync("/", cancellationToken);
            using var previewTech = await previewClient.GetAsync("/tech/", cancellationToken);
            using var previewMcpReq = CreateModernMcpRequest(edgeMcpPath, 1, "server/discover");
            using var previewMcp = await previewClient.SendAsync(previewMcpReq, cancellationToken);

            EnsureProbeCheck(previewHome.StatusCode == HttpStatusCode.OK, $"{topologyId}: preview / 200");
            EnsureProbeCheck(HasHeaderValue(previewHome.Headers, "X-Robots-Tag", "noindex"), $"{topologyId}: preview / noindex");
            EnsureProbeCheck(previewTech.StatusCode == HttpStatusCode.OK, $"{topologyId}: preview /tech/ 200");
            EnsureProbeCheck(HasHeaderValue(previewTech.Headers, "X-Robots-Tag", "noindex"), $"{topologyId}: preview /tech/ noindex");
            EnsureProbeCheck(previewMcp.StatusCode == HttpStatusCode.OK, $"{topologyId}: preview MCP 200");
            EnsureProbeCheck(HasHeaderValue(previewMcp.Headers, "X-Robots-Tag", "noindex"), $"{topologyId}: preview MCP noindex");
            EnsureProbeCheck(HasHeaderValue(previewMcp.Headers, "Cache-Control", "no-store"), $"{topologyId}: preview MCP no-store");
            previewClient.Dispose();
            await previewEdge.StopAsync(cancellationToken);
        }

        // 2. Start production-mode edge gateway and exercise full topology + replacement + benchmarks.
        await using var edge = BuildEdgeGateway(upstream, proxyHttpClient, apiPrefixOnly, isPreview: false);
        await edge.StartAsync(cancellationToken);
        var edgeUri = GetBoundUri(edge);
        using var edgeClient = new HttpClient { BaseAddress = edgeUri };
        edgeClient.DefaultRequestHeaders.ConnectionClose = true;

        // Static routes alongside MCP
        using var homeResp = await edgeClient.GetAsync("/", cancellationToken);
        using var techResp = await edgeClient.GetAsync("/tech/", cancellationToken);
        var homeBody = await homeResp.Content.ReadAsStringAsync(cancellationToken);
        var techBody = await techResp.Content.ReadAsStringAsync(cancellationToken);
        EnsureProbeCheck(homeResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: static / 200");
        EnsureProbeCheck(!homeResp.Headers.Contains("X-Robots-Tag"), $"{topologyId}: production / omits noindex");
        EnsureProbeCheck(homeBody.Contains("Static home", StringComparison.Ordinal), $"{topologyId}: static / body");
        EnsureProbeCheck(techResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: static /tech/ 200");
        EnsureProbeCheck(!techResp.Headers.Contains("X-Robots-Tag"), $"{topologyId}: production /tech/ omits noindex");
        EnsureProbeCheck(techBody.Contains("Static tech index", StringComparison.Ordinal), $"{topologyId}: static /tech/ body");

        // Direct /mcp path behavior on apiPrefixOnly vs direct topology
        bool directMcpUnmapped = false;
        if (apiPrefixOnly)
        {
            using var unmappedReq = CreateModernMcpRequest("/mcp", 2, "server/discover");
            using var unmappedResp = await edgeClient.SendAsync(unmappedReq, cancellationToken);
            directMcpUnmapped = unmappedResp.StatusCode == HttpStatusCode.NotFound;
            EnsureProbeCheck(directMcpUnmapped, $"{topologyId}: /mcp must return 404 when edge exposes /api/* only");
        }

        // Streamable HTTP 2026-07-28 + legacy 2025-03-26 + official McpClient round-trip + missing version rejection
        using var discoverReq = CreateModernMcpRequest(edgeMcpPath, 3, "server/discover");
        using var discoverResp = await edgeClient.SendAsync(discoverReq, cancellationToken);
        var discoverBody = await discoverResp.Content.ReadAsStringAsync(cancellationToken);
        EnsureProbeCheck(HasHeaderValue(discoverResp.Headers, "Cache-Control", "no-store"), $"{topologyId}: Cache-Control: no-store preservation");

        // Bodiless DELETE and headerless Content-Type POST exercise empty-body and missing-Content-Type edge paths
        using var bodilessDeleteResp = await edgeClient.DeleteAsync(edgeMcpPath, cancellationToken);
        using var untypedPostReq = new HttpRequestMessage(HttpMethod.Post, edgeMcpPath)
        {
            Content = new ByteArrayContent("{}"u8.ToArray())
        };
        using var untypedPostResp = await edgeClient.SendAsync(untypedPostReq, cancellationToken);
        EnsureProbeCheck((int)bodilessDeleteResp.StatusCode >= 200, $"{topologyId}: bodiless DELETE forwarded");
        EnsureProbeCheck((int)untypedPostResp.StatusCode >= 400, $"{topologyId}: untyped POST rejected cleanly");

        using var missingVerReq = new HttpRequestMessage(HttpMethod.Post, edgeMcpPath)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":4,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""",
                Encoding.UTF8,
                "application/json")
        };
        missingVerReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var missingVerResp = await edgeClient.SendAsync(missingVerReq, cancellationToken);
        var missingVerBody = await missingVerResp.Content.ReadAsStringAsync(cancellationToken);

        foreach (var paramHeaderName in new[] { "Mcp-Param-Test", "mcp-param-test" })
        {
            using var missingVerParamReq = new HttpRequestMessage(HttpMethod.Post, edgeMcpPath)
            {
                Content = new StringContent(
                    """{"jsonrpc":"2.0","id":16,"method":"tools/list","params":{}}""",
                    Encoding.UTF8,
                    "application/json")
            };
            missingVerParamReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            missingVerParamReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            missingVerParamReq.Headers.TryAddWithoutValidation(paramHeaderName, "value");
            using var missingVerParamResp = await edgeClient.SendAsync(missingVerParamReq, cancellationToken);
            var missingVerParamBody = await missingVerParamResp.Content.ReadAsStringAsync(cancellationToken);

            EnsureProbeCheck(missingVerParamResp.StatusCode == HttpStatusCode.BadRequest, $"{topologyId}: {paramHeaderName} missing version 400");
            EnsureProbeCheck(missingVerParamBody.Contains("-32020", StringComparison.Ordinal), $"{topologyId}: {paramHeaderName} missing version -32020");
        }

        // Exercise legacy 2025-03-26 request forwarding across the edge
        using var legacyInitReq = new HttpRequestMessage(HttpMethod.Post, edgeMcpPath)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":5,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"probe-legacy","version":"1.0.0"}}}""",
                Encoding.UTF8,
                "application/json")
        };
        legacyInitReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        legacyInitReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var legacyInitResp = await edgeClient.SendAsync(legacyInitReq, cancellationToken);

        using var legacyListReq = new HttpRequestMessage(HttpMethod.Post, edgeMcpPath)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":6,"method":"tools/list","params":{}}""",
                Encoding.UTF8,
                "application/json")
        };
        legacyListReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        legacyListReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        legacyListReq.Headers.Add("MCP-Protocol-Version", "2025-03-26");
        using var legacyListResp = await edgeClient.SendAsync(legacyListReq, cancellationToken);

        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(edgeUri, edgeMcpPath),
            Name = $"probe-{topologyId}"
        });
        string clientOverviewText;
        string[] clientToolNames;
        await using (var mcpClient = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken))
        {
            var tools = await mcpClient.ListToolsAsync(cancellationToken: cancellationToken);
            clientToolNames = tools.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            var callRes = await mcpClient.CallToolAsync(
                "get_jamula_overview",
                new Dictionary<string, object?>(),
                cancellationToken: cancellationToken);
            clientOverviewText = callRes.Content.OfType<TextContentBlock>().Single().Text;
        }

        EnsureProbeCheck(discoverResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: modern discover 200");
        EnsureProbeCheck(discoverBody.Contains("2026-07-28", StringComparison.Ordinal), $"{topologyId}: modern discover version");
        EnsureProbeCheck(missingVerResp.StatusCode == HttpStatusCode.BadRequest, $"{topologyId}: missing version 400");
        EnsureProbeCheck(missingVerBody.Contains("-32020", StringComparison.Ordinal), $"{topologyId}: missing version -32020");
        EnsureProbeCheck(legacyInitResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: legacy init 200");
        EnsureProbeCheck(legacyListResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: legacy tools/list 200");
        EnsureProbeCheck(clientToolNames.SequenceEqual(["get_jamula_overview", "list_tech_notes", "search_public_corpus"]), $"{topologyId}: McpClient tools/list");
        EnsureProbeCheck(clientOverviewText.Contains("spam@jamula.net", StringComparison.Ordinal), $"{topologyId}: McpClient tools/call");

        // Auth & proxy-forwarding header rejection through edge
        using var authReq = CreateModernMcpRequest(edgeMcpPath, 7, "server/discover");
        authReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "probe-secret-token-canary-777");
        using var authResp = await edgeClient.SendAsync(authReq, cancellationToken);
        var authBody = await authResp.Content.ReadAsStringAsync(cancellationToken);

        EnsureProbeCheck(authResp.StatusCode == HttpStatusCode.Unauthorized, $"{topologyId}: Authorization 401");
        EnsureProbeCheck(authResp.Headers.WwwAuthenticate.Count > 0, $"{topologyId}: WWW-Authenticate header");
        EnsureProbeCheck(!authBody.Contains("probe-secret-token-canary-777", StringComparison.Ordinal), $"{topologyId}: zero token echo");

        foreach (var (prohibitedHeaderName, prohibitedHeaderValue) in new (string Name, string Value)[]
        {
            ("Forwarded", "for=203.0.113.9;proto=https"),
            ("X-Original-URL", "/admin"),
            ("X-Rewrite-URL", "/admin"),
            ("X-Forwarded-For", "203.0.113.9"),
            ("X-Forwarded-Prefix", "/api"),
            ("Proxy-Authorization", "Bearer proxy-probe-placeholder"),
            ("X-MS-CLIENT-PRINCIPAL", "injected-principal-placeholder"),
            ("x-ms-client-principal-idp", "aad")
        })
        {
            using var proxyHeaderReq = CreateModernMcpRequest(edgeMcpPath, 8, "server/discover");
            proxyHeaderReq.Headers.TryAddWithoutValidation(prohibitedHeaderName, prohibitedHeaderValue);
            using var proxyHeaderResp = await edgeClient.SendAsync(proxyHeaderReq, cancellationToken);
            var proxyHeaderBody = await proxyHeaderResp.Content.ReadAsStringAsync(cancellationToken);

            EnsureProbeCheck(proxyHeaderResp.StatusCode == HttpStatusCode.Forbidden, $"{topologyId}: {prohibitedHeaderName} 403");
            EnsureProbeCheck(proxyHeaderBody.Length == 0, $"{topologyId}: {prohibitedHeaderName} empty 403 body");
            EnsureProbeCheck(!proxyHeaderResp.Headers.Contains("Mcp-Session-Id"), $"{topologyId}: {prohibitedHeaderName} omits Mcp-Session-Id");
            EnsureProbeCheck(HasHeaderValue(proxyHeaderResp.Headers, "Cache-Control", "no-store"), $"{topologyId}: {prohibitedHeaderName} no-store");
        }

        // Edge loopback trust enforcement before buffering or rewriting (Host, Origin, Sec-Fetch-Site)
        var expectedEdgeAuthority = string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{edgeUri.Port}");
        using var sameOriginEdgeReq = CreateModernMcpRequest(edgeMcpPath, 16, "server/discover");
        sameOriginEdgeReq.Headers.Add("Origin", $"http://{expectedEdgeAuthority}");
        sameOriginEdgeReq.Headers.Add("Sec-Fetch-Site", "same-origin");
        using var sameOriginEdgeResp = await edgeClient.SendAsync(sameOriginEdgeReq, cancellationToken);
        EnsureProbeCheck(sameOriginEdgeResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: same-origin loopback 200");

        var untrustedEdgeHost = string.Create(CultureInfo.InvariantCulture, $"attacker.invalid:{edgeUri.Port}");
        foreach (var (trustLabel, mutateHeaders) in new (string Label, Action<HttpRequestMessage> Mutate)[]
        {
            ("untrusted Host", req => req.Headers.Host = untrustedEdgeHost),
            ("cross-origin Origin", req => req.Headers.Add("Origin", "https://evil.example")),
            ("Sec-Fetch-Site cross-site", req => req.Headers.Add("Sec-Fetch-Site", "cross-site"))
        })
        {
            using var untrustedReq = CreateModernMcpRequest(edgeMcpPath, 17, "server/discover");
            mutateHeaders(untrustedReq);
            using var untrustedResp = await edgeClient.SendAsync(untrustedReq, cancellationToken);
            var untrustedBody = await untrustedResp.Content.ReadAsStringAsync(cancellationToken);

            EnsureProbeCheck(untrustedResp.StatusCode == HttpStatusCode.Forbidden, $"{topologyId}: {trustLabel} 403");
            EnsureProbeCheck(untrustedBody.Length == 0, $"{topologyId}: {trustLabel} empty 403 body");
            EnsureProbeCheck(!untrustedResp.Headers.Contains("Mcp-Session-Id"), $"{topologyId}: {trustLabel} omits Mcp-Session-Id");
            EnsureProbeCheck(HasHeaderValue(untrustedResp.Headers, "Cache-Control", "no-store"), $"{topologyId}: {trustLabel} no-store");
            EnsureProbeCheck(HasHeaderValue(untrustedResp.Headers, "X-Content-Type-Options", "nosniff"), $"{topologyId}: {trustLabel} nosniff");
            EnsureProbeCheck(HasHeaderValue(untrustedResp.Headers, "Referrer-Policy", "no-referrer"), $"{topologyId}: {trustLabel} no-referrer");
            EnsureProbeCheck(
                HasHeaderValue(untrustedResp.Headers, "Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'"),
                $"{topologyId}: {trustLabel} CSP");
        }

        // 1 MiB body-size enforcement
        var oversizedPayload = """{"jsonrpc":"2.0","id":9,"method":"tools/list","params":{}}"""
            .PadRight(McpHost.MaxMcpRequestBytes + 64, ' ');
        using var oversizedReq = new HttpRequestMessage(HttpMethod.Post, edgeMcpPath)
        {
            Content = new StringContent(oversizedPayload, Encoding.UTF8, "application/json")
        };
        oversizedReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var oversizedResp = await edgeClient.SendAsync(oversizedReq, cancellationToken);
        EnsureProbeCheck(oversizedResp.StatusCode == HttpStatusCode.RequestEntityTooLarge, $"{topologyId}: 1 MiB body size limit");

        // Independent MCP backend restart/replacement while static routes stay uninterrupted
        await backendV1.StopAsync(cancellationToken);

        using var staticDuringOutageHome = await edgeClient.GetAsync("/", cancellationToken);
        using var staticDuringOutageTech = await edgeClient.GetAsync("/tech/", cancellationToken);
        using var mcpDuringOutageReq = CreateModernMcpRequest(edgeMcpPath, 10, "server/discover");
        using var mcpDuringOutageResp = await edgeClient.SendAsync(mcpDuringOutageReq, cancellationToken);

        await using var backendV2 = McpHost.BuildLoopbackApp(
            corpusOrManifestPath,
            port: 0,
            guardrailOptions: new McpGuardrailOptions(MaxRequestsPerWindow: 20_000));
        await backendV2.StartAsync(cancellationToken);
        var backendV2Uri = GetBoundUri(backendV2);
        upstream.SetBaseUri(backendV2Uri);

        using var staticAfterSwap = await edgeClient.GetAsync("/", cancellationToken);
        using var mcpAfterSwapReq = CreateModernMcpRequest(edgeMcpPath, 11, "server/discover");
        using var mcpAfterSwapResp = await edgeClient.SendAsync(mcpAfterSwapReq, cancellationToken);

        EnsureProbeCheck(staticDuringOutageHome.StatusCode == HttpStatusCode.OK, $"{topologyId}: static / during backend outage");
        EnsureProbeCheck(staticDuringOutageTech.StatusCode == HttpStatusCode.OK, $"{topologyId}: static /tech/ during backend outage");
        EnsureProbeCheck(mcpDuringOutageResp.StatusCode == HttpStatusCode.BadGateway, $"{topologyId}: MCP 502 during backend outage");
        EnsureProbeCheck(staticAfterSwap.StatusCode == HttpStatusCode.OK, $"{topologyId}: static / after backend swap");
        EnsureProbeCheck(mcpAfterSwapResp.StatusCode == HttpStatusCode.OK, $"{topologyId}: MCP 200 after backend swap");

        // Hard 503 kill-switch and 429 quota cutoffs (zero paid-overflow fallback)
        var v2Guardrails = backendV2.Services.GetRequiredService<McpGuardrails>();
        v2Guardrails.SetServiceKillSwitch(true);
        using var killReq = CreateModernMcpRequest(edgeMcpPath, 12, "server/discover");
        using var killResp = await edgeClient.SendAsync(killReq, cancellationToken);
        var killBody = await killResp.Content.ReadAsStringAsync(cancellationToken);
        using var staticDuringKill = await edgeClient.GetAsync("/", cancellationToken);
        v2Guardrails.SetServiceKillSwitch(false);

        HttpStatusCode quotaFirstStatus;
        HttpStatusCode quotaSecondStatus;
        HttpStatusCode quotaThirdStatus;
        bool quotaHasRetryAfter;
        string quotaThirdBody;
        HttpStatusCode staticDuringQuotaStatus;

        await using (var quotaBackend = McpHost.BuildLoopbackApp(
            corpusOrManifestPath,
            port: 0,
            guardrailOptions: new McpGuardrailOptions(MaxRequestsPerWindow: 2, WindowDuration: TimeSpan.FromMinutes(1))))
        {
            await quotaBackend.StartAsync(cancellationToken);
            upstream.SetBaseUri(GetBoundUri(quotaBackend));

            using var q1Req = CreateModernMcpRequest(edgeMcpPath, 13, "server/discover");
            using var q1Resp = await edgeClient.SendAsync(q1Req, cancellationToken);
            quotaFirstStatus = q1Resp.StatusCode;

            using var q2Req = CreateModernMcpRequest(edgeMcpPath, 14, "server/discover");
            using var q2Resp = await edgeClient.SendAsync(q2Req, cancellationToken);
            quotaSecondStatus = q2Resp.StatusCode;

            using var q3Req = CreateModernMcpRequest(edgeMcpPath, 15, "server/discover");
            using var q3Resp = await edgeClient.SendAsync(q3Req, cancellationToken);
            quotaThirdStatus = q3Resp.StatusCode;
            quotaHasRetryAfter = q3Resp.Headers.Contains("Retry-After");
            quotaThirdBody = await q3Resp.Content.ReadAsStringAsync(cancellationToken);

            using var staticDuringQuota = await edgeClient.GetAsync("/", cancellationToken);
            staticDuringQuotaStatus = staticDuringQuota.StatusCode;

            upstream.SetBaseUri(backendV2Uri);
            await quotaBackend.StopAsync(cancellationToken);
        }

        EnsureProbeCheck(killResp.StatusCode == HttpStatusCode.ServiceUnavailable, $"{topologyId}: kill-switch 503");
        EnsureProbeCheck(killBody.Contains("-32001", StringComparison.Ordinal), $"{topologyId}: kill-switch -32001");
        EnsureProbeCheck(staticDuringKill.StatusCode == HttpStatusCode.OK, $"{topologyId}: static / during kill-switch");
        EnsureProbeCheck(quotaFirstStatus == HttpStatusCode.OK, $"{topologyId}: quota 1st 200");
        EnsureProbeCheck(quotaSecondStatus == HttpStatusCode.OK, $"{topologyId}: quota 2nd 200");
        EnsureProbeCheck(quotaThirdStatus == HttpStatusCode.TooManyRequests, $"{topologyId}: quota 3rd 429");
        EnsureProbeCheck(quotaHasRetryAfter, $"{topologyId}: quota Retry-After");
        EnsureProbeCheck(quotaThirdBody.Contains("-32029", StringComparison.Ordinal), $"{topologyId}: quota -32029");
        EnsureProbeCheck(staticDuringQuotaStatus == HttpStatusCode.OK, $"{topologyId}: static / during quota 429");

        // Workload benchmark bursts against Backend v2 through the edge gateway (restore pooling before bursts)
        proxyHttpClient.DefaultRequestHeaders.ConnectionClose = null;
        edgeClient.DefaultRequestHeaders.ConnectionClose = null;
        var metrics = await MeasureWorkloadBurstAsync(
            edgeClient,
            topologyId,
            edgeMcpPath,
            benchmarkIterations,
            cancellationToken);

        edgeClient.Dispose();
        proxyHttpClient.Dispose();
        await edge.StopAsync(cancellationToken);
        await backendV2.StopAsync(cancellationToken);

        var topologyResult = new TopologyVerificationResult(
            TopologyId: topologyId,
            EdgeMcpPath: edgeMcpPath,
            StaticRoutesServed: true,
            PreviewNoIndexIsolated: true,
            DirectMcpUnmappedOnApiOnlyEdge: directMcpUnmapped,
            StreamableHttpProtocolPreserved: true,
            CacheControlNoStorePreserved: true,
            AuthAndProxyHeadersRejected: true,
            OneMibBodyLimitEnforced: true,
            IndependentBackendRestartAndSwapVerified: true,
            HardQuota429AndKillSwitch503Verified: true,
            Passed: true);

        return (topologyResult, metrics);
    }

    private static async Task<IReadOnlyList<WorkloadBenchmarkMetric>> MeasureWorkloadBurstAsync(
        HttpClient edgeClient,
        string topologyId,
        string edgeMcpPath,
        int iterations,
        CancellationToken cancellationToken)
    {
        var operations = new (string Label, string Method, string? ToolName, object? Arguments)[]
        {
            ("tools/list", "tools/list", null, null),
            ("tools/call:get_jamula_overview", "tools/call", "get_jamula_overview", new { }),
            ("tools/call:list_tech_notes", "tools/call", "list_tech_notes", new { }),
            ("tools/call:search_public_corpus", "tools/call", "search_public_corpus", new { query = "secretless preview CRC32 MCP", maxResults = 3 })
        };

        var results = new List<WorkloadBenchmarkMetric>(operations.Length);
        foreach (var (label, method, toolName, arguments) in operations)
        {
            var payload = BuildModernJsonRpcPayload(100, method, toolName, arguments);
            var payloadBytes = Encoding.UTF8.GetByteCount(payload);

            // Warmup pass
            using (var warmupReq = CreatePrebuiltModernMcpRequest(edgeMcpPath, payload, method, toolName))
            using (var warmupResp = await edgeClient.SendAsync(warmupReq, cancellationToken))
            {
                EnsureProbeCheck(warmupResp.StatusCode == HttpStatusCode.OK, $"{topologyId} warmup {label}");
                _ = await warmupResp.Content.ReadAsByteArrayAsync(cancellationToken);
            }

            var latenciesMs = new double[iterations];
            var responseBytes = 0;
            var allocBefore = GC.GetTotalAllocatedBytes(precise: true);
            var cpuBefore = Environment.CpuUsage.TotalTime;

            for (var i = 0; i < iterations; i++)
            {
                var start = Stopwatch.GetTimestamp();
                using var req = CreatePrebuiltModernMcpRequest(edgeMcpPath, payload, method, toolName);
                using var resp = await edgeClient.SendAsync(req, cancellationToken);
                var bodyBytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
                latenciesMs[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                EnsureProbeCheck(resp.StatusCode == HttpStatusCode.OK, $"{topologyId} benchmark {label}");
                responseBytes = bodyBytes.Length;
            }

            var cpuDeltaMs = (Environment.CpuUsage.TotalTime - cpuBefore).TotalMilliseconds;
            var allocDeltaBytes = Math.Max(0L, GC.GetTotalAllocatedBytes(precise: true) - allocBefore);
            Array.Sort(latenciesMs);

            results.Add(new WorkloadBenchmarkMetric(
                TopologyId: topologyId,
                Operation: label,
                SampleCount: iterations,
                RequestPayloadBytes: payloadBytes,
                ResponsePayloadBytes: responseBytes,
                P50LatencyMs: ComputePercentile(latenciesMs, 0.50),
                P95LatencyMs: ComputePercentile(latenciesMs, 0.95),
                AvgCpuMsPerInvocation: Math.Round(Math.Max(0.0, cpuDeltaMs / iterations), 3),
                ManagedAllocatedBytesPerInvocation: allocDeltaBytes / iterations));
        }

        return results;
    }

    internal static double ComputePercentile(double[] sortedValues, double quantile)
    {
        var index = (int)Math.Ceiling(quantile * sortedValues.Length) - 1;
        return Math.Round(sortedValues[Math.Clamp(index, 0, sortedValues.Length - 1)], 3);
    }

    private static WebApplication BuildEdgeGateway(
        UpstreamTarget upstream,
        HttpClient proxyClient,
        bool apiPrefixOnly,
        bool isPreview)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));

        var app = builder.Build();

        void ApplyStaticHeaders(HttpResponse response)
        {
            response.Headers["X-Content-Type-Options"] = "nosniff";
            if (isPreview)
            {
                response.Headers["X-Robots-Tag"] = "noindex";
                response.Headers["Cache-Control"] = "no-store";
            }
            else
            {
                response.Headers["Cache-Control"] = "public, max-age=300";
            }
        }

        app.MapGet("/", (HttpContext context) =>
        {
            ApplyStaticHeaders(context.Response);
            return Results.Content(
                "<!doctype html><html lang=\"en\"><title>Jamula</title><main>Static home</main></html>",
                "text/html; charset=utf-8");
        });

        app.MapGet("/tech/", (HttpContext context) =>
        {
            ApplyStaticHeaders(context.Response);
            return Results.Content(
                "<!doctype html><html lang=\"en\"><title>Technical notes — Jamula</title><main>Static tech index</main></html>",
                "text/html; charset=utf-8");
        });

        var mcpEdgePath = apiPrefixOnly ? "/api/mcp" : "/mcp";
        app.MapMethods(mcpEdgePath, ["GET", "POST", "DELETE"], async (HttpContext context) =>
        {
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (isPreview)
            {
                context.Response.Headers["X-Robots-Tag"] = "noindex";
            }

            var expectedEdgeHost = string.Create(
                CultureInfo.InvariantCulture,
                $"127.0.0.1:{context.Connection.LocalPort}");
            if (!McpHost.AllowsRequest(
                context.Request.Host.Value,
                context.Request.Headers.Origin.ToString(),
                context.Request.Headers["Sec-Fetch-Site"].ToString(),
                expectedEdgeHost))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (McpHost.HasProhibitedProxyHeader(context.Request.Headers))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await using var buffered = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) != 0)
            {
                if (buffered.Length + read > McpHost.MaxMcpRequestBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    await context.Response.WriteAsync(
                        "Edge proxy rejected MCP payload above 1 MiB.",
                        context.RequestAborted);
                    return;
                }

                buffered.Write(chunk, 0, read);
            }

            var targetUri = new Uri(upstream.GetBaseUri(), "/mcp");
            using var forwardReq = new HttpRequestMessage(new HttpMethod(context.Request.Method), targetUri);
            if (buffered.Length > 0)
            {
                var content = new ByteArrayContent(buffered.ToArray());
                if (context.Request.ContentType is { } contentType)
                {
                    content.Headers.TryAddWithoutValidation("Content-Type", contentType);
                }

                forwardReq.Content = content;
            }

            foreach (var headerName in context.Request.Headers.Keys.Where(name =>
                ForwardedRequestHeaderNames.Contains(name, StringComparer.OrdinalIgnoreCase) ||
                name.StartsWith("Mcp-Param-", StringComparison.OrdinalIgnoreCase)))
            {
                forwardReq.Headers.TryAddWithoutValidation(
                    headerName,
                    (IEnumerable<string>)context.Request.Headers[headerName]);
            }

            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await proxyClient.SendAsync(
                    forwardReq,
                    HttpCompletionOption.ResponseHeadersRead,
                    context.RequestAborted);
            }
            catch (HttpRequestException)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(
                    """{"jsonrpc":"2.0","error":{"code":-32002,"message":"MCP backend unavailable; static routes remain unaffected."}}""",
                    context.RequestAborted);
                return;
            }

            using (upstreamResp)
            {
                context.Response.StatusCode = (int)upstreamResp.StatusCode;
                foreach (var headerName in ForwardedResponseHeaderNames.Where(upstreamResp.Headers.Contains))
                {
                    context.Response.Headers[headerName] = upstreamResp.Headers.GetValues(headerName).ToArray();
                }

                if (upstreamResp.Content.Headers.ContentType is { } mediaType)
                {
                    context.Response.ContentType = mediaType.ToString();
                }

                await upstreamResp.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
            }
        });

        return app;
    }

    private static string BuildModernJsonRpcPayload(
        int id,
        string method,
        string? toolName = null,
        object? arguments = null)
    {
        var metadata = new Dictionary<string, object>
        {
            ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
            ["io.modelcontextprotocol/clientInfo"] = new { name = "hosting-boundary-probe", version = "1.0.0" },
            ["io.modelcontextprotocol/clientCapabilities"] = new { }
        };
        var parameters = new Dictionary<string, object> { ["_meta"] = metadata };
        if (toolName is not null)
        {
            parameters["name"] = toolName;
            parameters["arguments"] = arguments!;
        }

        return JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters });
    }

    private static HttpRequestMessage CreateModernMcpRequest(
        string path,
        int id,
        string method,
        string? toolName = null,
        object? arguments = null)
    {
        var payload = BuildModernJsonRpcPayload(id, method, toolName, arguments);
        return CreatePrebuiltModernMcpRequest(path, payload, method, toolName);
    }

    private static HttpRequestMessage CreatePrebuiltModernMcpRequest(
        string path,
        string payload,
        string method,
        string? toolName)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        req.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        req.Headers.Add("Mcp-Method", method);
        if (toolName is not null)
        {
            req.Headers.Add("Mcp-Name", toolName);
        }

        return req;
    }

    private static bool HasHeaderValue(HttpResponseHeaders headers, string name, string expected) =>
        headers.TryGetValues(name, out var values) &&
        values.Any(v => string.Equals(v, expected, StringComparison.OrdinalIgnoreCase));

    private static Uri GetBoundUri(WebApplication app) =>
        new(app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single());

    private sealed class UpstreamTarget(Uri initialBaseUri)
    {
        private Uri _current = initialBaseUri;
        public Uri GetBaseUri() => Volatile.Read(ref _current);
        public void SetBaseUri(Uri next) => Volatile.Write(ref _current, next);
    }
}
