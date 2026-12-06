using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using AppHostProgram = JamulaAccelerator.AppHost.Program;

void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException($"Check failed: {message}");
    }
}

// 1. Validate Aspire AppHost topology builds cleanly offline with single-tenant parameters and health checks.
var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
var builder = AppHostProgram.CreateBuilder([]);
var explicitDirBuilder = AppHostProgram.CreateBuilder([], repoRoot);
Check(explicitDirBuilder.Resources.Count == builder.Resources.Count,
    "Explicit baseDirectory builder must match default working directory topology.");
var resources = builder.Resources.ToArray();

var apiResource = resources.SingleOrDefault(r => r.Name == AppHostProgram.ApiResourceName);
Check(apiResource is not null, "AppHost must declare the accelerator-api project resource.");
Check(apiResource!.Annotations.OfType<HealthCheckAnnotation>().Any(),
    "accelerator-api must declare an HTTP health check annotation.");
Check(apiResource.Annotations.OfType<EnvironmentCallbackAnnotation>().Any(),
    "accelerator-api must bind single-tenant Entra configuration via environment callbacks.");

foreach (var paramName in new[]
{
    AppHostProgram.CustomerTenantIdParameterName,
    AppHostProgram.EntraTenantIdParameterName,
    AppHostProgram.EntraClientIdParameterName,
    AppHostProgram.EntraAudienceParameterName
})
{
    var param = resources.OfType<ParameterResource>().SingleOrDefault(r => r.Name == paramName);
    Check(param is not null, $"AppHost must declare single-tenant parameter '{paramName}'.");
}

// 2. Execute --validate-topology, normal RunMainAsync runner seam, and path resolution branches cleanly offline.
var exitCode = await AppHostProgram.Main(["--validate-topology"]);
Check(exitCode == 0, "AppHost --validate-topology must exit 0.");
var runCallbackInvoked = false;
var normalExit = await AppHostProgram.RunMainAsync([], CancellationToken.None, (_, _) =>
{
    runCallbackInvoked = true;
    return Task.CompletedTask;
});
Check(normalExit == 0 && runCallbackInvoked, "AppHost RunMainAsync must invoke the host runner and exit 0.");
var argExit = await AppHostProgram.RunMainAsync(["--environment=Development"], CancellationToken.None, (_, _) => Task.CompletedTask);
Check(argExit == 0, "AppHost RunMainAsync with non-validate single argument must run cleanly.");

Check(File.Exists(AppHostProgram.ResolveApiProjectPath(repoRoot)), "ResolveApiProjectPath must work from repo root.");
Check(File.Exists(AppHostProgram.ResolveApiProjectPath(Path.Combine(repoRoot, "accelerator", "AppHost"))),
    "ResolveApiProjectPath must work from accelerator/AppHost.");
var threwMissing = false;
try
{
    AppHostProgram.ResolveApiProjectPath(Path.GetTempPath());
}
catch (FileNotFoundException)
{
    threwMissing = true;
}
Check(threwMissing, "ResolveApiProjectPath must throw FileNotFoundException when project is absent.");

// 3. Verify IaC templates exist and embed zero hardcoded secrets or client tenant GUIDs.
var infraDir = Path.Combine(repoRoot, "accelerator", "infra");
var bicep = File.ReadAllText(Path.Combine(infraDir, "main.bicep"));
var azureYaml = File.ReadAllText(Path.Combine(infraDir, "azure.yaml"));
var parametersJson = File.ReadAllText(Path.Combine(infraDir, "main.parameters.json"));

Check(bicep.Contains("Microsoft.KeyVault/vaults", StringComparison.Ordinal)
    && bicep.Contains("enableRbacAuthorization: true", StringComparison.Ordinal)
    && bicep.Contains("publicNetworkAccess: 'Disabled'", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.Network/virtualNetworks", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.Network/privateEndpoints", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.Network/privateDnsZones", StringComparison.Ordinal)
    && bicep.Contains("privatelink.vaultcore.azure.net", StringComparison.Ordinal)
    && bicep.Contains("vnetConfiguration:", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.ManagedIdentity/userAssignedIdentities", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.ContainerRegistry/registries", StringComparison.Ordinal)
    && bicep.Contains("7f951dda-4ed3-4680-a7ca-43fe172d538d", StringComparison.Ordinal)
    && bicep.Contains("registries:", StringComparison.Ordinal)
    && bicep.Contains("identity: managedIdentity.id", StringComparison.Ordinal)
    && bicep.Contains("param maxReplicas int = 1", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.App/containerApps", StringComparison.Ordinal)
    && bicep.Contains("OTEL_EXPORTER_OTLP_ENDPOINT", StringComparison.Ordinal),
    "Bicep template must provision private VNet/Private Endpoint/Private DNS for Key Vault, Managed Identity AcrPull registry binding, single-replica default maxReplicas, Container Apps, and OTel configuration.");
Check(azureYaml.Contains("JamulaAccelerator.AppHost.csproj", StringComparison.Ordinal)
    && azureYaml.Contains("provider: bicep", StringComparison.Ordinal),
    "azure.yaml must reference JamulaAccelerator.AppHost.csproj and Bicep.");
Check(parametersJson.Contains("${JAMULA_ENTRA_DIRECTORY_TENANT_ID}", StringComparison.Ordinal)
    && parametersJson.Contains("${JAMULA_ACR_NAME}", StringComparison.Ordinal)
    && parametersJson.Contains("${JAMULA_ACR_SERVER}", StringComparison.Ordinal)
    && !parametersJson.Contains("client_secret", StringComparison.OrdinalIgnoreCase)
    && !parametersJson.Contains("password", StringComparison.OrdinalIgnoreCase),
    "main.parameters.json must use azd parameter placeholders including ACR placeholders with zero secrets.");

Console.WriteLine("AppHost Aspire topology and Bicep/azd IaC verification tests passed.");
