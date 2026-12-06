using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.CompilerServices;
using JamulaAccelerator.Authorization;
using JamulaAccelerator.Rag;
using JamulaAccelerator.ServiceDefaults;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.AI;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace JamulaAccelerator.Api;

public sealed record RagQueryRequest(string Question);

public sealed record KillSwitchUpdateRequest(bool Enabled, string? Reason);

public sealed class AcceleratorHostDependencies
{
    public required SingleTenantEntraOptions EntraOptions { get; init; }
    public RagBudgetOptions? BudgetOptions { get; init; }
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
    public ICustomerMembershipStore MembershipStore { get; init; } = new InMemoryCustomerMembershipStore();
    public IResourceAclStore ResourceAclStore { get; init; } = new InMemoryResourceAclStore();
    public IConnectorRegistry ConnectorRegistry { get; init; } = new InMemoryConnectorRegistry();
    public IChatClient ChatClient { get; init; } = new FailClosedChatClient();
    public IEmbeddingGenerator<string, Embedding<float>> EmbeddingGenerator { get; init; } = new FailClosedEmbeddingGenerator();
    public IConfigurationManager<OpenIdConnectConfiguration>? OfflineOidcConfigurationManager { get; init; }
    public string? OtlpEndpoint { get; init; }
    public int? LoopbackPort { get; init; }
}

public static class AcceleratorApiHost
{
    private static readonly object CustomerContextItemKey = new();
    private static readonly string[] McpTransportPolicies =
    [
        CustomerPolicies.Viewer,
        CustomerPolicies.Member,
        CustomerPolicies.Admin
    ];

    public static WebApplication BuildApp(string[] args, AcceleratorHostDependencies? dependencies = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        if (dependencies?.LoopbackPort is int port)
        {
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        }

        var entraOptions = dependencies?.EntraOptions ?? SingleTenantEntraOptions.FromConfiguration(builder.Configuration);
        entraOptions.Validate();

        var budgetOptions = dependencies?.BudgetOptions ?? BindBudgetOptions(builder.Configuration);
        var clock = dependencies?.TimeProvider ?? TimeProvider.System;
        var memberships = dependencies?.MembershipStore ?? new InMemoryCustomerMembershipStore();
        var acls = dependencies?.ResourceAclStore ?? new InMemoryResourceAclStore();
        var connectors = dependencies?.ConnectorRegistry ?? new InMemoryConnectorRegistry();
        var chatClient = dependencies?.ChatClient ?? new FailClosedChatClient();
        var embeddingGenerator = dependencies?.EmbeddingGenerator ?? new FailClosedEmbeddingGenerator();

        builder.AddJamulaServiceDefaults(options =>
        {
            if (dependencies?.OtlpEndpoint is not null)
            {
                options.OtlpEndpoint = dependencies.OtlpEndpoint;
            }
        });

        builder.Services.AddSingleton(entraOptions);
        builder.Services.AddSingleton(clock);
        builder.Services.AddSingleton(memberships);
        builder.Services.AddSingleton(acls);
        builder.Services.AddSingleton(connectors);
        builder.Services.AddSingleton(chatClient);
        builder.Services.AddSingleton(embeddingGenerator);
        builder.Services.AddSingleton(new DeploymentQuotaGuard(budgetOptions));
        builder.Services.AddSingleton(new CustomerContextResolver(
            entraOptions.TenantId,
            entraOptions.DirectoryTenantId,
            entraOptions.AuthenticationScheme,
            memberships,
            clock));
        builder.Services.AddSingleton(new LiveResourceAuthorizer(
            memberships,
            acls,
            clock,
            entraOptions.MaxAclStaleness));
        builder.Services.AddSingleton<CitedRagService>();
        builder.Services.AddSingleton<AcceleratorMcpTools>();
        builder.Services.AddHttpContextAccessor();

        builder.Services.AddSingleTenantEntraAuthentication(
            entraOptions,
            dependencies?.OfflineOidcConfigurationManager);
        builder.Services.AddCustomerPolicies();

        builder.Services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = "jamula-accelerator-mcp",
                    Version = "0.1.0"
                };
            })
            .WithHttpTransport()
            .WithTools<AcceleratorMcpTools>();

        var app = builder.Build();

        app.UseContentSuppressedSecurityHeaders();
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            var resolver = context.RequestServices.GetRequiredService<CustomerContextResolver>();
            var authResult = await context.AuthenticateAsync(entraOptions.AuthenticationScheme).ConfigureAwait(false);
            if (authResult.Succeeded && authResult.Principal is not null)
            {
                context.User = authResult.Principal;
                var resolved = await resolver.ResolveAsync(authResult, context.RequestAborted).ConfigureAwait(false);
                if (resolved.Succeeded && resolved.Context is not null)
                {
                    context.Items[CustomerContextItemKey] = resolved.Context;
                }
            }

            await next().ConfigureAwait(false);
        });
        app.UseAuthorization();

        app.MapJamulaDefaultEndpoints();

        // Explicit deny-by-default fallback probe endpoint (no AllowAnonymous, hits FallbackPolicy deny).
        app.MapGet("/api/default-denied", () => Results.Ok(new { status = "unreachable" }));

        app.MapPost("/api/rag/query", async (
            HttpContext httpContext,
            IAuthorizationService authorizationService,
            CitedRagService ragService,
            RagQueryRequest? request) =>
        {
            var (context, errorResult) = await AuthorizeEndpointAsync(
                httpContext,
                authorizationService,
                CustomerPolicies.Viewer).ConfigureAwait(false);
            if (errorResult is not null || context is null)
            {
                return errorResult!;
            }

            if (request is null || string.IsNullOrWhiteSpace(request.Question))
            {
                return Results.BadRequest(new { error = "invalid_query" });
            }

            var answer = await ragService.QueryAsync(context, request.Question, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (answer.RefusalReason == RagRefusalReason.QuotaOrKillSwitch)
            {
                return Results.Json(
                    new
                    {
                        answered = false,
                        text = answer.Text,
                        refusalReason = answer.RefusalReason.ToString(),
                        quotaDenial = answer.QuotaDenial.ToString(),
                        citations = Array.Empty<object>()
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Json(new
            {
                answered = answer.Answered,
                text = answer.Text,
                refusalReason = answer.RefusalReason.ToString(),
                citations = answer.Citations.Select(citation => new
                {
                    key = citation.CitationKey,
                    provider = citation.ProviderId,
                    sourceId = citation.SourceId,
                    title = citation.Title,
                    version = citation.Version,
                    canonicalUri = citation.CanonicalUri
                })
            });
        }).AllowAnonymous();

        app.MapGet("/api/sources", async (
            HttpContext httpContext,
            IAuthorizationService authorizationService,
            CitedRagService ragService) =>
        {
            var (context, errorResult) = await AuthorizeEndpointAsync(
                httpContext,
                authorizationService,
                CustomerPolicies.Viewer).ConfigureAwait(false);
            if (errorResult is not null || context is null)
            {
                return errorResult!;
            }

            var sources = await ragService.ListAuthorizedSourcesAsync(context, httpContext.RequestAborted)
                .ConfigureAwait(false);
            return Results.Json(new
            {
                count = sources.Count,
                sources = sources.Select(source => new
                {
                    provider = source.ProviderId,
                    sourceId = source.SourceId,
                    title = source.Title,
                    version = source.Version,
                    canonicalUri = source.CanonicalUri,
                    mimeType = source.MimeType
                })
            });
        }).AllowAnonymous();

        app.MapPost("/api/admin/kill-switch", async (
            HttpContext httpContext,
            IAuthorizationService authorizationService,
            DeploymentQuotaGuard quotaGuard,
            KillSwitchUpdateRequest? request) =>
        {
            var (_, errorResult) = await AuthorizeEndpointAsync(
                httpContext,
                authorizationService,
                CustomerPolicies.Admin).ConfigureAwait(false);
            if (errorResult is not null)
            {
                return errorResult;
            }

            if (request is null)
            {
                return Results.BadRequest(new { error = "invalid_request" });
            }

            quotaGuard.SetKillSwitch(request.Enabled, request.Reason);
            return Results.Json(quotaGuard.GetSnapshot());
        }).AllowAnonymous();

        // Guard the MCP endpoint with CustomerContext + any recognized customer role before MCP dispatch.
        // Individual MCP tools enforce their own stricter Viewer or Admin policies.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/mcp"))
            {
                var authService = context.RequestServices.GetRequiredService<IAuthorizationService>();
                var (_, errorResult) = await AuthorizeEndpointAsync(context, authService, McpTransportPolicies)
                    .ConfigureAwait(false);
                if (errorResult is not null)
                {
                    await errorResult.ExecuteAsync(context).ConfigureAwait(false);
                    return;
                }
            }

            await next().ConfigureAwait(false);
        });

        app.MapMcp("/mcp").AllowAnonymous();
        return app;
    }

    public static bool TryGetResolvedCustomerContext(
        HttpContext httpContext,
        [NotNullWhen(true)] out CustomerContext? customerContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (httpContext.Items.TryGetValue(CustomerContextItemKey, out var value)
            && value is CustomerContext resolved)
        {
            customerContext = resolved;
            return true;
        }

        customerContext = null;
        return false;
    }

    private static RagBudgetOptions BindBudgetOptions(IConfiguration configuration)
    {
        var options = new RagBudgetOptions();
        configuration.GetSection($"{SingleTenantEntraOptions.SectionName}:Budget").Bind(options);
        return options;
    }

    private static async ValueTask<(CustomerContext? Context, IResult? Error)> AuthorizeEndpointAsync(
        HttpContext httpContext,
        IAuthorizationService authorizationService,
        params string[] policyNames)
    {
        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return (null, Results.StatusCode(StatusCodes.Status401Unauthorized));
        }

        if (!TryGetResolvedCustomerContext(httpContext, out var customerContext))
        {
            return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
        }

        foreach (var policyName in policyNames)
        {
            var decision = await authorizationService
                .AuthorizeAsync(httpContext.User, customerContext, policyName)
                .ConfigureAwait(false);
            if (decision.Succeeded)
            {
                return (customerContext, null);
            }
        }

        return (null, Results.StatusCode(StatusCodes.Status403Forbidden));
    }
}

/// <summary>
/// Default fail-closed chat client ensuring zero unintended external AI calls when unconfigured.
/// </summary>
public sealed class FailClosedChatClient : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Empty)));

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}

/// <summary>
/// Default fail-closed embedding generator returning zero vectors when no inference backend is bound.
/// </summary>
public sealed class FailClosedEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new GeneratedEmbeddings<Embedding<float>>());

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
