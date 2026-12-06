using Aspire.Hosting;

namespace JamulaAccelerator.AppHost;

public static class Program
{
    public const string ApiResourceName = "accelerator-api";
    public const string CustomerTenantIdParameterName = "customer-tenant-id";
    public const string EntraTenantIdParameterName = "entra-tenant-id";
    public const string EntraClientIdParameterName = "entra-client-id";
    public const string EntraAudienceParameterName = "entra-audience";
    public const string ApiProjectRelativePath = "../Api/JamulaAccelerator.Api.csproj";

    public static Task<int> Main(string[] args) =>
        RunMainAsync(args, CancellationToken.None, RunDistributedAppAsync);

    private static Task RunDistributedAppAsync(DistributedApplication app, CancellationToken cancellationToken) =>
        app.RunAsync(cancellationToken);

    public static async Task<int> RunMainAsync(
        string[] args,
        CancellationToken cancellationToken,
        Func<DistributedApplication, CancellationToken, Task> runAsync)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(runAsync);

        if (args.Length == 1 && string.Equals(args[0], "--validate-topology", StringComparison.Ordinal))
        {
            var validationBuilder = CreateBuilder([]);
            using var validationApp = validationBuilder.Build();
            return 0;
        }

        var distributedBuilder = CreateBuilder(args);
        using var distributedApp = distributedBuilder.Build();
        await runAsync(distributedApp, cancellationToken).ConfigureAwait(false);
        return 0;
    }

    public static IDistributedApplicationBuilder CreateBuilder(string[] args, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        var apiProjectPath = ResolveApiProjectPath(baseDirectory ?? Directory.GetCurrentDirectory());
        var builder = DistributedApplication.CreateBuilder(args);

        // Single-tenant parameters are supplied at client deployment time — zero secrets or tenant IDs in source.
        var customerTenantId = builder.AddParameter(CustomerTenantIdParameterName);
        var entraTenantId = builder.AddParameter(EntraTenantIdParameterName);
        var entraClientId = builder.AddParameter(EntraClientIdParameterName);
        var entraAudience = builder.AddParameter(EntraAudienceParameterName);

        builder
            .AddDotnetProject(ApiResourceName, apiProjectPath)
            .WithHttpEndpoint(name: "http", targetPort: 8080)
            .WithEnvironment("JamulaAccelerator__TenantId", customerTenantId)
            .WithEnvironment("JamulaAccelerator__DirectoryTenantId", entraTenantId)
            .WithEnvironment("JamulaAccelerator__ClientId", entraClientId)
            .WithEnvironment("JamulaAccelerator__Audience", entraAudience)
            .WithHttpHealthCheck("/health");

        return builder;
    }

    public static string ResolveApiProjectPath(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);

        var fromRepoRoot = Path.GetFullPath(Path.Join(baseDirectory, "accelerator", "Api", "JamulaAccelerator.Api.csproj"));
        if (File.Exists(fromRepoRoot))
        {
            return fromRepoRoot;
        }

        var sibling = Path.GetFullPath(Path.Join(baseDirectory, "..", "Api", "JamulaAccelerator.Api.csproj"));
        if (File.Exists(sibling))
        {
            return sibling;
        }

        throw new FileNotFoundException("Could not locate JamulaAccelerator.Api.csproj.", fromRepoRoot);
    }
}
