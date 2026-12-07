using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using AppHostProgram = JamulaAccelerator.AppHost.Program;

const string KeyVaultSecretsUserRoleGuid = "4633458b-17de-408a-b874-0445c86b69e6";
const string AcrPullRoleGuid = "7f951dda-4ed3-4680-a7ca-43fe172d538d";

void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException($"Check failed: {message}");
    }
}

HashSet<string> ExtractGuids(string content) =>
    Regex.Matches(content, @"\b[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}\b", RegexOptions.CultureInvariant)
        .Select(m => m.Value.ToLowerInvariant())
        .ToHashSet(StringComparer.Ordinal);

void AssertZeroSecretsOrDisallowedGuids(string content, string artifactName, IReadOnlySet<string> allowedGuids)
{
    var foundGuids = ExtractGuids(content);
    var unexpectedGuids = foundGuids.Where(g => !allowedGuids.Contains(g)).OrderBy(g => g, StringComparer.Ordinal).ToArray();
    Check(unexpectedGuids.Length == 0,
        $"{artifactName} contains unexpected GUID(s) (potential hardcoded tenant/client/subscription ID): {string.Join(", ", unexpectedGuids)}");

    string[] forbiddenTokens =
    [
        "client_secret",
        "clientSecret",
        "passwordSecretRef",
        "adminUserEnabled",
        "AccountKey=",
        "SharedAccessSignature=",
        "InstrumentationKey=",
        "login.microsoftonline.com/common",
        "login.microsoftonline.com/organizations",
        "Bearer "
    ];

    foreach (var token in forbiddenTokens)
    {
        Check(!content.Contains(token, StringComparison.OrdinalIgnoreCase),
            $"{artifactName} must not contain forbidden secret or multi-tenant token '{token}'.");
    }
}

string? ResolveLocalBicepExecutable(bool allowDiscovery = true)
{
    if (!allowDiscovery)
    {
        return null;
    }

    var binaryName = OperatingSystem.IsWindows() ? "bicep.exe" : "bicep";
    var explicitPath = Environment.GetEnvironmentVariable("BICEP_CLI_PATH");
    if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
    {
        return explicitPath;
    }

    var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
    foreach (var directory in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var candidate = Path.Combine(directory, binaryName);
        if (File.Exists(candidate))
        {
            return candidate;
        }
    }

    var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    if (!string.IsNullOrWhiteSpace(userProfile))
    {
        var azCachedBicep = Path.Combine(userProfile, ".azure", "bin", binaryName);
        if (File.Exists(azCachedBicep))
        {
            return azCachedBicep;
        }
    }

    string[] wellKnownPaths = OperatingSystem.IsWindows()
        ? [@"C:\Program Files\Microsoft SDKs\Azure\CLI2\wbin\bicep.exe"]
        : ["/usr/local/bin/bicep", "/usr/bin/bicep"];
    foreach (var wellKnown in wellKnownPaths)
    {
        if (File.Exists(wellKnown))
        {
            return wellKnown;
        }
    }

    return null;
}

(bool Available, string ArmJson, string Diagnostics) TryCompileBicepOffline(string bicepFilePath, bool allowDiscovery = true)
{
    var bicepExe = ResolveLocalBicepExecutable(allowDiscovery);
    if (bicepExe is null)
    {
        return (false, string.Empty, "Local bicep CLI binary not present; using offline structural template verification.");
    }

    using var process = new Process
    {
        StartInfo = new ProcessStartInfo
        {
            FileName = bicepExe,
            WorkingDirectory = Path.GetDirectoryName(bicepFilePath)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        }
    };
    process.StartInfo.ArgumentList.Add("build");
    process.StartInfo.ArgumentList.Add(bicepFilePath);
    process.StartInfo.ArgumentList.Add("--stdout");
    process.StartInfo.Environment["AZURE_BICEP_CHECK_VERSION"] = "False";
    process.StartInfo.Environment["AZURE_CORE_COLLECT_TELEMETRY"] = "0";
    process.StartInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

    process.Start();
    var stdoutTask = process.StandardOutput.ReadToEndAsync();
    var stderrTask = process.StandardError.ReadToEndAsync();
    process.WaitForExit();
    var stdout = stdoutTask.GetAwaiter().GetResult();
    var stderr = stderrTask.GetAwaiter().GetResult();

    Check(process.ExitCode == 0, $"Offline bicep build failed (exit {process.ExitCode}): {stderr}");
    return (true, stdout, stderr);
}

void VerifyCompiledArmTemplate(string armJson, string diagnostics, IReadOnlySet<string> allowedGuids)
{
    Check(!diagnostics.Contains("Warning", StringComparison.OrdinalIgnoreCase)
        && !diagnostics.Contains("Error", StringComparison.OrdinalIgnoreCase),
        $"Bicep build emitted linter warnings or errors: {diagnostics}");

    AssertZeroSecretsOrDisallowedGuids(armJson, "compiled main.bicep ARM JSON", allowedGuids);

    using var doc = JsonDocument.Parse(armJson);
    var root = doc.RootElement;
    Check(root.GetProperty("$schema").GetString()!.Contains("deploymentTemplate.json", StringComparison.Ordinal),
        "Compiled ARM JSON must declare deploymentTemplate schema.");

    // Parameters: verify defaults and confirm single-tenant identifiers have no hardcoded defaults.
    var parameters = root.GetProperty("parameters");
    foreach (var requiredNoDefault in new[]
    {
        "environmentName",
        "customerTenantId",
        "entraDirectoryTenantId",
        "entraClientId",
        "entraAudience",
        "containerImage",
        "containerRegistryName"
    })
    {
        var paramEl = parameters.GetProperty(requiredNoDefault);
        Check(!paramEl.TryGetProperty("defaultValue", out _),
            $"Parameter '{requiredNoDefault}' must not define a hardcoded defaultValue in ARM template.");
    }

    Check(parameters.GetProperty("maxReplicas").GetProperty("defaultValue").GetInt32() == 1
        && parameters.GetProperty("maxReplicas").GetProperty("minValue").GetInt32() == 1,
        "Compiled ARM parameter maxReplicas must default to 1 with minValue 1.");
    Check(parameters.GetProperty("otlpEndpoint").GetProperty("defaultValue").GetString() == string.Empty,
        "Compiled ARM parameter otlpEndpoint must default to empty string (opt-in export).");
    Check(parameters.GetProperty("maxRequestsPerDeployment").GetProperty("defaultValue").GetInt32() == 1000
        && parameters.GetProperty("maxTotalTokensPerDeployment").GetProperty("defaultValue").GetInt32() == 1_000_000
        && parameters.GetProperty("maxEstimatedCostUsd").GetProperty("defaultValue").GetString() == "25.00",
        "Compiled ARM budget parameters must enforce default request, token, and USD ceilings.");

    // Variables: Private DNS zone and built-in least-privilege RBAC role IDs.
    var variables = root.GetProperty("variables");
    Check(variables.GetProperty("keyVaultPrivateDnsZoneName").GetString() == "privatelink.vaultcore.azure.net",
        "Compiled ARM variables must pin privatelink.vaultcore.azure.net.");
    Check(variables.GetProperty("keyVaultSecretsUserRoleId").GetString()!.Contains(KeyVaultSecretsUserRoleGuid, StringComparison.OrdinalIgnoreCase),
        "Compiled ARM variables must bind built-in Key Vault Secrets User role GUID.");
    Check(variables.GetProperty("acrPullRoleId").GetString()!.Contains(AcrPullRoleGuid, StringComparison.OrdinalIgnoreCase),
        "Compiled ARM variables must bind built-in AcrPull role GUID.");

    var resourcesEl = root.GetProperty("resources");
    var resources = resourcesEl.ValueKind == JsonValueKind.Array
        ? resourcesEl.EnumerateArray().ToArray()
        : resourcesEl.EnumerateObject().Select(p => p.Value).ToArray();

    JsonElement SingleResource(string type) =>
        resources.Single(r => string.Equals(r.GetProperty("type").GetString(), type, StringComparison.Ordinal));

    // Key Vault hardening: RBAC enabled, publicNetworkAccess Disabled, soft delete + purge protection, networkAcls Deny/None.
    var keyVaultProps = SingleResource("Microsoft.KeyVault/vaults").GetProperty("properties");
    Check(keyVaultProps.GetProperty("publicNetworkAccess").GetString() == "Disabled"
        && keyVaultProps.GetProperty("enableRbacAuthorization").GetBoolean()
        && keyVaultProps.GetProperty("enableSoftDelete").GetBoolean()
        && keyVaultProps.GetProperty("softDeleteRetentionInDays").GetInt32() == 90
        && keyVaultProps.GetProperty("enablePurgeProtection").GetBoolean()
        && keyVaultProps.GetProperty("networkAcls").GetProperty("defaultAction").GetString() == "Deny"
        && keyVaultProps.GetProperty("networkAcls").GetProperty("bypass").GetString() == "None",
        "Compiled ARM Key Vault must enforce RBAC, Disabled publicNetworkAccess, soft-delete/purge protection, and Deny/None networkAcls.");

    // Dedicated VNet + delegated ACA subnet + Private Endpoint subnet + Private DNS Zone + VNet link + Private Endpoint.
    var vnetSubnets = SingleResource("Microsoft.Network/virtualNetworks")
        .GetProperty("properties")
        .GetProperty("subnets")
        .EnumerateArray()
        .ToArray();
    Check(vnetSubnets.Length == 2
        && vnetSubnets[0].GetProperty("properties").GetProperty("delegations")[0]
            .GetProperty("properties").GetProperty("serviceName").GetString() == "Microsoft.App/environments"
        && vnetSubnets[1].GetProperty("properties").GetProperty("privateEndpointNetworkPolicies").GetString() == "Disabled",
        "Compiled ARM VNet must isolate delegated Container Apps subnet and Private Endpoint subnet.");

    var peConnections = SingleResource("Microsoft.Network/privateEndpoints")
        .GetProperty("properties")
        .GetProperty("privateLinkServiceConnections")[0]
        .GetProperty("properties");
    Check(peConnections.GetProperty("privateLinkServiceId").GetString()!.Contains("Microsoft.KeyVault/vaults", StringComparison.Ordinal)
        && peConnections.GetProperty("groupIds").EnumerateArray().Any(g => g.GetString() == "vault"),
        "Compiled ARM Private Endpoint must target Key Vault 'vault' subresource.");

    Check(SingleResource("Microsoft.Network/privateDnsZones").GetProperty("location").GetString() == "global",
        "Compiled ARM Private DNS Zone must be global.");
    Check(!SingleResource("Microsoft.Network/privateDnsZones/virtualNetworkLinks")
        .GetProperty("properties").GetProperty("registrationEnabled").GetBoolean(),
        "Compiled ARM Private DNS VNet link must keep auto-registration disabled.");
    _ = SingleResource("Microsoft.Network/privateEndpoints/privateDnsZoneGroups");
    _ = SingleResource("Microsoft.ManagedIdentity/userAssignedIdentities");

    // Role assignments: ServicePrincipal principalType and strict least-privilege resource scopes (never resource-group-wide).
    var roleAssignments = resources
        .Where(r => string.Equals(r.GetProperty("type").GetString(), "Microsoft.Authorization/roleAssignments", StringComparison.Ordinal))
        .ToArray();
    Check(roleAssignments.Length == 2
        && roleAssignments.All(ra => ra.GetProperty("properties").GetProperty("principalType").GetString() == "ServicePrincipal"),
        "Compiled ARM template must declare exactly two ServicePrincipal role assignments.");

    var kvRoleAssignment = roleAssignments.SingleOrDefault(ra =>
        ra.GetProperty("properties").GetProperty("roleDefinitionId").GetString()!.Contains("keyVaultSecretsUserRoleId", StringComparison.Ordinal));
    Check(kvRoleAssignment.ValueKind == JsonValueKind.Object
        && kvRoleAssignment.TryGetProperty("scope", out var kvScopeEl)
        && kvScopeEl.GetString() == "[resourceId('Microsoft.KeyVault/vaults', variables('keyVaultName'))]",
        "Key Vault Secrets User role assignment must explicitly scope to the Key Vault resource (never resource-group-wide).");

    var acrRoleAssignment = roleAssignments.SingleOrDefault(ra =>
        ra.GetProperty("properties").GetProperty("roleDefinitionId").GetString()!.Contains("acrPullRoleId", StringComparison.Ordinal));
    Check(acrRoleAssignment.ValueKind == JsonValueKind.Object
        && acrRoleAssignment.TryGetProperty("scope", out var acrScopeEl)
        && acrScopeEl.GetString() == "[resourceId('Microsoft.ContainerRegistry/registries', parameters('containerRegistryName'))]",
        "AcrPull role assignment must explicitly scope to the existing Container Registry resource (never resource-group-wide).");

    // Managed Environment VNet binding.
    var caeVnetId = SingleResource("Microsoft.App/managedEnvironments")
        .GetProperty("properties")
        .GetProperty("vnetConfiguration")
        .GetProperty("infrastructureSubnetId")
        .GetString();
    Check(!string.IsNullOrWhiteSpace(caeVnetId) && caeVnetId.Contains("Microsoft.Network/virtualNetworks", StringComparison.Ordinal),
        "Compiled ARM Container Apps Environment must bind to the dedicated VNet infrastructure subnet.");

    // Container App: UserAssigned identity, AcrPull identity registry, HTTPS-only ingress, maxReplicas, probes, env vars, dependsOn.
    var containerApp = SingleResource("Microsoft.App/containerApps");
    Check(containerApp.GetProperty("identity").GetProperty("type").GetString() == "UserAssigned",
        "Compiled ARM Container App must use UserAssigned managed identity.");
    var appConfig = containerApp.GetProperty("properties").GetProperty("configuration");
    Check(!appConfig.TryGetProperty("secrets", out _),
        "Compiled ARM Container App must not embed inline configuration secrets.");
    var ingress = appConfig.GetProperty("ingress");
    Check(!ingress.GetProperty("allowInsecure").GetBoolean()
        && ingress.GetProperty("external").GetBoolean()
        && ingress.GetProperty("targetPort").GetInt32() == 8080,
        "Compiled ARM Container App ingress must enforce HTTPS-only (allowInsecure: false) on port 8080.");
    var registries = appConfig.GetProperty("registries").EnumerateArray().ToArray();
    Check(registries.Length == 1
        && registries[0].GetProperty("identity").GetString()!.Contains("Microsoft.ManagedIdentity/userAssignedIdentities", StringComparison.Ordinal)
        && !registries[0].TryGetProperty("passwordSecretRef", out _),
        "Compiled ARM Container App registry must authenticate via User-Assigned Managed Identity without passwordSecretRef.");

    var appTemplate = containerApp.GetProperty("properties").GetProperty("template");
    var scale = appTemplate.GetProperty("scale");
    Check(scale.GetProperty("minReplicas").GetInt32() == 1
        && scale.GetProperty("maxReplicas").GetString() == "[parameters('maxReplicas')]",
        "Compiled ARM Container App scale must bind minReplicas=1 and maxReplicas parameter.");

    var container = appTemplate.GetProperty("containers")[0];
    var envNames = container.GetProperty("env").EnumerateArray()
        .Select(e => e.GetProperty("name").GetString()!)
        .ToHashSet(StringComparer.Ordinal);
    foreach (var requiredEnv in new[]
    {
        "ASPNETCORE_ENVIRONMENT",
        "JamulaAccelerator__TenantId",
        "JamulaAccelerator__DirectoryTenantId",
        "JamulaAccelerator__ClientId",
        "JamulaAccelerator__Audience",
        "JamulaAccelerator__KeyVaultUri",
        "JamulaAccelerator__Budget__MaxRequestsPerDeployment",
        "JamulaAccelerator__Budget__MaxTotalTokensPerDeployment",
        "JamulaAccelerator__Budget__MaxEstimatedCostUsd",
        "OTEL_EXPORTER_OTLP_ENDPOINT",
        "AZURE_CLIENT_ID"
    })
    {
        Check(envNames.Contains(requiredEnv), $"Compiled ARM Container App must configure '{requiredEnv}'.");
    }

    var probes = container.GetProperty("probes").EnumerateArray().ToArray();
    Check(probes.Any(p => p.GetProperty("type").GetString() == "Liveness" && p.GetProperty("httpGet").GetProperty("path").GetString() == "/alive")
        && probes.Any(p => p.GetProperty("type").GetString() == "Readiness" && p.GetProperty("httpGet").GetProperty("path").GetString() == "/health"),
        "Compiled ARM Container App must declare /alive Liveness and /health Readiness probes.");

    var dependsOn = containerApp.GetProperty("dependsOn").EnumerateArray().Select(d => d.GetString()!).ToArray();
    Check(dependsOn.Any(d => d.Contains("acrPullRoleId", StringComparison.Ordinal))
        && dependsOn.Any(d => d.Contains("keyVaultSecretsUserRoleId", StringComparison.Ordinal))
        && dependsOn.Any(d => d.Contains("privateDnsZoneGroups", StringComparison.Ordinal))
        && dependsOn.Any(d => d.Contains("virtualNetworkLinks", StringComparison.Ordinal)),
        "Compiled ARM Container App must depend on RBAC role assignments and Private DNS/Endpoint resources.");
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

// 3. Verify IaC templates exist, enforce security invariants, and embed zero hardcoded secrets or client tenant GUIDs.
var infraDir = Path.Combine(repoRoot, "accelerator", "infra");
var bicepPath = Path.Combine(infraDir, "main.bicep");
var azureYamlPath = Path.Combine(infraDir, "azure.yaml");
var parametersJsonPath = Path.Combine(infraDir, "main.parameters.json");

var bicep = File.ReadAllText(bicepPath);
var azureYaml = File.ReadAllText(azureYamlPath);
var parametersJson = File.ReadAllText(parametersJsonPath);

var allowedBicepRoleGuids = new HashSet<string>(StringComparer.Ordinal)
{
    KeyVaultSecretsUserRoleGuid,
    AcrPullRoleGuid
};
var emptyGuidAllowlist = new HashSet<string>(StringComparer.Ordinal);

AssertZeroSecretsOrDisallowedGuids(bicep, "accelerator/infra/main.bicep", allowedBicepRoleGuids);
AssertZeroSecretsOrDisallowedGuids(parametersJson, "accelerator/infra/main.parameters.json", emptyGuidAllowlist);
AssertZeroSecretsOrDisallowedGuids(azureYaml, "accelerator/infra/azure.yaml", emptyGuidAllowlist);

Check(bicep.Contains("targetScope = 'resourceGroup'", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.KeyVault/vaults", StringComparison.Ordinal)
    && bicep.Contains("enableRbacAuthorization: true", StringComparison.Ordinal)
    && bicep.Contains("enableSoftDelete: true", StringComparison.Ordinal)
    && bicep.Contains("enablePurgeProtection: true", StringComparison.Ordinal)
    && bicep.Contains("publicNetworkAccess: 'Disabled'", StringComparison.Ordinal)
    && bicep.Contains("defaultAction: 'Deny'", StringComparison.Ordinal)
    && bicep.Contains("bypass: 'None'", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.Network/virtualNetworks", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.Network/privateEndpoints", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.Network/privateDnsZones", StringComparison.Ordinal)
    && bicep.Contains("privatelink.vaultcore.azure.net", StringComparison.Ordinal)
    && bicep.Contains("privateEndpointNetworkPolicies: 'Disabled'", StringComparison.Ordinal)
    && bicep.Contains("vnetConfiguration:", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.ManagedIdentity/userAssignedIdentities", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.ContainerRegistry/registries", StringComparison.Ordinal)
    && bicep.Contains(KeyVaultSecretsUserRoleGuid, StringComparison.Ordinal)
    && bicep.Contains(AcrPullRoleGuid, StringComparison.Ordinal)
    && bicep.Contains("scope: keyVault", StringComparison.Ordinal)
    && bicep.Contains("scope: containerRegistry", StringComparison.Ordinal)
    && bicep.Contains("registries:", StringComparison.Ordinal)
    && bicep.Contains("identity: managedIdentity.id", StringComparison.Ordinal)
    && bicep.Contains("allowInsecure: false", StringComparison.Ordinal)
    && bicep.Contains("param maxReplicas int = 1", StringComparison.Ordinal)
    && bicep.Contains("param otlpEndpoint string = ''", StringComparison.Ordinal)
    && bicep.Contains("Microsoft.App/containerApps", StringComparison.Ordinal)
    && bicep.Contains("JamulaAccelerator__Budget__MaxRequestsPerDeployment", StringComparison.Ordinal)
    && bicep.Contains("JamulaAccelerator__Budget__MaxTotalTokensPerDeployment", StringComparison.Ordinal)
    && bicep.Contains("JamulaAccelerator__Budget__MaxEstimatedCostUsd", StringComparison.Ordinal)
    && bicep.Contains("OTEL_EXPORTER_OTLP_ENDPOINT", StringComparison.Ordinal),
    "Bicep template must provision private VNet/Private Endpoint/Private DNS for RBAC Key Vault, Managed Identity (Key Vault Secrets User + AcrPull), HTTPS-only ingress, single-replica default maxReplicas, budget kill-switch env vars, and opt-in OTel configuration.");

// 4. Parse and validate main.parameters.json placeholders and parameter parity with main.bicep.
using (var paramsDoc = JsonDocument.Parse(parametersJson))
{
    var paramsRoot = paramsDoc.RootElement;
    Check(paramsRoot.GetProperty("$schema").GetString()!.Contains("deploymentParameters.json", StringComparison.Ordinal)
        && paramsRoot.GetProperty("contentVersion").GetString() == "1.0.0.0",
        "main.parameters.json must declare ARM deploymentParameters schema.");

    var expectedPlaceholders = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["environmentName"] = "${AZURE_ENV_NAME}",
        ["location"] = "${AZURE_LOCATION}",
        ["customerTenantId"] = "${JAMULA_CUSTOMER_TENANT_ID}",
        ["entraDirectoryTenantId"] = "${JAMULA_ENTRA_DIRECTORY_TENANT_ID}",
        ["entraClientId"] = "${JAMULA_ENTRA_CLIENT_ID}",
        ["entraAudience"] = "${JAMULA_ENTRA_AUDIENCE}",
        ["containerImage"] = "${JAMULA_ACCELERATOR_IMAGE}",
        ["containerRegistryName"] = "${JAMULA_ACR_NAME}",
        ["containerRegistryServer"] = "${JAMULA_ACR_SERVER}",
        ["otlpEndpoint"] = "${OTEL_EXPORTER_OTLP_ENDPOINT=}"
    };

    var parametersObj = paramsRoot.GetProperty("parameters");
    var actualParamNames = parametersObj.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
    Check(actualParamNames.SetEquals(expectedPlaceholders.Keys),
        "main.parameters.json parameter keys must match expected azd single-tenant placeholders.");

    foreach (var (paramName, expectedValue) in expectedPlaceholders)
    {
        var actualValue = parametersObj.GetProperty(paramName).GetProperty("value").GetString();
        Check(string.Equals(actualValue, expectedValue, StringComparison.Ordinal),
            $"main.parameters.json '{paramName}' must equal '{expectedValue}' (got '{actualValue}').");
        Check(Regex.IsMatch(bicep, $@"(?m)^param\s+{Regex.Escape(paramName)}\s+"),
            $"main.bicep must declare parameter '{paramName}' referenced by main.parameters.json.");
    }
}

// 5. Verify azure.yaml structure and AppHost project reference resolution on disk.
Check(azureYaml.Contains("name: jamula-single-tenant-rag-accelerator", StringComparison.Ordinal)
    && azureYaml.Contains("provider: bicep", StringComparison.Ordinal)
    && azureYaml.Contains("module: main", StringComparison.Ordinal)
    && azureYaml.Contains("host: containerapp", StringComparison.Ordinal)
    && azureYaml.Contains("language: dotnet", StringComparison.Ordinal)
    && azureYaml.Contains("project: ../AppHost/JamulaAccelerator.AppHost.csproj", StringComparison.Ordinal),
    "azure.yaml must configure Bicep main module and containerapp dotnet service pointing to JamulaAccelerator.AppHost.csproj.");
var referencedAppHostCsproj = Path.GetFullPath(Path.Combine(infraDir, "..", "AppHost", "JamulaAccelerator.AppHost.csproj"));
Check(File.Exists(referencedAppHostCsproj), "azure.yaml AppHost project path must exist on disk.");

// 6. Verify graceful fallback when bicep CLI is absent, and run full offline Bicep -> ARM JSON compilation when installed.
var fallbackProbe = TryCompileBicepOffline(bicepPath, allowDiscovery: false);
Check(!fallbackProbe.Available && string.IsNullOrEmpty(fallbackProbe.ArmJson),
    "Offline Bicep helper must gracefully fall back when local bicep CLI is unavailable.");

var compiled = TryCompileBicepOffline(bicepPath);
if (compiled.Available)
{
    VerifyCompiledArmTemplate(compiled.ArmJson, compiled.Diagnostics, allowedBicepRoleGuids);

    // Negative checks: omitted (resource-group-wide) or widened/swapped role assignment scopes must fail closed.
    void ExpectArmInvariantFailure(Action<JsonObject> mutateRoleAssignment, string scenario)
    {
        var clone = JsonNode.Parse(compiled.ArmJson)!.AsObject();
        var resourcesArray = clone["resources"]!.AsArray();
        var firstRoleAssignment = resourcesArray
            .Select(node => node!.AsObject())
            .First(obj => (string?)obj["type"] == "Microsoft.Authorization/roleAssignments");
        mutateRoleAssignment(firstRoleAssignment);

        var rejected = false;
        try
        {
            VerifyCompiledArmTemplate(clone.ToJsonString(), string.Empty, allowedBicepRoleGuids);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Check(rejected, $"VerifyCompiledArmTemplate must reject {scenario}.");
    }

    ExpectArmInvariantFailure(ra => ra.Remove("scope"), "resource-group-wide role assignment missing explicit resource scope");
    ExpectArmInvariantFailure(ra => ra["scope"] = "[resourceGroup().id]", "widened resource-group role assignment scope");

    Console.WriteLine("AppHost Aspire topology and offline Bicep/ARM + azd IaC verification tests passed (compiled ARM + negative scope checks verified).");
}
else
{
    Console.WriteLine($"AppHost Aspire topology and offline Bicep/azd IaC verification tests passed ({compiled.Diagnostics}).");
}

