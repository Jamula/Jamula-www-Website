using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using JamulaMcp;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

return await McpHost.RunMainAsync(args);

public static class McpHost
{
    private const string FirstMetadataProtocolVersion = "2026-07-28";
    public const int MaxMcpRequestBytes = 1024 * 1024;

    private static readonly HashSet<string> ProhibitedProxyHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Forwarded",
        "X-Original-URL",
        "X-Rewrite-URL",
        "Proxy-Authorization"
    };

    public static async Task<int> RunMainAsync(
        string[] args,
        CancellationToken cancellationToken = default,
        TextWriter? output = null,
        Action<string>? onStarted = null)
    {
        var writer = output ?? Console.Out;
        if (args.Length == 2 && args[0] == "--verify-corpus")
        {
            var candidatePath = ResolveCorpusArgumentPath(args[1]);
            var corpus = PublicCorpus.LoadFromDirectory(candidatePath);
            writer.WriteLine($"Verified manifest {corpus.ManifestVersion}: {corpus.Entries.Count} public corpus entries ({corpus.ListTechNotes().Count} tech notes).");
            return 0;
        }

        if (args.Length is 1 or 2 && args[0] == "--probe-hosting-boundary")
        {
            var manifestTarget = args.Length == 2
                ? ResolveCorpusArgumentPath(args[1])
                : ResolveDefaultManifestPath(Directory.GetCurrentDirectory());
            var report = await HostingBoundaryProbe.RunAsync(manifestTarget, cancellationToken: cancellationToken);
            writer.WriteLine(HostingBoundaryProbe.SerializeReport(report));
            return 0;
        }

        if (args.Length == 2 && args[0] == "--verify-acceptance-gate" && !string.IsNullOrWhiteSpace(args[1]))
        {
            var manifestTarget = ResolveAcceptanceGateManifestPath(args[1]);
            var receipt = await HostingBoundaryProbe.VerifyAcceptanceGateAsync(
                manifestTarget,
                cancellationToken: cancellationToken);
            writer.Write(HostingBoundaryProbe.SerializeAcceptanceReceipt(receipt));
            writer.Write('\n');
            if (!receipt.AllChecksPassed)
            {
                await Console.Error.WriteLineAsync(
                    $"Acceptance gate failed ({receipt.FailureCode}): {receipt.DiagnosticDetail}");
            }

            return receipt.AllChecksPassed ? 0 : 1;
        }

        var port = 0;
        if (args.Length == 2 && args[0] == "--port" &&
            int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPort) &&
            parsedPort is >= 0 and <= 65535)
        {
            port = parsedPort;
        }
        else if (args.Length != 0)
        {
            Console.Error.WriteLine("Usage: dotnet run --project scripts/mcp/JamulaMcp.csproj [-- --port <0..65535> | --verify-corpus <manifest-or-content-dir> | --probe-hosting-boundary [manifest-or-content-dir] | --verify-acceptance-gate <manifest-path>]");
            return 2;
        }

        var defaultManifestPath = ResolveDefaultManifestPath(Directory.GetCurrentDirectory());
        await using var app = BuildLoopbackApp(defaultManifestPath, port, McpGuardrailOptions.FromEnvironment());
        await app.StartAsync(CancellationToken.None);
        var boundAddress = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single().TrimEnd('/');
        var endpoint = $"{boundAddress}/mcp";
        writer.WriteLine($"MCP endpoint listening on {endpoint}");
        onStarted?.Invoke(endpoint);
        await app.WaitForShutdownAsync(cancellationToken);
        return 0;
    }

    internal static string ResolveAcceptanceGateManifestPath(string argument) =>
        ResolveAcceptanceGateManifestPath(
            argument,
            Directory.GetCurrentDirectory(),
            FindAssemblyBoundRepositoryRoot(),
            OperatingSystem.IsWindows());

    internal static string ResolveAcceptanceGateManifestPath(
        string argument,
        string workingDirectory,
        string? repositoryRoot,
        bool isWindows)
    {
        var directPath = Path.GetFullPath(argument, workingDirectory);
        var currentDirectory = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(workingDirectory));
        var comparison = isWindows
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var normalizedArgument = isWindows
            ? argument.Replace('\\', '/')
            : argument;
        if (repositoryRoot is null ||
            !string.Equals(
                currentDirectory,
                Path.Join(repositoryRoot, "scripts", "mcp"),
                comparison) ||
            !string.Equals(
                normalizedArgument,
                "www/src/content/publication-manifest.json",
                comparison))
        {
            return directPath;
        }

        return Path.GetFullPath(Path.Join(
            repositoryRoot,
            "www",
            "src",
            "content",
            "publication-manifest.json"));
    }

    private static string? FindAssemblyBoundRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Join(directory.FullName, "Jamula.slnx")) &&
                File.Exists(Path.Join(directory.FullName, "scripts", "mcp", "JamulaMcp.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }

    private static string ResolveCorpusArgumentPath(string argument) =>
        File.Exists(argument) || Directory.Exists(argument)
            ? argument
            : Path.GetFullPath(Path.Join(Directory.GetCurrentDirectory(), "..", "..", argument));

    public static string ResolveDefaultManifestPath(string workingDirectory)
    {
        var direct = Path.Join(workingDirectory, "www", "src", "content", "publication-manifest.json");
        if (File.Exists(direct))
        {
            return direct;
        }

        return Path.GetFullPath(Path.Join(workingDirectory, "..", "..", "www", "src", "content", "publication-manifest.json"));
    }

    public static WebApplication BuildLoopbackApp(
        string corpusOrManifestPath,
        int port = 0,
        McpGuardrailOptions? guardrailOptions = null,
        TimeProvider? timeProvider = null)
    {
        var corpus = PublicCorpus.LoadFromDirectory(corpusOrManifestPath);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));

        builder.Services.AddSingleton(corpus);
        builder.Services.AddSingleton<McpTelemetry>();
        builder.Services.AddSingleton(sp => new McpGuardrails(
            guardrailOptions ?? new McpGuardrailOptions(),
            timeProvider,
            sp.GetRequiredService<McpTelemetry>()));
        builder.Services.AddSingleton<JamulaMcpTools>();
        builder.Services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = "jamula-public-mcp",
                    Version = "0.1.0"
                };
            })
            .WithHttpTransport()
            .WithTools<JamulaMcpTools>();

        var app = builder.Build();
        var guardrails = app.Services.GetRequiredService<McpGuardrails>();
        var telemetry = app.Services.GetRequiredService<McpTelemetry>();
        app.Use(async (context, next) =>
        {
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";

            var request = context.Request;
            var isMcpRoute = request.Path.StartsWithSegments("/mcp");
            var operationName = isMcpRoute ? "mcp_http" : "health_http";
            var expectedHost = string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{context.Connection.LocalPort}");
            if (!AllowsRequest(
                request.Host.Value,
                request.Headers.Origin.ToString(),
                request.Headers["Sec-Fetch-Site"].ToString(),
                expectedHost))
            {
                telemetry.RecordAuthDenial(operationName, "untrusted_origin_or_host");
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (HasProhibitedProxyHeader(request.Headers))
            {
                telemetry.RecordAuthDenial(operationName, "proxy_header_rejected");
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (request.Headers.ContainsKey("Authorization"))
            {
                var authReason = ClassifyAuthorizationRejection(request.Headers.Authorization.ToString());
                telemetry.RecordAuthDenial(operationName, authReason);
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate =
                    "Bearer error=\"invalid_token\", error_description=\"Jamula public MCP is anonymous read-only and rejects Authorization credentials.\"";
                context.Response.ContentType = "application/json";
                var authError = new JsonRpcError
                {
                    Error = new JsonRpcErrorDetail
                    {
                        Code = -32001,
                        Message = "Unexpected or unauthenticated Authorization header rejected; public MCP tools accept anonymous read-only requests only."
                    }
                };
                await JsonSerializer.SerializeAsync(
                    context.Response.Body,
                    authError,
                    McpJsonUtilities.ProtocolOptions.GetTypeInfo<JsonRpcError>(),
                    context.RequestAborted);
                return;
            }

            if (isMcpRoute)
            {
                try
                {
                    guardrails.EnsureHttpRequestAllowed("mcp_http");
                }
                catch (McpOperationDeniedException denied)
                {
                    if (denied.RetryAfterSeconds > 0)
                    {
                        context.Response.Headers["Retry-After"] =
                            denied.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                    }

                    context.Response.StatusCode = denied.IsKillSwitch
                        ? StatusCodes.Status503ServiceUnavailable
                        : StatusCodes.Status429TooManyRequests;
                    context.Response.ContentType = "application/json";
                    var error = new JsonRpcError
                    {
                        Error = new JsonRpcErrorDetail
                        {
                            Code = denied.IsKillSwitch ? -32001 : -32029,
                            Message = denied.Message
                        }
                    };
                    await JsonSerializer.SerializeAsync(
                        context.Response.Body,
                        error,
                        McpJsonUtilities.ProtocolOptions.GetTypeInfo<JsonRpcError>(),
                        context.RequestAborted);
                    return;
                }

                if (request.ContentLength > MaxMcpRequestBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    await context.Response.WriteAsync("MCP request exceeds the 1 MiB size limit.", context.RequestAborted);
                    return;
                }

                using var _ = guardrails.BeginHttpRequestScope();
                await HandleBoundedMcpRequestAsync(context, next);
                return;
            }

            await next();
        });

        app.MapGet("/health/ready", (PublicCorpus loaded, McpGuardrails activeGuardrails) =>
            activeGuardrails.ServiceKillSwitch
                ? Results.Json(
                    new { status = "disabled", manifestVersion = loaded.ManifestVersion, entries = loaded.Entries.Count },
                    statusCode: StatusCodes.Status503ServiceUnavailable)
                : Results.Json(new
                {
                    status = "ready",
                    manifestVersion = loaded.ManifestVersion,
                    entries = loaded.Entries.Count
                }));
        app.MapMcp("/mcp");
        return app;
    }

    private static async Task HandleBoundedMcpRequestAsync(HttpContext context, Func<Task> next)
    {
        var request = context.Request;
        var originalBody = request.Body;
        await using var bufferedBody = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await originalBody.ReadAsync(chunk, context.RequestAborted)) != 0)
        {
            if (bufferedBody.Length + read > MaxMcpRequestBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await context.Response.WriteAsync("MCP request exceeds the 1 MiB size limit.", context.RequestAborted);
                return;
            }

            bufferedBody.Write(chunk, 0, read);
        }

        bufferedBody.Position = 0;
        request.Body = bufferedBody;
        try
        {
            var protocolVersion = request.Headers["MCP-Protocol-Version"].ToString();
            // ISO-dated legacy versions need inspection before the SDK selects legacy behavior.
            if (HttpMethods.IsPost(request.Method) &&
                request.HasJsonContentType() &&
                string.CompareOrdinal(protocolVersion, FirstMetadataProtocolVersion) < 0)
            {
                await ValidateAndDispatchLegacyMcpRequestAsync(context, next, protocolVersion, bufferedBody);
                return;
            }

            await next();
        }
        finally
        {
            request.Body = originalBody;
        }
    }

    private static async Task ValidateAndDispatchLegacyMcpRequestAsync(
        HttpContext context,
        Func<Task> next,
        string protocolVersion,
        MemoryStream bufferedBody)
    {
        var request = context.Request;
        JsonRpcMessage? message = null;
        try
        {
            message = await request.ReadFromJsonAsync(
                McpJsonUtilities.ProtocolOptions.GetTypeInfo<JsonRpcMessage>(),
                context.RequestAborted);
        }
        catch (JsonException)
        {
            // Replay malformed input so the SDK returns its standard JSON-RPC error.
        }

        var parameters = message switch
        {
            JsonRpcRequest rpcRequest => rpcRequest.Params,
            JsonRpcNotification notification => notification.Params,
            _ => null
        };
        var declaresModernHeaders = request.Headers.ContainsKey("Mcp-Method") ||
            request.Headers.ContainsKey("Mcp-Name") ||
            request.Headers.Keys.Any(key => key.StartsWith("Mcp-Param-", StringComparison.OrdinalIgnoreCase));
        var isDiscovery = message is JsonRpcRequest { Method: "server/discover" };
        var errorCode = (int)McpErrorCode.HeaderMismatch;
        string? errorMessage = null;
        try
        {
            var metadata = (parameters as JsonObject)?["_meta"] as JsonObject;
            var declaresModernMetadata = metadata is not null &&
                (metadata.ContainsKey(MetaKeys.ProtocolVersion) ||
                 metadata.ContainsKey(MetaKeys.ClientInfo) ||
                 metadata.ContainsKey(MetaKeys.ClientCapabilities) ||
                 metadata.ContainsKey(MetaKeys.LogLevel) ||
                 metadata.ContainsKey(MetaKeys.SubscriptionId));
            var versionMismatch = protocolVersion.Length != 0 &&
                metadata?.ContainsKey(MetaKeys.ProtocolVersion) == true &&
                (metadata[MetaKeys.ProtocolVersion] is not JsonValue versionValue ||
                 !versionValue.TryGetValue<string>(out var metadataVersion) ||
                 !string.Equals(protocolVersion, metadataVersion, StringComparison.Ordinal));
            if ((protocolVersion.Length == 0 &&
                 (declaresModernMetadata || declaresModernHeaders || isDiscovery)) ||
                versionMismatch)
            {
                errorMessage = "The MCP-Protocol-Version header is missing or does not match request metadata.";
            }
        }
        catch (ArgumentException)
        {
            // JsonObject materializes its keys lazily and rejects duplicates here.
            errorCode = (int)McpErrorCode.InvalidRequest;
            errorMessage = "Request parameters or metadata contain duplicate keys.";
        }

        if (errorMessage is not null)
        {
            var error = new JsonRpcError
            {
                Id = message is JsonRpcRequest rpcRequest ? rpcRequest.Id : default,
                Error = new JsonRpcErrorDetail
                {
                    Code = errorCode,
                    Message = errorMessage
                }
            };
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            context.Response.ContentType = "application/json";
            await JsonSerializer.SerializeAsync(
                context.Response.Body,
                error,
                McpJsonUtilities.ProtocolOptions.GetTypeInfo<JsonRpcError>(),
                context.RequestAborted);
            return;
        }

        bufferedBody.Position = 0;
        await next();
    }

    public static bool AllowsRequest(string? host, string origin, string fetchSite, string expectedHost) =>
        host == expectedHost &&
        (origin.Length == 0 || origin == $"http://{expectedHost}") &&
        fetchSite is "" or "same-origin" or "none";

    public static bool HasProhibitedProxyHeader(IHeaderDictionary headers)
    {
        foreach (var headerName in headers.Keys)
        {
            if (ProhibitedProxyHeaders.Contains(headerName) ||
                headerName.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
                headerName.StartsWith("X-MS-CLIENT-PRINCIPAL", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string ClassifyAuthorizationRejection(string rawAuthorization) =>
        !AuthenticationHeaderValue.TryParse(rawAuthorization, out var parsed) ||
        string.IsNullOrWhiteSpace(parsed.Parameter)
            ? "malformed_authorization_header"
            : "unexpected_authorization_header";
}
