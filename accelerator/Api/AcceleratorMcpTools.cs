using System.ComponentModel;
using System.Text.Json;
using JamulaAccelerator.Authorization;
using JamulaAccelerator.Rag;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Server;

namespace JamulaAccelerator.Api;

[McpServerToolType]
public sealed class AcceleratorMcpTools(
    IHttpContextAccessor httpContextAccessor,
    IAuthorizationService authorizationService,
    CitedRagService ragService,
    DeploymentQuotaGuard quotaGuard)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    [McpServerTool(
        Name = "rag_query_authorized",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Runs a cited read-only RAG query strictly over sources authorized for the authenticated single-tenant caller.")]
    public async Task<string> RagQueryAuthorizedAsync(
        [Description("Question to answer strictly from authorized sources.")] string question,
        CancellationToken cancellationToken = default)
    {
        var customerContext = await AuthorizeCallerAsync(CustomerPolicies.Viewer, cancellationToken)
            .ConfigureAwait(false);
        if (customerContext is null)
        {
            return SerializeDenied("unauthorized");
        }

        var answer = await ragService.QueryAsync(customerContext, question, cancellationToken)
            .ConfigureAwait(false);
        return JsonSerializer.Serialize(new
        {
            answered = answer.Answered,
            text = answer.Text,
            refusalReason = answer.RefusalReason.ToString(),
            quotaDenial = answer.QuotaDenial.ToString(),
            citations = answer.Citations.Select(citation => new
            {
                key = citation.CitationKey,
                provider = citation.ProviderId,
                sourceId = citation.SourceId,
                title = citation.Title,
                version = citation.Version,
                canonicalUri = citation.CanonicalUri
            })
        }, JsonOptions);
    }

    [McpServerTool(
        Name = "list_authorized_sources",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Lists read-only connector sources after live ACL and membership revalidation for the authenticated caller.")]
    public async Task<string> ListAuthorizedSourcesAsync(CancellationToken cancellationToken = default)
    {
        var customerContext = await AuthorizeCallerAsync(CustomerPolicies.Viewer, cancellationToken)
            .ConfigureAwait(false);
        if (customerContext is null)
        {
            return SerializeDenied("unauthorized");
        }

        var sources = await ragService.ListAuthorizedSourcesAsync(customerContext, cancellationToken)
            .ConfigureAwait(false);
        return JsonSerializer.Serialize(new
        {
            authorized = true,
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
        }, JsonOptions);
    }

    [McpServerTool(
        Name = "get_deployment_quota_status",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false)]
    [Description("Returns content-free token, request, cost, and kill-switch status for customer_admin callers.")]
    public async Task<string> GetDeploymentQuotaStatusAsync(CancellationToken cancellationToken = default)
    {
        var customerContext = await AuthorizeCallerAsync(CustomerPolicies.Admin, cancellationToken)
            .ConfigureAwait(false);
        if (customerContext is null)
        {
            return SerializeDenied("forbidden");
        }

        var snapshot = quotaGuard.GetSnapshot();
        return JsonSerializer.Serialize(new
        {
            authorized = true,
            killSwitchActive = snapshot.KillSwitchActive,
            killSwitchReason = snapshot.KillSwitchReason,
            requestsUsed = snapshot.RequestsUsed,
            maxRequests = snapshot.MaxRequests,
            tokensUsed = snapshot.TokensUsed,
            maxTokens = snapshot.MaxTokens,
            estimatedCostUsd = snapshot.EstimatedCostUsd,
            maxEstimatedCostUsd = snapshot.MaxEstimatedCostUsd
        }, JsonOptions);
    }

    private async ValueTask<CustomerContext?> AuthorizeCallerAsync(string policyName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext is null
            || !AcceleratorApiHost.TryGetResolvedCustomerContext(httpContext, out var customerContext)
            || customerContext is null)
        {
            return null;
        }

        var decision = await authorizationService
            .AuthorizeAsync(httpContext.User, customerContext, policyName)
            .ConfigureAwait(false);
        return decision.Succeeded ? customerContext : null;
    }

    private static string SerializeDenied(string code) =>
        JsonSerializer.Serialize(new
        {
            authorized = false,
            answered = false,
            error = code
        }, JsonOptions);
}
