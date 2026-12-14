using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;

// ── Self-tests (offline; no network or third-party packages) ──────────────────

static class SelfTests
{
    private const string HomeHtml =
        "<html><head><title>AI Strategy, Custom Software &amp; Cloud Consulting — Jamula</title>"
        + "<link rel=\"canonical\" href=\"https://jamula.net/\"></head>"
        + "<body><p>AI strategy.</p></body></html>";
    private const string NotFoundHtml =
        "<html><head><title>Page not found — Jamula</title></head>"
        + "<body><h1>Page not found</h1><a href=\"/\">Return to the home page</a></body></html>";

    public static async Task<int> RunAsync()
    {
        int failures = 0;

        void Assert(string name, bool condition)
        {
            if (condition)
                Console.WriteLine($"PASS: {name}");
            else
            {
                Console.Error.WriteLine($"FAIL: {name}");
                failures++;
            }
        }

        var monitorAssembly = typeof(Monitor).Assembly;
        Assert("AssemblyMetadata_GrantsInternalsOnlyToMonitorTests",
            monitorAssembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), false)
                .Cast<InternalsVisibleToAttribute>()
                .Select(attribute => attribute.AssemblyName)
                .SequenceEqual(new[] { typeof(SelfTests).Assembly.GetName().Name })
            && typeof(SelfTests).Assembly.GetName().Name == "JamulaMonitor.Tests"
            && !typeof(Monitor).IsPublic);

        RunCanonicalParserTests(Assert);
        await RunDnsTestsAsync(Assert);
        await RunHttpCancellationTestsAsync(Assert);
        await RunCliTestsAsync(Assert);
        await RunReadinessAuditTestsAsync(Assert);
        await RunDnsWireTestsAsync(Assert);

        var successfulRun = await RunWebScenarioAsync(DefaultResponse, Config.ApprovedHosts);
        Assert("AllApprovedHosts_CheckContentCanonicalUpgradeAnd404",
            successfulRun.ExitCode == 0
            && Config.ApprovedHosts.All(host => HasAllRequestTypes(successfulRun.Requests, host))
            && successfulRun.Output.Contains("All approved hostname checks passed.", StringComparison.Ordinal));

        var failedHostRun = await RunWebScenarioAsync(
            (request, host) => host == "jamula.net"
                && request.Scheme == Uri.UriSchemeHttps
                && request.AbsolutePath == "/"
                    ? throw new HttpRequestException("certificate chain validation failed")
                    : DefaultResponse(request, host),
            Config.ApprovedHosts);
        Assert("AllApprovedHosts_ContinuesAfterOneHostFails",
            failedHostRun.ExitCode == 3
            && Config.ApprovedHosts.All(host => HasAllRequestTypes(failedHostRun.Requests, host))
            && failedHostRun.Output.Contains("jamula.net: HTTPS:", StringComparison.Ordinal)
            && Config.ApprovedHosts.Skip(1).All(host =>
                failedHostRun.Output.Contains($"HTTPS OK: https://{host}/", StringComparison.Ordinal)));

        var multipleFailuresRun = await RunWebScenarioAsync(
            (request, host) => host == "jamula.net"
                && request.Scheme == Uri.UriSchemeHttps
                && request.AbsolutePath == "/"
                    ? HtmlResponse(HttpStatusCode.ServiceUnavailable, HomeHtml)
                    : host == "www.jamula.net"
                        && request.Scheme == Uri.UriSchemeHttps
                        && request.AbsolutePath == "/"
                            ? throw new HttpRequestException("second-host fixture failure")
                            : DefaultResponse(request, host),
            Config.ApprovedHosts);
        Assert("AllApprovedHosts_RetainsFirstFailureAndContinues",
            multipleFailuresRun.ExitCode == 4
            && Config.ApprovedHosts.All(host => HasAllRequestTypes(multipleFailuresRun.Requests, host))
            && multipleFailuresRun.Output.Contains("jamula.net: HTTPS:", StringComparison.Ordinal)
            && multipleFailuresRun.Output.Contains("www.jamula.net: HTTPS:", StringComparison.Ordinal)
            && Config.ApprovedHosts.Skip(2).All(host =>
                multipleFailuresRun.Output.Contains($"HTTPS OK: https://{host}/", StringComparison.Ordinal)));

        await AssertScenarioAsync(
            "HttpsCertificateFailure_IsReportedForHostname",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? throw new HttpRequestException("certificate chain validation failed")
                : DefaultResponse(request, _),
            3,
            "jamula.net: HTTPS: request");

        await AssertScenarioAsync(
            "HttpsTimeout_IsReportedForHostname",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? throw new TaskCanceledException("fixture timeout")
                : DefaultResponse(request, _),
            3,
            "HTTPS: request to https://jamula.net/ timed out");

        await AssertScenarioAsync(
            "HttpsNonSuccessStatus_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.ServiceUnavailable, HomeHtml)
                : DefaultResponse(request, _),
            4,
            "jamula.net: HTTPS:");

        await AssertScenarioAsync(
            "MalformedCanonicalHref_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.OK, HomeHtml.Replace(
                    "href=\"https://jamula.net/\"", "href=\"\"", StringComparison.Ordinal))
                : DefaultResponse(request, _),
            6,
            "canonical link has an absent or empty href");

        await AssertScenarioAsync(
            "StaleHomeTitle_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.OK, HomeHtml.Replace(
                    "AI Strategy, Custom Software &amp; Cloud Consulting — Jamula",
                    "Home — Jamula", StringComparison.Ordinal))
                : DefaultResponse(request, _),
            9,
            "jamula.net: page content:");

        await AssertScenarioAsync(
            "MissingHomeTitle_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.OK, HomeHtml.Replace(
                    "<title>AI Strategy, Custom Software &amp; Cloud Consulting — Jamula</title>",
                    "", StringComparison.Ordinal))
                : DefaultResponse(request, _),
            9,
            "jamula.net: page content:");

        await AssertScenarioAsync(
            "UnexpectedHomeContent_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.OK, HomeHtml.Replace("AI strategy.", "Other content.", StringComparison.Ordinal))
                : DefaultResponse(request, _),
            9,
            "jamula.net: page content:");

        await AssertScenarioAsync(
            "IncorrectCanonical_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.OK,
                    HomeHtml.Replace(Config.ExpectedCanonical, "https://www.jamula.net/", StringComparison.Ordinal))
                : DefaultResponse(request, _),
            7,
            "jamula.net: canonical URL:");

        await AssertScenarioAsync(
            "AbsentCanonical_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttps && request.AbsolutePath == "/"
                ? HtmlResponse(HttpStatusCode.OK,
                    HomeHtml.Replace("<link rel=\"canonical\" href=\"https://jamula.net/\">", "", StringComparison.Ordinal))
                : DefaultResponse(request, _),
            5,
            "jamula.net: canonical URL:");

        await AssertScenarioAsync(
            "AbsentHttpUpgrade_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? HtmlResponse(HttpStatusCode.OK, HomeHtml)
                : DefaultResponse(request, _),
            8,
            "jamula.net: HTTP-to-HTTPS upgrade:");

        await AssertScenarioAsync(
            "WrongHostHttpUpgrade_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? RedirectResponse(new Uri(
                    $"https://www.jamula.net{Config.UpgradePath}?{Config.UpgradeQuery}"))
                : DefaultResponse(request, _),
            8,
            "jamula.net: HTTP-to-HTTPS upgrade:");

        await AssertScenarioAsync(
            "HttpUpgradePathLoss_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? RedirectResponse(new Uri(
                    $"https://jamula.net/?{Config.UpgradeQuery}"))
                : DefaultResponse(request, _),
            8,
            "same path and query");

        await AssertScenarioAsync(
            "HttpUpgradeQueryLoss_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? RedirectResponse(new Uri($"https://jamula.net{Config.UpgradePath}"))
                : DefaultResponse(request, _),
            8,
            "same path and query");

        await AssertScenarioAsync(
            "NonRedirectHttpStatus_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? RedirectResponse(
                    new Uri($"https://jamula.net{Config.UpgradePath}?{Config.UpgradeQuery}"),
                    HttpStatusCode.NotModified)
                : DefaultResponse(request, _),
            8,
            "expected HTTPS on the same hostname");

        await AssertScenarioAsync(
            "HttpUpgradeWrongScheme_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? RedirectResponse(new Uri(
                    $"http://jamula.net{Config.UpgradePath}?{Config.UpgradeQuery}"))
                : DefaultResponse(request, _),
            8,
            "expected HTTPS on the same hostname");

        await AssertScenarioAsync(
            "HttpUpgradeMissingLocation_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? new HttpResponseMessage(HttpStatusCode.MovedPermanently)
                : DefaultResponse(request, _),
            8,
            "Location '(absent)'");

        await AssertScenarioAsync(
            "HttpUpgradeWrongPort_IsRejected",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? RedirectResponse(new Uri(
                    $"https://jamula.net:444{Config.UpgradePath}?{Config.UpgradeQuery}"))
                : DefaultResponse(request, _),
            8,
            "expected HTTPS on the same hostname");

        foreach (var statusCode in new[]
        {
            HttpStatusCode.Found,
            HttpStatusCode.SeeOther,
            HttpStatusCode.TemporaryRedirect,
            HttpStatusCode.PermanentRedirect
        })
        {
            await AssertScenarioAsync(
                $"HttpUpgrade_{statusCode}_IsAccepted",
                (request, host) => request.Scheme == Uri.UriSchemeHttp
                    ? RedirectResponse(new Uri(
                        $"https://{host}{Config.UpgradePath}?{Config.UpgradeQuery}"), statusCode)
                    : DefaultResponse(request, host),
                0,
                "HTTP upgrade OK:");
        }

        await AssertScenarioAsync(
            "HttpUpgradeTimeout_IsReported",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? throw new TaskCanceledException("fixture timeout")
                : DefaultResponse(request, _),
            8,
            "request to http://jamula.net/__jamula_monitor_path_check__?jamula-monitor=1 timed out");

        await AssertScenarioAsync(
            "HttpUpgradeRequestFailure_IsReported",
            (request, _) => request.Scheme == Uri.UriSchemeHttp
                ? throw new HttpRequestException("fixture connection failure")
                : DefaultResponse(request, _),
            8,
            "request to http://jamula.net/__jamula_monitor_path_check__?jamula-monitor=1 failed");

        await AssertScenarioAsync(
            "Missing404Status_IsRejected",
            (request, _) => request.AbsolutePath == Config.NotFoundPath
                ? HtmlResponse(HttpStatusCode.OK, HomeHtml)
                : DefaultResponse(request, _),
            10,
            "jamula.net: 404 experience:");

        await AssertScenarioAsync(
            "HomepageFallbackOn404_IsRejected",
            (request, _) => request.AbsolutePath == Config.NotFoundPath
                ? HtmlResponse(HttpStatusCode.NotFound, HomeHtml)
                : DefaultResponse(request, _),
            10,
            "Page not found — Jamula");

        await AssertScenarioAsync(
            "GenericPlatform404Page_IsRejected",
            (request, _) => request.AbsolutePath == Config.NotFoundPath
                ? HtmlResponse(HttpStatusCode.NotFound,
                    "<html><head><title>Azure Static Web Apps - 404: Page not found</title></head>"
                    + "<body><h1>404: Page not found</h1></body></html>")
                : DefaultResponse(request, _),
            10,
            "Return to the home page");

        await AssertScenarioAsync(
            "NotFoundTimeout_IsReported",
            (request, _) => request.AbsolutePath == Config.NotFoundPath
                ? throw new TaskCanceledException("fixture timeout")
                : DefaultResponse(request, _),
            10,
            "404 experience: request to https://jamula.net/__jamula_monitor_not_found__ timed out");

        await AssertScenarioAsync(
            "NotFoundRequestFailure_IsReported",
            (request, _) => request.AbsolutePath == Config.NotFoundPath
                ? throw new HttpRequestException("fixture connection failure")
                : DefaultResponse(request, _),
            10,
            "404 experience: request to https://jamula.net/__jamula_monitor_not_found__ failed");

        Console.WriteLine(failures == 0
            ? "\nAll monitor self-tests passed."
            : $"\n{failures} monitor self-test(s) FAILED.");
        return failures == 0 ? 0 : 1;

        async Task AssertScenarioAsync(
            string name,
            Func<Uri, string, HttpResponseMessage> responseFactory,
            int expectedExitCode,
            string expectedDiagnostic)
        {
            var scenario = await RunWebScenarioAsync(responseFactory, ["jamula.net"]);
            Assert(name,
                scenario.ExitCode == expectedExitCode
                && scenario.Output.Contains(expectedDiagnostic, StringComparison.Ordinal));
        }
    }

    private static async Task RunDnsTestsAsync(Action<string, bool> assert)
    {
        var requests = new List<Uri>();
        bool resolverCalled = false;
        using var unlabelledConsoleOutput = new StringWriter();
        TextWriter originalConsoleOutput = Console.Out;
        (int? ExitCode, bool WasCanceled, string Output, string Error) successfulRun;
        try
        {
            Console.SetOut(unlabelledConsoleOutput);
            successfulRun = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
                CancellationToken.None,
                async (host, addressFamily, _) =>
                {
                    await Task.Yield();
                    resolverCalled = host == Config.ApexHost
                        && addressFamily == AddressFamily.InterNetwork;
                    return new[]
                    {
                        IPAddress.Parse(Config.ApprovedIp),
                        IPAddress.Parse(Config.ApprovedIp)
                    };
                },
                () => new ScenarioHttpMessageHandler(request =>
                {
                    Uri uri = request.RequestUri!;
                    requests.Add(uri);
                    return DefaultResponse(uri, uri.Host);
                }),
                output,
                errorOutput));
        }
        finally
        {
            Console.SetOut(originalConsoleOutput);
        }
        assert("Monitor_DnsApprovedAddressRunsOfflineHostChecks",
            successfulRun.ExitCode == 0
            && !successfulRun.WasCanceled
            && resolverCalled
            && Config.ApprovedHosts.All(host => HasAllRequestTypes(requests, host)));
        assert("Monitor_FakeSuccessOutputIsCapturedAndNotPrintedUnlabelled",
            successfulRun.Output.Contains(
                $"DNS OK: {Config.ApexHost} → {Config.ApprovedIp}", StringComparison.Ordinal)
            && successfulRun.Output.Contains(
                $"HTTPS OK: https://{Config.ApexHost}/ → HTTP 200", StringComparison.Ordinal)
            && new[]
            {
                "DNS OK:",
                "HTTPS OK:",
                "Page content OK:",
                "Canonical OK:",
                "HTTP upgrade OK:",
                "404 experience OK:",
                "All approved hostname checks passed."
            }.All(message =>
                !unlabelledConsoleOutput.ToString().Contains(message, StringComparison.Ordinal)));

        ScenarioHttpMessageHandler? ownedHandler = null;
        var ownedHandlerRun = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
            CancellationToken.None,
            (_, _, _) => Task.FromResult(new[] { IPAddress.Parse(Config.ApprovedIp) }),
            () => ownedHandler = new ScenarioHttpMessageHandler(request =>
            {
                Uri uri = request.RequestUri!;
                return DefaultResponse(uri, uri.Host);
            }),
            output,
            errorOutput));
        assert("Monitor_HttpClientDisposesHandlerExactlyOnce",
            ownedHandlerRun.ExitCode == 0
            && !ownedHandlerRun.WasCanceled
            && ownedHandler?.DisposeCount == 1);

        bool socketFailureCreatedHandler = false;
        var socketFailure = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
            CancellationToken.None,
            (_, _, _) => Task.FromException<IPAddress[]>(
                new SocketException((int)SocketError.HostNotFound)),
            () =>
            {
                socketFailureCreatedHandler = true;
                return CreateUnusedHandler();
            },
            output,
            errorOutput));
        assert("Monitor_DnsSocketExceptionReturnsFailureBeforeHttp",
            socketFailure.ExitCode == 1 && !socketFailureCreatedHandler);

        bool emptyResponseCreatedHandler = false;
        var emptyResponse = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
            CancellationToken.None,
            (_, _, _) => Task.FromResult(Array.Empty<IPAddress>()),
            () =>
            {
                emptyResponseCreatedHandler = true;
                return CreateUnusedHandler();
            },
            output,
            errorOutput));
        assert("Monitor_DnsEmptyResponseReturnsFailureBeforeHttp",
            emptyResponse.ExitCode == 1 && !emptyResponseCreatedHandler);

        bool ipv6OnlyHandlerCreated = false;
        var ipv6OnlyResponse = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
            CancellationToken.None,
            (_, _, _) => Task.FromResult(new[] { IPAddress.IPv6Loopback }),
            () =>
            {
                ipv6OnlyHandlerCreated = true;
                return CreateUnusedHandler();
            },
            output,
            errorOutput));
        assert("Monitor_DnsIpv6OnlyResponseReturnsFailureBeforeHttp",
            ipv6OnlyResponse.ExitCode == 1 && !ipv6OnlyHandlerCreated);

        bool driftCreatedHandler = false;
        var drift = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
            CancellationToken.None,
            (_, _, _) => Task.FromResult(new[] { IPAddress.Parse("203.0.113.8") }),
            () =>
            {
                driftCreatedHandler = true;
                return CreateUnusedHandler();
            },
            output,
            errorOutput));
        assert("Monitor_DnsDriftReturnsFailureBeforeHttp",
            drift.ExitCode == 2 && !driftCreatedHandler);

        bool multipleAddressHandlerCreated = false;
        var multipleAddressDrift = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
            CancellationToken.None,
            (_, _, _) => Task.FromResult(new[]
            {
                IPAddress.Parse(Config.ApprovedIp),
                IPAddress.Parse("203.0.113.8")
            }),
            () =>
            {
                multipleAddressHandlerCreated = true;
                return CreateUnusedHandler();
            },
            output,
            errorOutput));
        assert("Monitor_DnsMultipleDistinctAddressesAreDrift",
            multipleAddressDrift.ExitCode == 2 && !multipleAddressHandlerCreated);

        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        bool canceledHandlerCreated = false;
        var canceledRun = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
                canceledCts.Token,
                (_, _, ct) => Task.FromCanceled<IPAddress[]>(ct),
                () =>
                {
                    canceledHandlerCreated = true;
                    return CreateUnusedHandler();
                },
                output,
                errorOutput));
        assert("Monitor_DnsCancellationPropagatesBeforeHttp",
            canceledRun.WasCanceled && canceledCts.IsCancellationRequested && !canceledHandlerCreated);

        bool unexpectedCancellationHandlerCreated = false;
        var unexpectedCancellationRun = await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
                CancellationToken.None,
                (_, _, _) => Task.FromException<IPAddress[]>(
                    new OperationCanceledException("unexpected resolver cancellation")),
                () =>
                {
                    unexpectedCancellationHandlerCreated = true;
                    return CreateUnusedHandler();
                },
                output,
                errorOutput));
        assert("Monitor_UnrequestedDnsCancellationPropagates",
            unexpectedCancellationRun.WasCanceled
            && unexpectedCancellationRun.ExitCode is null
            && !unexpectedCancellationHandlerCreated);

        bool unexpectedFailureCreatedHandler = false;
        var resolverFailure = new InvalidOperationException("unexpected resolver failure");
        Exception? observedFailure = null;
        try
        {
            await CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
                CancellationToken.None,
                (_, _, _) => Task.FromException<IPAddress[]>(resolverFailure),
                () =>
                {
                    unexpectedFailureCreatedHandler = true;
                    return CreateUnusedHandler();
                },
                output,
                errorOutput));
        }
        catch (InvalidOperationException ex)
        {
            observedFailure = ex;
        }
        assert("Monitor_UnexpectedDnsFailurePropagatesBeforeHttp",
            ReferenceEquals(observedFailure, resolverFailure) && !unexpectedFailureCreatedHandler);
    }

    private static async Task RunHttpCancellationTestsAsync(Action<string, bool> assert)
    {
        string[] expectedRequests =
        [
            "https://jamula.net/",
            "http://jamula.net/__jamula_monitor_path_check__?jamula-monitor=1",
            "https://jamula.net/__jamula_monitor_not_found__"
        ];
        foreach (var (name, canceledRequestIndex) in new[]
        {
            ("Monitor_HomeCancellationPropagatesAndDisposesHandler", 0),
            ("Monitor_UpgradeCancellationPropagatesAndDisposesHandler", 1),
            ("Monitor_NotFoundCancellationPropagatesAndDisposesHandler", 2)
        })
        {
            using var cts = new CancellationTokenSource();
            var requests = new List<Uri>();
            var requestStarted = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var pendingResponse = new TaskCompletionSource<HttpResponseMessage>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            bool handlerObservedCancellation = false;
            bool completedWithinBudget = false;
            ScenarioHttpMessageHandler? handler = null;
            var run = CaptureMonitorRunAsync((output, errorOutput) => Monitor.RunAsync(
                cts.Token,
                (_, _, _) => Task.FromResult(new[] { IPAddress.Parse(Config.ApprovedIp) }),
                () => handler = new ScenarioHttpMessageHandler(async (request, token) =>
                {
                    Uri uri = request.RequestUri!;
                    requests.Add(uri);
                    if (requests.Count == canceledRequestIndex + 1)
                    {
                        using var registration = token.Register(() =>
                        {
                            handlerObservedCancellation = true;
                            pendingResponse.TrySetCanceled(token);
                        });
                        requestStarted.SetResult();
                        return await pendingResponse.Task;
                    }
                    return DefaultResponse(uri, uri.Host);
                }),
                output,
                errorOutput));

            (int? ExitCode, bool WasCanceled, string Output, string Error) result = default;
            try
            {
                await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
                cts.Cancel();
                result = await run.WaitAsync(TimeSpan.FromSeconds(2));
                completedWithinBudget = true;
            }
            catch (TimeoutException)
            {
                // The cleanup below drains a request whose token was not propagated.
            }
            finally
            {
                cts.Cancel();
                pendingResponse.TrySetCanceled();
                await run.WaitAsync(TimeSpan.FromSeconds(2));
            }

            assert(name,
                completedWithinBudget && handlerObservedCancellation
                && result.WasCanceled && result.ExitCode is null
                && cts.IsCancellationRequested
                && requests.Select(uri => uri.AbsoluteUri)
                    .SequenceEqual(expectedRequests.Take(canceledRequestIndex + 1))
                && handler?.DisposeCount == 1);
        }
    }

    private static async Task<(int? ExitCode, bool WasCanceled, string Output, string Error)> CaptureMonitorRunAsync(
        Func<TextWriter, TextWriter, Task<int>> runAsync)
    {
        using var output = new StringWriter();
        using var errorOutput = new StringWriter();
        try
        {
            return (await runAsync(output, errorOutput), false, output.ToString(), errorOutput.ToString());
        }
        catch (OperationCanceledException)
        {
            return (null, true, output.ToString(), errorOutput.ToString());
        }
    }

    private static async Task RunCliTestsAsync(Action<string, bool> assert)
    {
        var unknownArgument = await RunMonitorCliAsync("--unknown");
        assert("Cli_UnknownArgumentReturnsUsageWithoutNetwork",
            unknownArgument.ExitCode == 64
            && unknownArgument.Output.Contains(MonitorCli.UsageText, StringComparison.Ordinal)
            && !unknownArgument.Output.Contains("DNS:", StringComparison.Ordinal));

        var extraSelfTestArgument = await RunMonitorCliAsync("--self-test", "unexpected");
        assert("Cli_SelfTestRejectsUnexpectedArgumentsWithoutNetwork",
            extraSelfTestArgument.ExitCode == 64
            && extraSelfTestArgument.Output.Contains(MonitorCli.UsageText, StringComparison.Ordinal)
            && !extraSelfTestArgument.Output.Contains("DNS:", StringComparison.Ordinal));

        using var badAuditErr = new StringWriter();
        int badAuditExit = await MonitorCli.ExecuteAsync(
            ["--audit-readiness", "--extra"],
            _ => Task.FromResult(0),
            (_, _) => Task.FromResult(0),
            _ => null,
            TimeSpan.FromSeconds(5),
            badAuditErr);
        assert("Cli_AuditReadinessRejectsUnknownSubflag",
            badAuditExit == 64
            && badAuditErr.ToString().Contains(MonitorCli.UsageText, StringComparison.Ordinal));

        bool? observedJsonFlag = null;
        using var auditTextErr = new StringWriter();
        int auditTextExit = await MonitorCli.ExecuteAsync(
            ["--audit-readiness"],
            _ => Task.FromResult(99),
            (json, _) =>
            {
                observedJsonFlag = json;
                return Task.FromResult(0);
            },
            _ => null,
            TimeSpan.FromSeconds(5),
            auditTextErr);
        assert("Cli_AuditReadinessTextModeDelegatesToAuditor",
            auditTextExit == 0 && observedJsonFlag == false && auditTextErr.ToString().Length == 0);

        bool? observedJsonTrue = null;
        using var auditJsonErr = new StringWriter();
        int auditJsonExit = await MonitorCli.ExecuteAsync(
            ["--audit-readiness", "--json"],
            _ => Task.FromResult(99),
            (json, _) =>
            {
                observedJsonTrue = json;
                return Task.FromResult(0);
            },
            _ => null,
            TimeSpan.FromSeconds(5),
            auditJsonErr);
        assert("Cli_AuditReadinessJsonModeDelegatesToAuditor",
            auditJsonExit == 0 && observedJsonTrue == true && auditJsonErr.ToString().Length == 0);

        using var auditTimeoutErr = new StringWriter();
        int auditTimeoutExit = await MonitorCli.ExecuteAsync(
            ["--audit-readiness"],
            _ => Task.FromResult(99),
            async (_, ct) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return 0;
            },
            _ => null,
            TimeSpan.FromMilliseconds(5),
            auditTimeoutErr);
        assert("Cli_AuditReadinessGlobalBudgetTimeoutReturns3",
            auditTimeoutExit == 3
            && auditTimeoutErr.ToString().Contains("Monitor timed out (110-second global budget exceeded).", StringComparison.Ordinal));

        using var prodHandler = (HttpClientHandler)Monitor.CreateProductionHandler();
        assert("Monitor_ProductionHandlerDisablesAutoRedirect", !prodHandler.AllowAutoRedirect);

        using var okErr = new StringWriter();
        int delegatedExit = await MonitorCli.ExecuteAsync(
            [],
            _ => Task.FromResult(0),
            _ => null,
            TimeSpan.FromSeconds(5),
            okErr);
        assert("Cli_DefaultArgsDelegateToMonitorRunner", delegatedExit == 0 && okErr.ToString().Length == 0);

        using var timeoutErr = new StringWriter();
        int timeoutExit = await MonitorCli.ExecuteAsync(
            [],
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return 0;
            },
            _ => null,
            TimeSpan.FromMilliseconds(5),
            timeoutErr);
        assert("Cli_GlobalBudgetTimeoutReturns3AndLogsError",
            timeoutExit == 3
            && timeoutErr.ToString().Contains("Monitor timed out (110-second global budget exceeded).", StringComparison.Ordinal));

        ProcessStartInfo? capturedPsi = null;
        using var selfTestErr = new StringWriter();
        int selfTestExit = await MonitorCli.ExecuteAsync(
            ["--self-test"],
            _ => Task.FromResult(99),
            psi =>
            {
                capturedPsi = psi;
                var stub = new ProcessStartInfo("dotnet", "--version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                return Process.Start(stub);
            },
            TimeSpan.FromSeconds(5),
            selfTestErr);
        assert("Cli_SelfTestDispatchesTestProjectRunner",
            selfTestExit == 0
            && capturedPsi is not null
            && capturedPsi.ArgumentList.Contains("Release"));

        using var nullProcErr = new StringWriter();
        int nullProcExit = await MonitorCli.ExecuteAsync(
            ["--self-test"],
            _ => Task.FromResult(99),
            _ => null,
            TimeSpan.FromSeconds(5),
            nullProcErr);
        assert("Cli_SelfTestNullProcessReturns1",
            nullProcExit == 1
            && nullProcErr.ToString().Contains("Unable to start monitor self-test runner.", StringComparison.Ordinal));

        using var win32Err = new StringWriter();
        int win32Exit = await MonitorCli.ExecuteAsync(
            ["--self-test"],
            _ => Task.FromResult(99),
            _ => throw new System.ComponentModel.Win32Exception("missing dotnet binary"),
            TimeSpan.FromSeconds(5),
            win32Err);
        assert("Cli_SelfTestLaunchExceptionReturns1",
            win32Exit == 1
            && win32Err.ToString().Contains("missing dotnet binary", StringComparison.Ordinal));

        using var invalidOpErr = new StringWriter();
        int invalidOpExit = await MonitorCli.ExecuteAsync(
            ["--self-test"],
            _ => Task.FromResult(99),
            _ => throw new InvalidOperationException("invalid start info"),
            TimeSpan.FromSeconds(5),
            invalidOpErr);
        assert("Cli_SelfTestInvalidOperationReturns1",
            invalidOpExit == 1
            && invalidOpErr.ToString().Contains("invalid start info", StringComparison.Ordinal));

        var missing404Title = await RunWebScenarioAsync(
            (request, host) => request.AbsolutePath == Config.NotFoundPath
                ? HtmlResponse(HttpStatusCode.NotFound, "<html><body>Return to the home page</body></html>")
                : DefaultResponse(request, host),
            ["jamula.net"]);
        assert("NotFoundMissingTitleTag_IsRejected",
            missing404Title.ExitCode == 10
            && missing404Title.Output.Contains("404 experience", StringComparison.Ordinal));
    }

    private static async Task<(int ExitCode, string Output)> RunMonitorCliAsync(params string[] args)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "JamulaMonitor.dll"));
        foreach (string argument in args)
            startInfo.ArgumentList.Add(argument);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Unable to start monitor CLI fixture.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }

    private static HttpMessageHandler CreateUnusedHandler() =>
        new ScenarioHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

    private static void RunCanonicalParserTests(Action<string, bool> assert)
    {
        var (validResult, validHref) = CanonicalParser.Extract(
            "<html><head><link rel=\"canonical\" href=\"https://jamula.net/\"></head></html>");
        assert("CanonicalParser_ExtractsValidCanonical",
            validResult == CanonicalResult.Ok && validHref == Config.ExpectedCanonical);

        var (absentResult, _) = CanonicalParser.Extract("<html><head></head></html>");
        assert("CanonicalParser_ReportsAbsentCanonical", absentResult == CanonicalResult.Absent);

        var (malformedResult, _) = CanonicalParser.Extract("<link rel=\"canonical\">");
        assert("CanonicalParser_ReportsMissingHref", malformedResult == CanonicalResult.MalformedHref);

        var (emptyHrefResult, _) = CanonicalParser.Extract("<link rel=\"canonical\" href=\"\">");
        assert("CanonicalParser_ReportsEmptyHref", emptyHrefResult == CanonicalResult.MalformedHref);

        var (quotedResult, quotedHref) = CanonicalParser.Extract(
            "<link href='https://jamula.net/' rel='canonical'>");
        assert("CanonicalParser_HandlesSingleQuotesAndReversedAttributes",
            quotedResult == CanonicalResult.Ok && quotedHref == Config.ExpectedCanonical);

        var (boundaryResult, _) = CanonicalParser.Extract(
            "<link data-rel=\"canonical\" data-href=\"https://jamula.net/\">");
        assert("CanonicalParser_IgnoresHyphenatedAttributePrefixes",
            boundaryResult == CanonicalResult.Absent);
    }

    private static async Task<(int ExitCode, string Output, List<Uri> Requests)> RunWebScenarioAsync(
        Func<Uri, string, HttpResponseMessage> responseFactory,
        IReadOnlyList<string> hosts)
    {
        var requests = new List<Uri>();
        using var handler = new ScenarioHttpMessageHandler((request) =>
        {
            Uri uri = request.RequestUri!;
            requests.Add(uri);
            return responseFactory(uri, uri.Host);
        });
        using var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
        using var output = new StringWriter();
        int exitCode = await Monitor.CheckApprovedHostsAsync(
            client, hosts, output, CancellationToken.None);
        return (exitCode, output.ToString(), requests);
    }

    private static bool HasAllRequestTypes(IReadOnlyList<Uri> requests, string host) =>
        requests.Any(uri =>
            uri.Host == host && uri.Scheme == Uri.UriSchemeHttps && uri.AbsolutePath == "/")
        && requests.Any(uri =>
            uri.Host == host && uri.Scheme == Uri.UriSchemeHttp
            && uri.AbsolutePath == Config.UpgradePath && uri.Query == $"?{Config.UpgradeQuery}")
        && requests.Any(uri =>
            uri.Host == host && uri.Scheme == Uri.UriSchemeHttps
            && uri.AbsolutePath == Config.NotFoundPath);

    private static HttpResponseMessage DefaultResponse(Uri request, string host)
    {
        if (request.Scheme == Uri.UriSchemeHttp)
        {
            return RedirectResponse(new Uri(
                $"https://{host}{Config.UpgradePath}?{Config.UpgradeQuery}"));
        }

        if (request.AbsolutePath == Config.NotFoundPath)
            return HtmlResponse(HttpStatusCode.NotFound, NotFoundHtml);

        return HtmlResponse(HttpStatusCode.OK, HomeHtml);
    }

    private static HttpResponseMessage HtmlResponse(HttpStatusCode statusCode, string html) =>
        new(statusCode)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        };

    private static HttpResponseMessage RedirectResponse(
        Uri location,
        HttpStatusCode statusCode = HttpStatusCode.MovedPermanently)
    {
        var response = new HttpResponseMessage(statusCode);
        response.Headers.Location = location;
        return response;
    }

    private const string ValidReleaseVersion = "0.1.0";
    private const string ValidReleaseRevision = "e753976bed605d3a59a1d971a57ff6f678e43a37";
    private const string AlternateRevision = "be271460123456789abcdef0123456789abcdef0";
    private const string ValidReleaseJson =
        "{\"version\":\"0.1.0\",\"revision\":\"e753976bed605d3a59a1d971a57ff6f678e43a37\",\"run\":\"47732869212\",\"attempt\":\"1\"}";
    private const string ValidRobotsTxt =
        "User-agent: *\nAllow: /\n\nSitemap: https://jamula.net/sitemap-index.xml\n";
    private const string ValidSitemapXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><sitemapindex xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\"><sitemap><loc>https://jamula.net/sitemap-0.xml</loc></sitemap></sitemapindex>";
    private const string ValidLlmsTxt =
        "# Jamula\n\n> AI strategy, custom software, and cloud consulting.\n\nCanonical site: https://jamula.net/\nDirect inquiry: mailto:spam@jamula.net\n\n## Core Pages\n\n## Technical Notes\n";
    private const string ValidTechHtml =
        "<html><head><title>Technical notes — Jamula</title><link rel=\"canonical\" href=\"https://jamula.net/tech/\"></head>"
        + "<body><h1>Technical notes</h1><a href=\"/llms.txt\">/llms.txt</a></body></html>";

    private static HttpResponseMessage DefaultAuditHttpResponse(Uri uri)
    {
        if (uri.AbsolutePath == "/release.json")
            return TypedResponse(HttpStatusCode.OK, ValidReleaseJson, "application/json");
        if (uri.AbsolutePath == "/robots.txt")
            return TypedResponse(HttpStatusCode.OK, ValidRobotsTxt, "text/plain");
        if (uri.AbsolutePath == "/sitemap-index.xml")
            return TypedResponse(HttpStatusCode.OK, ValidSitemapXml, "application/xml");
        if (uri.AbsolutePath == "/llms.txt")
            return TypedResponse(HttpStatusCode.OK, ValidLlmsTxt, "text/plain");
        if (uri.AbsolutePath == "/tech/")
            return TypedResponse(HttpStatusCode.OK, ValidTechHtml, "text/html");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static DnsQueryResult DefaultAuditDnsResponse(string name, DnsRecordType recordType)
    {
        if (recordType == DnsRecordType.Mx)
        {
            return new DnsQueryResult(
                DnsLookupStatus.NoError,
                [$"0 {name.Replace('.', '-')}.mail.protection.outlook.com."]);
        }

        if (name.StartsWith("_dmarc.", StringComparison.OrdinalIgnoreCase))
        {
            return new DnsQueryResult(
                DnsLookupStatus.NoError,
                ["v=DMARC1; p=quarantine; rua=mailto:dmarc@jamula.net"]);
        }

        return new DnsQueryResult(
            DnsLookupStatus.NoError,
            [
                "v=spf1 include:spf.protection.outlook.com -all",
                "google-site-verification=verified-token-123"
            ]);
    }

    private static HttpResponseMessage TypedResponse(
        HttpStatusCode statusCode,
        string content,
        string? mediaType)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(content, Encoding.UTF8)
        };
        response.Content.Headers.ContentType = mediaType is null
            ? null
            : new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        return response;
    }

    private static HttpResponseMessage CharsetResponse(
        HttpStatusCode statusCode,
        string content,
        string mediaType,
        string charSet)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content))
        };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType)
        {
            CharSet = charSet
        };
        return response;
    }

    private static async Task<(int ExitCode, string Output)> RunAuditScenarioAsync(
        bool jsonOutput,
        Func<Uri, HttpResponseMessage>? httpFactory = null,
        Func<string, DnsRecordType, DnsQueryResult>? dnsFactory = null)
    {
        using var output = new StringWriter();
        int exitCode = await ReadinessAuditor.RunAsync(
            jsonOutput,
            CancellationToken.None,
            () => new ScenarioHttpMessageHandler(req => (httpFactory ?? DefaultAuditHttpResponse)(req.RequestUri!)),
            (domain, recordType, _) => Task.FromResult((dnsFactory ?? DefaultAuditDnsResponse)(domain, recordType)),
            output);
        return (exitCode, output.ToString());
    }

    private static async Task RunReadinessAuditTestsAsync(Action<string, bool> assert)
    {
        var allGreenText = await RunAuditScenarioAsync(jsonOutput: false);
        assert("Audit_AllGreenTextModePassesWithSummary",
            allGreenText.ExitCode == 0
            && allGreenText.Output.Contains(
                $"Readiness audit summary: status=PASS release={ValidReleaseVersion}@{ValidReleaseRevision} pass=17 warn=0 fail=0",
                StringComparison.Ordinal)
            && !allGreenText.Output.Contains("::error::", StringComparison.Ordinal));

        var allGreenJson = await RunAuditScenarioAsync(
            jsonOutput: true,
            httpFactory: uri => uri.AbsolutePath == "/sitemap-index.xml"
                ? TypedResponse(HttpStatusCode.OK, ValidSitemapXml, "text/xml")
                : DefaultAuditHttpResponse(uri),
            dnsFactory: (domain, recordType) =>
            {
                if (domain == "_dmarc.jamula.net")
                    return new DnsQueryResult(DnsLookupStatus.NoError, ["v=DMARC1; p=none; adkim=r; aspf=r"]);
                if (domain == "_dmarc.jamula.com")
                    return new DnsQueryResult(DnsLookupStatus.NoError, ["v=DMARC1; p=reject; pct=100;"]);
                if (domain == "jamula.com" && recordType == DnsRecordType.Txt)
                {
                    return new DnsQueryResult(
                        DnsLookupStatus.NoError,
                        ["v=spf1", "google-site-verification=token-com"]);
                }
                if (domain == "jamula.com" && recordType == DnsRecordType.Mx)
                    return new DnsQueryResult(DnsLookupStatus.NoError, ["mail.jamula.com."]);
                return DefaultAuditDnsResponse(domain, recordType);
            });
        using (JsonDocument greenDoc = JsonDocument.Parse(allGreenJson.Output))
        {
            JsonElement root = greenDoc.RootElement;
            assert("Audit_AllGreenJsonModeEmitsStructuredPayload",
                allGreenJson.ExitCode == 0
                && root.GetProperty("overallStatus").GetString() == "PASS"
                && root.GetProperty("exitCode").GetInt32() == 0
                && root.GetProperty("convergedRelease").GetProperty("converged").GetBoolean()
                && root.GetProperty("convergedRelease").GetProperty("version").GetString() == ValidReleaseVersion
                && root.GetProperty("convergedRelease").GetProperty("revision").GetString() == ValidReleaseRevision
                && root.GetProperty("counts").GetProperty("pass").GetInt32() == 17
                && root.GetProperty("counts").GetProperty("warn").GetInt32() == 0
                && root.GetProperty("counts").GetProperty("fail").GetInt32() == 0
                && root.GetProperty("findings").GetArrayLength() == 17);
        }

        var missingDmarcJson = await RunAuditScenarioAsync(
            jsonOutput: true,
            dnsFactory: (domain, recordType) =>
            {
                if (domain == "_dmarc.jamula.net")
                    return new DnsQueryResult(DnsLookupStatus.NxDomain, []);
                if (domain == "_dmarc.jamula.com")
                    return new DnsQueryResult(
                        DnsLookupStatus.NoError,
                        ["v=dmarc1; p=quarantine", "v=DMARC1 p=quarantine", "unrelated-txt"]);
                return DefaultAuditDnsResponse(domain, recordType);
            });
        using (JsonDocument warnDoc = JsonDocument.Parse(missingDmarcJson.Output))
        {
            JsonElement root = warnDoc.RootElement;
            var dmarcFindings = root.GetProperty("findings")
                .EnumerateArray()
                .Where(f => f.GetProperty("checkId").GetString() == "dns-dmarc")
                .ToList();
            assert("Audit_MissingDmarcReportsWarnAdvisoryAndExitsZero",
                missingDmarcJson.ExitCode == 0
                && root.GetProperty("overallStatus").GetString() == "WARN"
                && root.GetProperty("exitCode").GetInt32() == 0
                && root.GetProperty("counts").GetProperty("warn").GetInt32() == 2
                && dmarcFindings.Count == 2
                && dmarcFindings.All(f =>
                    f.GetProperty("status").GetString() == "WARN"
                    && f.GetProperty("severity").GetString() == "ADVISORY")
                && dmarcFindings[0].GetProperty("detail").GetString()!.Contains("NXDOMAIN", StringComparison.Ordinal)
                && dmarcFindings[1].GetProperty("detail").GetString()!.Contains("no v=DMARC1 TXT record", StringComparison.Ordinal));
        }

        var duplicateAndMalformedDmarc = await RunAuditScenarioAsync(
            jsonOutput: true,
            dnsFactory: (domain, recordType) =>
            {
                if (domain == "_dmarc.jamula.net")
                    return new DnsQueryResult(
                        DnsLookupStatus.NoError,
                        ["v=DMARC1; p=quarantine", "v=DMARC1; p=reject"]);
                if (domain == "_dmarc.jamula.com")
                    return new DnsQueryResult(
                        DnsLookupStatus.NoError,
                        ["v=DMARC1; p=reject; sp=invalid"]);
                return DefaultAuditDnsResponse(domain, recordType);
            });
        using (JsonDocument dupMalformedDoc = JsonDocument.Parse(duplicateAndMalformedDmarc.Output))
        {
            JsonElement root = dupMalformedDoc.RootElement;
            var dmarcFindings = root.GetProperty("findings")
                .EnumerateArray()
                .Where(f => f.GetProperty("checkId").GetString() == "dns-dmarc")
                .ToList();
            assert("Audit_DuplicateAndMalformedDmarcPoliciesReportDistinctWarnAdvisories",
                duplicateAndMalformedDmarc.ExitCode == 0
                && root.GetProperty("overallStatus").GetString() == "WARN"
                && dmarcFindings.Count == 2
                && dmarcFindings.All(f =>
                    f.GetProperty("status").GetString() == "WARN"
                    && f.GetProperty("severity").GetString() == "ADVISORY")
                && dmarcFindings[0].GetProperty("detail").GetString()!.Contains("multiple v=DMARC1 records: 2", StringComparison.Ordinal)
                && dmarcFindings[1].GetProperty("detail").GetString()!.Contains("malformed v=DMARC1 record", StringComparison.Ordinal));
        }

        assert("Audit_DmarcValidationEnforcesCaseSensitiveVersionOrderingDuplicatesAndSyntax",
            ReadinessAuditor.HasDmarcVersionTag("V = DMARC1 ; p=reject")
            && ReadinessAuditor.HasDmarcVersionTag("v=DMARC1")
            && !ReadinessAuditor.HasDmarcVersionTag("v=dmarc1; p=quarantine")
            && !ReadinessAuditor.HasDmarcVersionTag("p=reject; v=DMARC1")
            && !ReadinessAuditor.HasDmarcVersionTag(";v=DMARC1; p=reject")
            && ReadinessAuditor.IsDmarcRecord(
                "V=DMARC1; P=QUARANTINE; SP=REJECT; ADKIM=S; ASPF=S; PCT=0; RI=3600; FO=0:1:d:s; RF=afrf:af-rf; "
                + "RUA=mailto:dmarc@jamula.net!10m,http://dmarc.jamula.net/r!512; RUF=https://dmarc.jamula.net/f; x_ext_1=ok;")
            && !ReadinessAuditor.IsDmarcRecord("v=dmarc1; p=quarantine")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; pct=100; p=reject;")
            && !ReadinessAuditor.IsDmarcRecord("p=reject; v=DMARC1")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=invalid")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject;;")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1;; p=reject")
            && !ReadinessAuditor.IsDmarcRecord(";v=DMARC1; p=reject")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; badtag")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; =reject")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; 1p=reject")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; bad-name=1")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; x=\n")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; x=\u007f")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; sp=none; SP=quarantine")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; p=none")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; sp=invalid")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; adkim=x")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; aspf=x")
            && ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; pct=05")
            && ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; pct=005")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; pct=101")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; pct=0000")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; pct=abc")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; ri=-1")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; fo=x")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; fo=0:")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rf=:")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rf=-afrf")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rf=afrf-")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rf=af_rf")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rua=not-a-uri")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rua=ftp://jamula.net/r")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rua=mailto:@jamula.net")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rua=mailto:dmarc@jamula.net!")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rua=mailto:dmarc@jamula.net!m")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; rua=mailto:dmarc@jamula.net!abc")
            && !ReadinessAuditor.IsDmarcRecord("v=DMARC1; p=reject; ruf=bad"));

        var missingDmarcText = await RunAuditScenarioAsync(
            jsonOutput: false,
            dnsFactory: (domain, recordType) => domain.StartsWith("_dmarc.", StringComparison.Ordinal)
                ? new DnsQueryResult(DnsLookupStatus.NxDomain, [])
                : DefaultAuditDnsResponse(domain, recordType));
        assert("Audit_MissingDmarcTextModeFormatsWarnAdvisory",
            missingDmarcText.ExitCode == 0
            && missingDmarcText.Output.Contains("[WARN] [ADVISORY] dns-dmarc (_dmarc.jamula.net):", StringComparison.Ordinal)
            && missingDmarcText.Output.Contains("status=WARN", StringComparison.Ordinal));

        var divergedRevision = await RunAuditScenarioAsync(
            jsonOutput: false,
            httpFactory: uri => uri.Host == "www.jamula.com" && uri.AbsolutePath == "/release.json"
                ? TypedResponse(
                    HttpStatusCode.OK,
                    $"{{\"version\":\"0.1.0\",\"revision\":\"{AlternateRevision}\"}}",
                    "application/json")
                : DefaultAuditHttpResponse(uri));
        assert("Audit_DivergedReleaseRevisionExits11",
            divergedRevision.ExitCode == 11
            && divergedRevision.Output.Contains("::error::[FAIL] [ERROR] release-convergence", StringComparison.Ordinal)
            && divergedRevision.Output.Contains("release=diverged", StringComparison.Ordinal));

        var allReleaseOriginsFailed = await RunAuditScenarioAsync(
            jsonOutput: true,
            httpFactory: uri => uri.AbsolutePath == "/release.json"
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : DefaultAuditHttpResponse(uri));
        using (JsonDocument failDoc = JsonDocument.Parse(allReleaseOriginsFailed.Output))
        {
            JsonElement root = failDoc.RootElement;
            assert("Audit_AllReleaseOriginsFailingReportsEmptyObservedSummary",
                allReleaseOriginsFailed.ExitCode == 11
                && root.GetProperty("overallStatus").GetString() == "FAIL"
                && !root.GetProperty("convergedRelease").GetProperty("converged").GetBoolean()
                && root.GetProperty("convergedRelease").GetProperty("version").ValueKind == JsonValueKind.Null
                && allReleaseOriginsFailed.Output.Contains("no origins returned a valid /release.json payload", StringComparison.Ordinal));
        }

        var releaseContentTypeMissing = await RunAuditScenarioAsync(
            jsonOutput: false,
            httpFactory: uri =>
            {
                if (uri.Host == "jamula.net" && uri.AbsolutePath == "/release.json")
                    return TypedResponse(HttpStatusCode.OK, ValidReleaseJson, mediaType: null);
                if (uri.Host == "www.jamula.net" && uri.AbsolutePath == "/release.json")
                    return TypedResponse(HttpStatusCode.OK, ValidReleaseJson, "application/notjson");
                if (uri.Host == "jamula.com" && uri.AbsolutePath == "/release.json")
                    throw new TaskCanceledException("release timeout");
                if (uri.Host == "www.jamula.com" && uri.AbsolutePath == "/release.json")
                    throw new HttpRequestException("release tls error");
                return DefaultAuditHttpResponse(uri);
            });
        assert("Audit_ReleaseContentTypeTimeoutAndHttpExceptionHandled",
            releaseContentTypeMissing.ExitCode == 11
            && releaseContentTypeMissing.Output.Contains("unexpected content-type '(absent)'", StringComparison.Ordinal)
            && releaseContentTypeMissing.Output.Contains("unexpected content-type 'application/notjson'", StringComparison.Ordinal)
            && releaseContentTypeMissing.Output.Contains("request timed out", StringComparison.Ordinal)
            && releaseContentTypeMissing.Output.Contains("request failed", StringComparison.Ordinal));

        assert("Audit_TryParseReleasePayloadRejectsInvalidShapes",
            ReadinessAuditor.TryParseReleasePayload("{bad").Error!.Contains("malformed JSON", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("[]").Error!.Contains("JSON object", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{}").Error!.Contains("version", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":1}").Error!.Contains("version", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"01.1.0\",\"revision\":\"" + ValidReleaseRevision + "\"}").Error!.Contains("version", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"0.\\u0661.0\",\"revision\":\"" + ValidReleaseRevision + "\"}").Error!.Contains("version", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"0.1.0\\n\",\"revision\":\"" + ValidReleaseRevision + "\"}").Error!.Contains("version", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"0.1.0\"}").Error!.Contains("revision", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"0.1.0\",\"revision\":123}").Error!.Contains("revision", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"0.1.0\",\"revision\":\"" + ValidReleaseRevision + "\\n\"}").Error!.Contains("revision", StringComparison.Ordinal)
            && ReadinessAuditor.TryParseReleasePayload("{\"version\":\"0.1.0\",\"revision\":\"ABCDEF\"}").Error!.Contains("revision", StringComparison.Ordinal));

        var coreRouteFailures = await RunAuditScenarioAsync(
            jsonOutput: false,
            httpFactory: uri => uri.AbsolutePath switch
            {
                "/robots.txt" => TypedResponse(HttpStatusCode.NotFound, "missing", "text/plain"),
                "/sitemap-index.xml" => TypedResponse(HttpStatusCode.OK, ValidSitemapXml, mediaType: null),
                "/llms.txt" => TypedResponse(HttpStatusCode.OK, "# Jamula only", "text/plain"),
                "/tech/" => TypedResponse(HttpStatusCode.OK, "<html><body>Technical notes /llms.txt</body></html>", "text/html"),
                _ => DefaultAuditHttpResponse(uri)
            });
        assert("Audit_CoreRouteFailuresExit12",
            coreRouteFailures.ExitCode == 12
            && coreRouteFailures.Output.Contains("route-robots-txt (https://jamula.net/robots.txt): returned HTTP 404", StringComparison.Ordinal)
            && coreRouteFailures.Output.Contains("route-sitemap-index (https://jamula.net/sitemap-index.xml): unexpected content-type '(absent)'", StringComparison.Ordinal)
            && coreRouteFailures.Output.Contains("route-llms-txt (https://jamula.net/llms.txt): missing expected content marker", StringComparison.Ordinal)
            && coreRouteFailures.Output.Contains("route-tech-index (https://jamula.net/tech/): expected canonical 'https://jamula.net/tech/', got 'Absent'", StringComparison.Ordinal));

        var coreRouteExceptionsAndWrongCanonical = await RunAuditScenarioAsync(
            jsonOutput: false,
            httpFactory: uri => uri.AbsolutePath switch
            {
                "/robots.txt" => throw new TaskCanceledException("robots timeout"),
                "/sitemap-index.xml" => throw new HttpRequestException("sitemap socket error"),
                "/llms.txt" => TypedResponse(HttpStatusCode.OK, ValidLlmsTxt, "text/html"),
                "/tech/" => TypedResponse(
                    HttpStatusCode.OK,
                    ValidTechHtml.Replace("https://jamula.net/tech/", "https://www.jamula.net/tech/", StringComparison.Ordinal),
                    "text/html"),
                _ => DefaultAuditHttpResponse(uri)
            });
        assert("Audit_CoreRouteExceptionsContentTypeAndCanonicalMismatchHandled",
            coreRouteExceptionsAndWrongCanonical.ExitCode == 12
            && coreRouteExceptionsAndWrongCanonical.Output.Contains("robots timeout", StringComparison.Ordinal)
            && coreRouteExceptionsAndWrongCanonical.Output.Contains("sitemap socket error", StringComparison.Ordinal)
            && coreRouteExceptionsAndWrongCanonical.Output.Contains("unexpected content-type 'text/html'", StringComparison.Ordinal)
            && coreRouteExceptionsAndWrongCanonical.Output.Contains("got 'https://www.jamula.net/tech/'", StringComparison.Ordinal));

        var dnsFailures = await RunAuditScenarioAsync(
            jsonOutput: false,
            dnsFactory: (domain, recordType) => (domain, recordType) switch
            {
                ("jamula.net", DnsRecordType.Mx) => new DnsQueryResult(DnsLookupStatus.NoError, ["0 ."]),
                ("jamula.net", DnsRecordType.Txt) => new DnsQueryResult(
                    DnsLookupStatus.NoError,
                    ["v=spf2 invalid", "google-site-verification="]),
                ("_dmarc.jamula.net", DnsRecordType.Txt) => new DnsQueryResult(DnsLookupStatus.Error, [], null),
                ("jamula.com", DnsRecordType.Mx) => new DnsQueryResult(DnsLookupStatus.Error, [], null),
                ("jamula.com", DnsRecordType.Txt) => new DnsQueryResult(DnsLookupStatus.Error, [], null),
                ("_dmarc.jamula.com", DnsRecordType.Txt) => new DnsQueryResult(DnsLookupStatus.Error, [], "dmarc timeout"),
                _ => DefaultAuditDnsResponse(domain, recordType)
            });
        assert("Audit_DnsRequiredRecordAndLookupErrorsExit13",
            dnsFailures.ExitCode == 13
            && dnsFailures.Output.Contains("dns-mx (jamula.net): no active MX record found", StringComparison.Ordinal)
            && dnsFailures.Output.Contains("dns-spf (jamula.net): missing v=spf1 TXT record.", StringComparison.Ordinal)
            && dnsFailures.Output.Contains("dns-google-site-verification (jamula.net): missing google-site-verification TXT record.", StringComparison.Ordinal)
            && dnsFailures.Output.Contains("dns-dmarc (_dmarc.jamula.net): DMARC TXT query error: lookup failed", StringComparison.Ordinal)
            && dnsFailures.Output.Contains("dns-mx (jamula.com): MX query error: lookup failed", StringComparison.Ordinal)
            && dnsFailures.Output.Contains("dns-spf (jamula.com): TXT query error: lookup failed", StringComparison.Ordinal)
            && dnsFailures.Output.Contains("dns-dmarc (_dmarc.jamula.com): DMARC TXT query error: dmarc timeout", StringComparison.Ordinal));

        var releaseBadCharset = await RunAuditScenarioAsync(
            jsonOutput: true,
            httpFactory: uri => uri.Host == "jamula.net" && uri.AbsolutePath == "/release.json"
                ? CharsetResponse(HttpStatusCode.OK, ValidReleaseJson, "application/json", "invalid-charset")
                : uri.Host == "www.jamula.net" && uri.AbsolutePath == "/release.json"
                    ? TypedResponse(HttpStatusCode.OK, "{bad", "application/json")
                    : DefaultAuditHttpResponse(uri));
        using (JsonDocument releaseCharsetDoc = JsonDocument.Parse(releaseBadCharset.Output))
        {
            JsonElement root = releaseCharsetDoc.RootElement;
            assert("Audit_UnsupportedReleaseCharsetExits11AndEmitsJsonReport",
                releaseBadCharset.ExitCode == 11
                && root.GetProperty("overallStatus").GetString() == "FAIL"
                && root.GetProperty("exitCode").GetInt32() == 11
                && root.GetProperty("findings").GetArrayLength() == 17
                && releaseBadCharset.Output.Contains("response decoding failed", StringComparison.Ordinal));
        }

        var routeBadCharset = await RunAuditScenarioAsync(
            jsonOutput: true,
            httpFactory: uri => uri.AbsolutePath == "/robots.txt"
                ? CharsetResponse(HttpStatusCode.OK, ValidRobotsTxt, "text/plain", "invalid-charset")
                : DefaultAuditHttpResponse(uri));
        using (JsonDocument routeCharsetDoc = JsonDocument.Parse(routeBadCharset.Output))
        {
            JsonElement root = routeCharsetDoc.RootElement;
            assert("Audit_UnsupportedCoreRouteCharsetExits12AndEmitsJsonReport",
                routeBadCharset.ExitCode == 12
                && root.GetProperty("overallStatus").GetString() == "FAIL"
                && root.GetProperty("exitCode").GetInt32() == 12
                && root.GetProperty("findings").GetArrayLength() == 17
                && routeBadCharset.Output.Contains("response decoding failed", StringComparison.Ordinal));
        }

        var duplicateSpf = await RunAuditScenarioAsync(
            jsonOutput: false,
            dnsFactory: (domain, recordType) => domain == "jamula.net" && recordType == DnsRecordType.Txt
                ? new DnsQueryResult(
                    DnsLookupStatus.NoError,
                    [
                        "v=spf1 include:spf.protection.outlook.com -all",
                        "v=spf1 include:_spf.google.com -all",
                        "google-site-verification=verified-token-123"
                    ])
                : DefaultAuditDnsResponse(domain, recordType));
        assert("Audit_DuplicateSpfRecordsExit13",
            duplicateSpf.ExitCode == 13
            && duplicateSpf.Output.Contains(
                "dns-spf (jamula.net): multiple v=spf1 TXT records (2 found; RFC 7208 permerror).",
                StringComparison.Ordinal));

        var mxExplicitDiag = await RunAuditScenarioAsync(
            jsonOutput: false,
            dnsFactory: (domain, recordType) => domain == "jamula.net" && recordType == DnsRecordType.Mx
                ? new DnsQueryResult(DnsLookupStatus.Error, [], "servfail")
                : domain == "jamula.net" && recordType == DnsRecordType.Txt
                    ? new DnsQueryResult(DnsLookupStatus.Error, [], "txt servfail")
                    : DefaultAuditDnsResponse(domain, recordType));
        assert("Audit_DnsExplicitErrorDiagnosticsIncluded",
            mxExplicitDiag.ExitCode == 13
            && mxExplicitDiag.Output.Contains("MX query error: servfail", StringComparison.Ordinal)
            && mxExplicitDiag.Output.Contains("TXT query error: txt servfail", StringComparison.Ordinal));

        using var canceledReleaseCts = new CancellationTokenSource();
        canceledReleaseCts.Cancel();
        bool releaseCanceled = false;
        try
        {
            using var sink = new StringWriter();
            await ReadinessAuditor.RunAsync(
                false,
                canceledReleaseCts.Token,
                () => new ScenarioHttpMessageHandler((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct)),
                (_, _, _) => Task.FromResult(new DnsQueryResult(DnsLookupStatus.NoError, [])),
                sink);
        }
        catch (OperationCanceledException)
        {
            releaseCanceled = true;
        }
        assert("Audit_CanceledReleaseRequestPropagates", releaseCanceled);

        using var canceledRouteCts = new CancellationTokenSource();
        bool routeCanceled = false;
        try
        {
            using var sink = new StringWriter();
            await ReadinessAuditor.RunAsync(
                false,
                canceledRouteCts.Token,
                () => new ScenarioHttpMessageHandler((req, ct) =>
                {
                    if (req.RequestUri!.AbsolutePath == "/robots.txt")
                    {
                        canceledRouteCts.Cancel();
                        return Task.FromCanceled<HttpResponseMessage>(ct);
                    }
                    return Task.FromResult(DefaultAuditHttpResponse(req.RequestUri));
                }),
                (_, _, _) => Task.FromResult(new DnsQueryResult(DnsLookupStatus.NoError, [])),
                sink);
        }
        catch (OperationCanceledException)
        {
            routeCanceled = true;
        }
        assert("Audit_CanceledCoreRouteRequestPropagates", routeCanceled);
    }

    private static async Task RunDnsWireTestsAsync(Action<string, bool> assert)
    {
        IReadOnlyList<IPAddress> ipv4Servers = DnsWireClient.SelectDnsServers(
        [
            (false, [IPAddress.Parse("9.9.9.9")]),
            (true, [IPAddress.Any, IPAddress.Broadcast, IPAddress.Parse("127.0.0.53"), IPAddress.Parse("8.8.4.4"), IPAddress.Parse("127.0.0.53")])
        ]);
        assert("DnsWire_PreservesOrderedConfiguredIpv4Resolvers",
            ipv4Servers.SequenceEqual([IPAddress.Parse("127.0.0.53"), IPAddress.Parse("8.8.4.4")]));

        IReadOnlyList<IPAddress> ipv6Servers = DnsWireClient.SelectDnsServers(
        [
            (true, [
                IPAddress.IPv6Any,
                IPAddress.Parse("fe80::1"),
                IPAddress.Parse("fec0::1"),
                IPAddress.IPv6Loopback,
                IPAddress.Parse("fe80::1%2")
            ])
        ]);
        assert("DnsWire_PreservesConfiguredIpv6LoopbackAndScopedLinkLocal",
            ipv6Servers.Count == 2
            && ipv6Servers[0].Equals(IPAddress.IPv6Loopback)
            && ipv6Servers[1].ScopeId == 2);

        IReadOnlyList<IPAddress> fallbackServers = DnsWireClient.SelectDnsServers(
            [(true, [IPAddress.Any, IPAddress.Broadcast, IPAddress.IPv6Any, IPAddress.Parse("fe80::1")])]);
        assert("DnsWire_FallsBackToCloudflareResolver",
            fallbackServers.SequenceEqual([IPAddress.Parse("1.1.1.1")]));

        const ushort txId = 0x1234;
        byte[] txtQuery = DnsWireClient.BuildQuery(txId, "jamula.net.", DnsRecordType.Txt);
        assert("DnsWire_BuildQueryEncodesHeaderQuestionAndEdns0",
            txtQuery.Length > 27
            && BinaryPrimitives.ReadUInt16BigEndian(txtQuery.AsSpan(0, 2)) == txId
            && BinaryPrimitives.ReadUInt16BigEndian(txtQuery.AsSpan(4, 2)) == 1
            && BinaryPrimitives.ReadUInt16BigEndian(txtQuery.AsSpan(10, 2)) == 1);

        byte[] txtResponse = BuildTxtResponsePacket(txId, "jamula.net", ["v=spf1 ", "include:spf.protection.outlook.com -all"]);
        DnsQueryResult parsedTxt = DnsWireClient.ParseResponse(txtResponse, txId, "JAMULA.NET.", DnsRecordType.Txt);
        assert("DnsWire_ParseResponseConcatenatesMultiSegmentTxtAndSkipsOtherTypes",
            parsedTxt.Status == DnsLookupStatus.NoError
            && parsedTxt.Records.Count == 1
            && parsedTxt.Records[0] == "v=spf1 include:spf.protection.outlook.com -all");

        byte[] mxResponse = BuildCompressedMxResponsePacket(txId);
        DnsQueryResult parsedMx = DnsWireClient.ParseResponse(mxResponse, txId, "jamula.net", DnsRecordType.Mx);
        assert("DnsWire_ParseResponseReadsCompressedMxExchange",
            parsedMx.Status == DnsLookupStatus.NoError
            && parsedMx.Records.Count == 1
            && parsedMx.Records[0] == "10 mail.jamula.net");

        byte[] spaceOnlyMxResponse = BuildOwnedMxResponsePacket(
            txId,
            "jamula.net",
            "jamula.net",
            0,
            " ");
        byte[] underscoredMxResponse = BuildOwnedMxResponsePacket(
            txId,
            "jamula.net",
            "jamula.net",
            0,
            "mail_box.jamula.net");
        byte[] hyphenMxResponse = BuildOwnedMxResponsePacket(
            txId,
            "jamula.net",
            "jamula.net",
            0,
            "-mail.jamula.net");
        DnsQueryResult parsedSpaceOnlyMx = DnsWireClient.ParseResponse(
            spaceOnlyMxResponse,
            txId,
            "jamula.net",
            DnsRecordType.Mx);
        DnsQueryResult parsedUnderscoredMx = DnsWireClient.ParseResponse(
            underscoredMxResponse,
            txId,
            "jamula.net",
            DnsRecordType.Mx);
        DnsQueryResult parsedHyphenMx = DnsWireClient.ParseResponse(
            hyphenMxResponse,
            txId,
            "jamula.net",
            DnsRecordType.Mx);
        var invalidMxAudit = await RunAuditScenarioAsync(
            jsonOutput: false,
            dnsFactory: (domain, recordType) => domain == "jamula.net" && recordType == DnsRecordType.Mx
                ? new DnsQueryResult(
                    DnsLookupStatus.NoError,
                    [
                        parsedSpaceOnlyMx.Records[0],
                        parsedUnderscoredMx.Records[0],
                        parsedHyphenMx.Records[0]
                    ])
                : DefaultAuditDnsResponse(domain, recordType));
        assert("DnsWire_InvalidMxExchangesDoNotPassReadinessAudit",
            parsedSpaceOnlyMx.Records.SequenceEqual(["0 \\032"])
            && parsedUnderscoredMx.Records.SequenceEqual(["0 mail_box.jamula.net"])
            && parsedHyphenMx.Records.SequenceEqual(["0 -mail.jamula.net"])
            && invalidMxAudit.ExitCode == 13
            && invalidMxAudit.Output.Contains(
                "dns-mx (jamula.net): no active MX record found",
                StringComparison.Ordinal));

        byte[] wrongOwnerTxtResponse = BuildOwnedTxtResponsePacket(
            txId,
            "jamula.net",
            "other.example",
            ["v=DMARC1; p=reject"]);
        DnsQueryResult parsedWrongOwnerTxt = DnsWireClient.ParseResponse(
            wrongOwnerTxtResponse,
            txId,
            "jamula.net",
            DnsRecordType.Txt);
        byte[] wrongOwnerMxResponse = BuildOwnedMxResponsePacket(
            txId,
            "jamula.net",
            "other.example",
            10,
            "mail.other.example");
        DnsQueryResult parsedWrongOwnerMx = DnsWireClient.ParseResponse(
            wrongOwnerMxResponse,
            txId,
            "jamula.net",
            DnsRecordType.Mx);
        byte[] leadingSpaceOwnerTxtResponse = BuildOwnedTxtResponsePacket(
            txId,
            "jamula.net",
            " jamula.net",
            ["v=DMARC1; p=reject"]);
        DnsQueryResult parsedLeadingSpaceOwnerTxt = DnsWireClient.ParseResponse(
            leadingSpaceOwnerTxtResponse,
            txId,
            "jamula.net",
            DnsRecordType.Txt);
        byte[] trailingSpaceOwnerTxtResponse = BuildOwnedTxtResponsePacket(
            txId,
            "jamula.net",
            "jamula.net ",
            ["v=DMARC1; p=reject"]);
        DnsQueryResult parsedTrailingSpaceOwnerTxt = DnsWireClient.ParseResponse(
            trailingSpaceOwnerTxtResponse,
            txId,
            "jamula.net",
            DnsRecordType.Txt);
        assert("DnsWire_ParseResponseIgnoresWrongOwnerTxtAndMxAnswers",
            parsedWrongOwnerTxt.Status == DnsLookupStatus.NoError
            && parsedWrongOwnerTxt.Records.Count == 0
            && parsedWrongOwnerMx.Status == DnsLookupStatus.NoError
            && parsedWrongOwnerMx.Records.Count == 0
            && parsedLeadingSpaceOwnerTxt.Status == DnsLookupStatus.NoError
            && parsedLeadingSpaceOwnerTxt.Records.Count == 0
            && parsedTrailingSpaceOwnerTxt.Status == DnsLookupStatus.NoError
            && parsedTrailingSpaceOwnerTxt.Records.Count == 0);

        byte[] cnameTxtResponse = BuildCnameTxtResponsePacket(
            txId,
            "_dmarc.jamula.net",
            "_dmarc.mail.jamula.net",
            ["v=DMARC1; p=reject"]);
        DnsQueryResult parsedCnameTxt = DnsWireClient.ParseResponse(
            cnameTxtResponse,
            txId,
            "_dmarc.jamula.net",
            DnsRecordType.Txt);
        assert("DnsWire_ParseResponseAcceptsTxtAtValidatedCnameTarget",
            parsedCnameTxt.Status == DnsLookupStatus.NoError
            && parsedCnameTxt.Records.SequenceEqual(["v=DMARC1; p=reject"]));

        byte[] multiHopCnameTxtResponse = BuildCnameChainTxtResponsePacket(
            txId,
            "_dmarc.jamula.net",
            [
                ("_dmarc.jamula.net", "_dmarc.stage.jamula.net"),
                ("_dmarc.stage.jamula.net", "_dmarc.mail.jamula.net")
            ],
            [
                ("_dmarc.mail.jamula.net", "v=DMARC1; p=reject")
            ]);
        DnsQueryResult parsedMultiHopCnameTxt = DnsWireClient.ParseResponse(
            multiHopCnameTxtResponse,
            txId,
            "_dmarc.jamula.net",
            DnsRecordType.Txt);
        assert("DnsWire_ParseResponseAcceptsTxtOnlyAtAcyclicTerminalCnameOwner",
            parsedMultiHopCnameTxt.Status == DnsLookupStatus.NoError
            && parsedMultiHopCnameTxt.Records.SequenceEqual(["v=DMARC1; p=reject"]));

        byte[] cnameSourceTxtResponse = BuildCnameChainTxtResponsePacket(
            txId,
            "_dmarc.jamula.net",
            [
                ("_dmarc.jamula.net", "_dmarc.mail.jamula.net")
            ],
            [
                ("_dmarc.jamula.net", "v=DMARC1; p=none"),
                ("_dmarc.mail.jamula.net", "v=DMARC1; p=reject")
            ]);
        byte[] branchedCnameTxtResponse = BuildCnameChainTxtResponsePacket(
            txId,
            "_dmarc.jamula.net",
            [
                ("_dmarc.jamula.net", "_dmarc.a.jamula.net"),
                ("_dmarc.jamula.net", "_dmarc.b.jamula.net")
            ],
            [
                ("_dmarc.a.jamula.net", "v=DMARC1; p=reject")
            ]);
        byte[] cyclicCnameTxtResponse = BuildCnameChainTxtResponsePacket(
            txId,
            "_dmarc.jamula.net",
            [
                ("_dmarc.jamula.net", "_dmarc.stage.jamula.net"),
                ("_dmarc.stage.jamula.net", "_dmarc.jamula.net")
            ],
            [
                ("_dmarc.stage.jamula.net", "v=DMARC1; p=reject")
            ]);
        DnsQueryResult parsedCnameSourceTxt = DnsWireClient.ParseResponse(
            cnameSourceTxtResponse,
            txId,
            "_dmarc.jamula.net",
            DnsRecordType.Txt);
        DnsQueryResult parsedBranchedCnameTxt = DnsWireClient.ParseResponse(
            branchedCnameTxtResponse,
            txId,
            "_dmarc.jamula.net",
            DnsRecordType.Txt);
        DnsQueryResult parsedCyclicCnameTxt = DnsWireClient.ParseResponse(
            cyclicCnameTxtResponse,
            txId,
            "_dmarc.jamula.net",
            DnsRecordType.Txt);
        assert("DnsWire_ParseResponseRejectsRequestedDataAtCnameSourcesBranchesAndCycles",
            parsedCnameSourceTxt.Status == DnsLookupStatus.Error
            && parsedCnameSourceTxt.Diagnostic!.Contains("CNAME source owner", StringComparison.Ordinal)
            && parsedBranchedCnameTxt.Status == DnsLookupStatus.Error
            && parsedBranchedCnameTxt.Diagnostic!.Contains("branches", StringComparison.Ordinal)
            && parsedCyclicCnameTxt.Status == DnsLookupStatus.Error
            && parsedCyclicCnameTxt.Diagnostic!.Contains("cyclic", StringComparison.Ordinal));

        byte[] nullMxPacket =
        [
            .. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 15, 1, anCount: 1),
            0xC0, 12, 0, 15, 0, 1, 0, 0, 0, 60, 0, 3, 0, 0, 0
        ];
        DnsQueryResult parsedNullMx = DnsWireClient.ParseResponse(nullMxPacket, txId, "jamula.net", DnsRecordType.Mx);
        var nullMxAudit = await RunAuditScenarioAsync(
            jsonOutput: false,
            dnsFactory: (domain, recordType) => domain == "jamula.net" && recordType == DnsRecordType.Mx
                ? parsedNullMx
                : domain == "jamula.com" && recordType == DnsRecordType.Mx
                    ? new DnsQueryResult(DnsLookupStatus.NoError, ["0 "])
                    : DefaultAuditDnsResponse(domain, recordType));
        assert("DnsWire_NullMxWirePacketPreservesRootAndAuditorRejectsIt",
            parsedNullMx.Status == DnsLookupStatus.NoError
            && parsedNullMx.Records.SequenceEqual(["0 ."])
            && nullMxAudit.ExitCode == 13
            && nullMxAudit.Output.Contains("dns-mx (jamula.net): no active MX record found", StringComparison.Ordinal)
            && nullMxAudit.Output.Contains("dns-mx (jamula.com): no active MX record found", StringComparison.Ordinal));

        byte[] nxPacket = BuildQuestionResponseHeader(txId, flagsHi: 0x81, flagsLo: 0x83, "jamula.net", 16, 1, anCount: 0);
        assert("DnsWire_ParseResponseMapsNxDomain",
            DnsWireClient.ParseResponse(nxPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.NxDomain);

        byte[] servFailPacket = BuildQuestionResponseHeader(txId, flagsHi: 0x81, flagsLo: 0x82, "jamula.net", 16, 1, anCount: 0);
        assert("DnsWire_ParseResponseMapsNonZeroRcodeToError",
            DnsWireClient.ParseResponse(servFailPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error);

        byte[] tcPacket = BuildQuestionResponseHeader(txId, flagsHi: 0x83, flagsLo: 0x80, "jamula.net", 16, 1, anCount: 0);
        assert("DnsWire_ParseResponseRejectsInvalidHeaders",
            DnsWireClient.ParseResponse([1, 2, 3], txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(nxPacket, 0x9999, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(BuildHeaderOnlyResponse(txId, 0x01, 0x00, 0, 0), txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(tcPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error);

        byte[] noQuestionNx = BuildHeaderOnlyResponse(txId, 0x81, 0x83, qdCount: 0, anCount: 0);
        byte[] twoQuestionsPacket =
        [
            .. BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 2, anCount: 0),
            3, (byte)'n', (byte)'e', (byte)'t', 0, 0, 16, 0, 1,
            3, (byte)'n', (byte)'e', (byte)'t', 0, 0, 16, 0, 1
        ];
        byte[] wrongQNamePositive = BuildTxtResponsePacket(txId, "other.example", ["v=spf1 -all"]);
        byte[] wrongQNameNx = BuildQuestionResponseHeader(txId, 0x81, 0x83, "other.example", 16, 1, anCount: 0);
        byte[] wrongQTypePositive = BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 15, 1, anCount: 0);
        byte[] wrongQTypeNx = BuildQuestionResponseHeader(txId, 0x81, 0x83, "jamula.net", 15, 1, anCount: 0);
        byte[] wrongQClassPositive = BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 16, 3, anCount: 0);
        byte[] wrongQClassNx = BuildQuestionResponseHeader(txId, 0x81, 0x83, "jamula.net", 16, 3, anCount: 0);
        assert("DnsWire_ParseResponseValidatesQuestionBeforePositiveOrNegativeReplies",
            DnsWireClient.ParseResponse(noQuestionNx, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question count mismatch."
            && DnsWireClient.ParseResponse(twoQuestionsPacket, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question count mismatch."
            && DnsWireClient.ParseResponse(wrongQNamePositive, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question mismatch."
            && DnsWireClient.ParseResponse(wrongQNameNx, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question mismatch."
            && DnsWireClient.ParseResponse(wrongQTypePositive, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question mismatch."
            && DnsWireClient.ParseResponse(wrongQTypeNx, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question mismatch."
            && DnsWireClient.ParseResponse(wrongQClassPositive, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question mismatch."
            && DnsWireClient.ParseResponse(wrongQClassNx, txId, "jamula.net", DnsRecordType.Txt).Diagnostic == "DNS question mismatch.");

        byte[] truncatedQuestion = BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 1, anCount: 0);
        byte[] questionMissingQType = [.. BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 1, anCount: 0), 3, (byte)'n', (byte)'e', (byte)'t', 0, 0, 1];
        byte[] truncatedAnswerHeader = [.. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 16, 1, anCount: 1), 0, 0, 16];
        byte[] badAnswerOwnerPacket = [.. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 16, 1, anCount: 1), 0x40];
        byte[] answerExceedsLength =
        [
            .. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 16, 1, anCount: 1),
            0, 0, 16, 0, 1, 0, 0, 0, 60, 0, 10, 1, (byte)'a'
        ];
        byte[] badTxtSegment =
        [
            .. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 16, 1, anCount: 1),
            0, 0, 16, 0, 1, 0, 0, 0, 60, 0, 2, 5, (byte)'a'
        ];
        byte[] shortMxRdata =
        [
            .. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 15, 1, anCount: 1),
            0, 0, 15, 0, 1, 0, 0, 0, 60, 0, 2, 0, 10
        ];
        byte[] trailingMxRdata =
        [
            .. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 15, 1, anCount: 1),
            0, 0, 15, 0, 1, 0, 0, 0, 60, 0, 5, 0, 10, 0, 99, 99
        ];
        byte[] loopPointerPacket =
        [
            .. BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 1, anCount: 0),
            0xC0, 12, 0, 16, 0, 1
        ];
        byte[] danglingPointerPacket =
        [
            .. BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 1, anCount: 0),
            0xC0
        ];
        byte[] reservedLabelFlagsPacket =
        [
            .. BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 1, anCount: 0),
            0x40, 0, 16, 0, 1
        ];
        byte[] overlongLabelPacket =
        [
            .. BuildHeaderOnlyResponse(txId, 0x81, 0x80, qdCount: 1, anCount: 0),
            20, (byte)'a', 0, 16, 0, 1
        ];
        byte[] badMxNamePacket =
        [
            .. BuildQuestionResponseHeader(txId, 0x81, 0x80, "jamula.net", 15, 1, anCount: 1),
            0, 0, 15, 0, 1, 0, 0, 0, 60, 0, 4, 0, 10, 0x40, 0
        ];

        assert("DnsWire_ParseResponseRejectsMalformedSectionsAndPointers",
            DnsWireClient.ParseResponse(truncatedQuestion, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(questionMissingQType, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(truncatedAnswerHeader, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(badAnswerOwnerPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(answerExceedsLength, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(badTxtSegment, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(shortMxRdata, txId, "jamula.net", DnsRecordType.Mx).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(trailingMxRdata, txId, "jamula.net", DnsRecordType.Mx).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(badMxNamePacket, txId, "jamula.net", DnsRecordType.Mx).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(loopPointerPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(danglingPointerPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(reservedLabelFlagsPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error
            && DnsWireClient.ParseResponse(overlongLabelPacket, txId, "jamula.net", DnsRecordType.Txt).Status == DnsLookupStatus.Error);

        DnsQueryResult transportOk = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            (_, _) => Task.FromResult(txtResponse),
            (_, _) => Task.FromException<byte[]>(new InvalidOperationException("TCP should not run")),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult transportTruncatedTcpRetry = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            (_, _) => Task.FromResult(tcPacket),
            async (query, token) =>
            {
                using var outbound = new MemoryStream();
                byte[] framedReply = [(byte)(txtResponse.Length >> 8), (byte)txtResponse.Length, .. txtResponse];
                using var inbound = new MemoryStream(framedReply);
                byte[] decoded = await DnsWireClient.ExchangeTcpFrameAsync(outbound, inbound, query, token);
                return outbound.Length == query.Length + 2 ? decoded : [];
            },
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult transportUdpQuestionMismatch = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            (_, _) => Task.FromResult(wrongQNamePositive),
            (_, _) => Task.FromException<byte[]>(new InvalidOperationException("TCP should not run")),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult transportTcpQuestionMismatch = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            (_, _) => Task.FromResult(tcPacket),
            (_, _) => Task.FromResult(wrongQNameNx),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult transportSocketErr = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            (_, _) => Task.FromException<byte[]>(new SocketException((int)SocketError.TimedOut)),
            (_, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult transportIoErr = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            (_, _) => Task.FromException<byte[]>(new IOException("broken pipe")),
            (_, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult transportTimeoutErr = await DnsWireClient.QueryWithTransportAsync(
            "jamula.net",
            DnsRecordType.Txt,
            txId,
            async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return [];
            },
            (_, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromMilliseconds(20),
            CancellationToken.None);

        using var dnsCancelCts = new CancellationTokenSource();
        dnsCancelCts.Cancel();
        bool dnsCanceled = false;
        try
        {
            await DnsWireClient.QueryWithTransportAsync(
                "jamula.net",
                DnsRecordType.Txt,
                txId,
                (_, ct) => Task.FromCanceled<byte[]>(ct),
                (_, _) => Task.FromResult(Array.Empty<byte>()),
                TimeSpan.FromSeconds(2),
                dnsCancelCts.Token);
        }
        catch (OperationCanceledException)
        {
            dnsCanceled = true;
        }

        assert("DnsWire_QueryWithTransportHandlesSuccessTcpRetryPerQueryTimeoutErrorsAndGlobalCancellation",
            transportOk.Status == DnsLookupStatus.NoError
            && transportTruncatedTcpRetry.Status == DnsLookupStatus.NoError
            && transportTruncatedTcpRetry.Records.SequenceEqual(["v=spf1 include:spf.protection.outlook.com -all"])
            && transportUdpQuestionMismatch.Status == DnsLookupStatus.Error
            && transportUdpQuestionMismatch.Diagnostic == "DNS question mismatch."
            && transportTcpQuestionMismatch.Status == DnsLookupStatus.Error
            && transportTcpQuestionMismatch.Diagnostic == "DNS question mismatch."
            && transportSocketErr.Status == DnsLookupStatus.Error
            && transportIoErr.Status == DnsLookupStatus.Error
            && transportTimeoutErr.Status == DnsLookupStatus.Error
            && transportTimeoutErr.Diagnostic == "DNS query timed out."
            && dnsCanceled);

        ushort[] generatedIds = Enumerable.Range(0, 32).Select(_ => DnsWireClient.CreateQueryId()).ToArray();
        assert("DnsWire_CreateQueryIdGeneratesUnpredictableNonSequentialIds",
            generatedIds.Distinct().Count() > 1
            && !Enumerable.Range(0, generatedIds.Length)
                .All(i => generatedIds[i] == unchecked((ushort)(generatedIds[0] + i))));

        var attemptedServers = new List<IPAddress>();
        DnsQueryResult failoverOk = await DnsWireClient.QueryAcrossServersAsync(
            "jamula.net",
            DnsRecordType.Txt,
            [IPAddress.Parse("127.0.0.53"), IPAddress.Parse("8.8.4.4")],
            (ep, query, _) =>
            {
                attemptedServers.Add(ep.Address);
                if (ep.Address.Equals(IPAddress.Parse("127.0.0.53")))
                    return Task.FromException<byte[]>(new SocketException((int)SocketError.TimedOut));
                ushort dynamicId = BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(0, 2));
                return Task.FromResult(BuildTxtResponsePacket(dynamicId, "jamula.net", ["v=spf1 -all"]));
            },
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult allFail = await DnsWireClient.QueryAcrossServersAsync(
            "jamula.net",
            DnsRecordType.Txt,
            [IPAddress.Parse("127.0.0.53")],
            (_, _, _) => Task.FromException<byte[]>(new SocketException((int)SocketError.NetworkUnreachable)),
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        DnsQueryResult noServersResult = await DnsWireClient.QueryAcrossServersAsync(
            "jamula.net",
            DnsRecordType.Txt,
            [],
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromSeconds(2),
            CancellationToken.None);
        assert("DnsWire_QueryAcrossServersRetriesSecondaryOnPrimaryFailure",
            failoverOk.Status == DnsLookupStatus.NoError
            && failoverOk.Records.SequenceEqual(["v=spf1 -all"])
            && attemptedServers.SequenceEqual([IPAddress.Parse("127.0.0.53"), IPAddress.Parse("8.8.4.4")])
            && allFail.Status == DnsLookupStatus.Error
            && noServersResult.Diagnostic == "No DNS resolvers available.");

        IPAddress[] fourResolvers =
        [
            IPAddress.Parse("192.0.2.1"),
            IPAddress.Parse("192.0.2.2"),
            IPAddress.Parse("192.0.2.3"),
            IPAddress.Parse("192.0.2.4")
        ];
        var silentDropAttempts = new List<IPAddress>();
        DnsQueryResult fourthResolverFailover = await DnsWireClient.QueryAcrossServersAsync(
            "jamula.net",
            DnsRecordType.Txt,
            fourResolvers,
            async (ep, query, token) =>
            {
                silentDropAttempts.Add(ep.Address);
                if (!ep.Address.Equals(fourResolvers[3]))
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return [];
                }
                ushort dynamicId = BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(0, 2));
                return BuildTxtResponsePacket(dynamicId, "jamula.net", ["v=spf1 -all"]);
            },
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromMilliseconds(400),
            CancellationToken.None);

        var totalBudgetWatch = Stopwatch.StartNew();
        DnsQueryResult fourSilentDropsTimeout = await DnsWireClient.QueryAcrossServersAsync(
            "jamula.net",
            DnsRecordType.Txt,
            fourResolvers,
            async (_, _, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return [];
            },
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromMilliseconds(240),
            CancellationToken.None);
        totalBudgetWatch.Stop();

        var budgetExhaustedAttempts = new List<IPAddress>();
        DnsQueryResult budgetExhaustedStop = await DnsWireClient.QueryAcrossServersAsync(
            "jamula.net",
            DnsRecordType.Txt,
            [IPAddress.Parse("192.0.2.10"), IPAddress.Parse("192.0.2.11")],
            async (ep, _, _) =>
            {
                budgetExhaustedAttempts.Add(ep.Address);
                await Task.Delay(TimeSpan.FromMilliseconds(40));
                throw new SocketException((int)SocketError.TimedOut);
            },
            (_, _, _) => Task.FromResult(Array.Empty<byte>()),
            TimeSpan.FromMilliseconds(10),
            CancellationToken.None);

        assert("DnsWire_QueryAcrossServersBoundsLookupBudgetAndReservesFailoverTime",
            fourthResolverFailover.Status == DnsLookupStatus.NoError
            && silentDropAttempts.SequenceEqual(fourResolvers)
            && fourSilentDropsTimeout.Status == DnsLookupStatus.Error
            && fourSilentDropsTimeout.Diagnostic == "DNS query timed out."
            && totalBudgetWatch.Elapsed < TimeSpan.FromMilliseconds(850)
            && budgetExhaustedStop.Status == DnsLookupStatus.Error
            && budgetExhaustedAttempts.Count == 1);
    }

    private static byte[] BuildQuestionResponseHeader(
        ushort id,
        byte flagsHi,
        byte flagsLo,
        string domain,
        ushort qType,
        ushort qClass,
        ushort anCount)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildHeaderOnlyResponse(id, flagsHi, flagsLo, qdCount: 1, anCount));
        WriteDnsName(ms, domain);
        WriteUInt16(ms, qType);
        WriteUInt16(ms, qClass);
        return ms.ToArray();
    }

    private static byte[] BuildHeaderOnlyResponse(
        ushort id,
        byte flagsHi,
        byte flagsLo,
        ushort qdCount,
        ushort anCount)
    {
        byte[] header = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0, 2), id);
        header[2] = flagsHi;
        header[3] = flagsLo;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4, 2), qdCount);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6, 2), anCount);
        return header;
    }

    private static byte[] BuildTxtResponsePacket(ushort id, string domain, string[] txtSegments)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildHeaderOnlyResponse(id, 0x81, 0x80, qdCount: 1, anCount: 3));
        WriteDnsName(ms, domain);
        WriteUInt16(ms, 16); // QTYPE TXT
        WriteUInt16(ms, 1);  // QCLASS IN

        // Answer 1: ignored A record (type 1, class IN)
        ms.Write([0xC0, 12]);
        WriteUInt16(ms, 1);
        WriteUInt16(ms, 1);
        WriteUInt32(ms, 60);
        WriteUInt16(ms, 4);
        ms.Write([20, 109, 133, 32]);

        // Answer 2: ignored non-IN class record (type 16, class CH=3)
        ms.Write([0xC0, 12]);
        WriteUInt16(ms, 16);
        WriteUInt16(ms, 3);
        WriteUInt32(ms, 60);
        WriteUInt16(ms, 2);
        ms.Write([1, (byte)'x']);

        // Answer 3: multi-segment TXT record
        using var rdata = new MemoryStream();
        foreach (byte[] utf8 in txtSegments.Select(Encoding.UTF8.GetBytes))
        {
            rdata.WriteByte((byte)utf8.Length);
            rdata.Write(utf8);
        }
        byte[] rdataBytes = rdata.ToArray();
        ms.Write([0xC0, 12]);
        WriteUInt16(ms, 16);
        WriteUInt16(ms, 1);
        WriteUInt32(ms, 300);
        WriteUInt16(ms, (ushort)rdataBytes.Length);
        ms.Write(rdataBytes);
        return ms.ToArray();
    }

    private static byte[] BuildCompressedMxResponsePacket(ushort id)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildHeaderOnlyResponse(id, 0x81, 0x80, qdCount: 1, anCount: 1));
        // Question at offset 12: jamula.net
        WriteDnsName(ms, "jamula.net");
        WriteUInt16(ms, 15);
        WriteUInt16(ms, 1);

        // Answer: compressed owner 0xC0 0x0C, MX pref 10, exchange "mail" + pointer to offset 12 ("jamula.net")
        ms.Write([0xC0, 12]);
        WriteUInt16(ms, 15);
        WriteUInt16(ms, 1);
        WriteUInt32(ms, 300);
        byte[] mxRdata = [0, 10, 4, (byte)'m', (byte)'a', (byte)'i', (byte)'l', 0xC0, 12];
        WriteUInt16(ms, (ushort)mxRdata.Length);
        ms.Write(mxRdata);
        return ms.ToArray();
    }

    private static byte[] BuildOwnedTxtResponsePacket(
        ushort id,
        string questionDomain,
        string answerOwner,
        string[] txtSegments)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildQuestionResponseHeader(
            id,
            0x81,
            0x80,
            questionDomain,
            16,
            1,
            anCount: 1));

        WriteDnsName(ms, answerOwner);
        WriteUInt16(ms, 16);
        WriteUInt16(ms, 1);
        WriteUInt32(ms, 300);
        using var rdata = new MemoryStream();
        foreach (byte[] utf8 in txtSegments.Select(Encoding.UTF8.GetBytes))
        {
            rdata.WriteByte((byte)utf8.Length);
            rdata.Write(utf8);
        }
        byte[] rdataBytes = rdata.ToArray();
        WriteUInt16(ms, (ushort)rdataBytes.Length);
        ms.Write(rdataBytes);
        return ms.ToArray();
    }

    private static byte[] BuildOwnedMxResponsePacket(
        ushort id,
        string questionDomain,
        string answerOwner,
        ushort preference,
        string exchange)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildQuestionResponseHeader(
            id,
            0x81,
            0x80,
            questionDomain,
            15,
            1,
            anCount: 1));

        WriteDnsName(ms, answerOwner);
        WriteUInt16(ms, 15);
        WriteUInt16(ms, 1);
        WriteUInt32(ms, 300);
        using var rdata = new MemoryStream();
        WriteUInt16(rdata, preference);
        WriteDnsName(rdata, exchange);
        byte[] rdataBytes = rdata.ToArray();
        WriteUInt16(ms, (ushort)rdataBytes.Length);
        ms.Write(rdataBytes);
        return ms.ToArray();
    }

    private static byte[] BuildCnameTxtResponsePacket(
        ushort id,
        string questionDomain,
        string cnameTarget,
        string[] txtSegments)
    {
        return BuildCnameChainTxtResponsePacket(
            id,
            questionDomain,
            [(questionDomain, cnameTarget)],
            [(cnameTarget, string.Concat(txtSegments))]);
    }

    private static byte[] BuildCnameChainTxtResponsePacket(
        ushort id,
        string questionDomain,
        (string Owner, string Target)[] cnameAnswers,
        (string Owner, string Txt)[] txtAnswers)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildQuestionResponseHeader(
            id,
            0x81,
            0x80,
            questionDomain,
            16,
            1,
            (ushort)(cnameAnswers.Length + txtAnswers.Length)));

        foreach ((string owner, string target) in cnameAnswers)
        {
            WriteDnsName(ms, owner);
            WriteUInt16(ms, 5);
            WriteUInt16(ms, 1);
            WriteUInt32(ms, 300);
            using var cnameRdata = new MemoryStream();
            WriteDnsName(cnameRdata, target);
            byte[] cnameRdataBytes = cnameRdata.ToArray();
            WriteUInt16(ms, (ushort)cnameRdataBytes.Length);
            ms.Write(cnameRdataBytes);
        }

        foreach ((string owner, string txt) in txtAnswers)
        {
            WriteDnsName(ms, owner);
            WriteUInt16(ms, 16);
            WriteUInt16(ms, 1);
            WriteUInt32(ms, 300);
            byte[] utf8 = Encoding.UTF8.GetBytes(txt);
            WriteUInt16(ms, (ushort)(utf8.Length + 1));
            ms.WriteByte((byte)utf8.Length);
            ms.Write(utf8);
        }

        return ms.ToArray();
    }

    private static void WriteDnsName(Stream stream, string domain)
    {
        foreach (byte[] bytes in domain.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(Encoding.ASCII.GetBytes))
        {
            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }
        stream.WriteByte(0);
    }

    private static void WriteUInt16(Stream stream, ushort value)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buf, value);
        stream.Write(buf);
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, value);
        stream.Write(buf);
    }
}

sealed class ScenarioHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory)
    : HttpMessageHandler
{
    public ScenarioHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : this((request, _) => Task.FromResult(responseFactory(request)))
    {
    }

    public int DisposeCount { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        responseFactory(request, cancellationToken);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            DisposeCount++;

        base.Dispose(disposing);
    }
}
