using System.Text.Json;
using JamulaAccelerator.Authorization;

namespace JamulaAccelerator.Connectors;

public sealed class MicrosoftGraphConnector(
    OAuthProviderPolicy policy,
    LiveResourceAuthorizer authorizer,
    HttpClient httpClient,
    TimeProvider clock)
    : ReadOnlyConnectorBase(policy, authorizer, httpClient, clock)
{
    public const string DefaultProviderId = "m365-graph";

    public static OAuthProviderPolicy CreateDefaultPolicy(
        Guid directoryTenantId,
        IEnumerable<string> allowedRedirectUris)
    {
        if (directoryTenantId == Guid.Empty)
        {
            throw new ArgumentException("Directory tenant ID must not be empty.", nameof(directoryTenantId));
        }

        return new OAuthProviderPolicy(
            DefaultProviderId,
            $"https://login.microsoftonline.com/{directoryTenantId:D}/v2.0",
            $"https://login.microsoftonline.com/{directoryTenantId:D}/oauth2/v2.0/authorize",
            allowedRedirectUris,
            ["Files.Read.Selected", "Sites.Selected", "User.Read"]);
    }

    protected override async ValueTask<IReadOnlyList<ConnectorSourceMetadata>> FetchCatalogAsync(
        ConnectorConnection connection,
        CancellationToken cancellationToken)
    {
        var json = await GetBoundedTextAsync(new Uri("/v1.0/drives/items", UriKind.Relative), cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("value", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<ConnectorSourceMetadata>();
        foreach (var item in items.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            var name = item.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            var eTag = item.TryGetProperty("eTag", out var tagProp) ? tagProp.GetString() : null;
            var webUrl = item.TryGetProperty("webUrl", out var urlProp) ? urlProp.GetString() : null;
            var size = item.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var parsedSize) ? parsedSize : -1L;
            var modified = item.TryGetProperty("lastModifiedDateTime", out var modProp) && modProp.TryGetDateTimeOffset(out var parsedMod)
                ? parsedMod
                : DateTimeOffset.MinValue;
            var mime = item.TryGetProperty("file", out var fileProp)
                && fileProp.ValueKind == JsonValueKind.Object
                && fileProp.TryGetProperty("mimeType", out var mimeProp)
                ? mimeProp.GetString()
                : null;

            if (!string.IsNullOrWhiteSpace(id)
                && !string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(eTag)
                && !string.IsNullOrWhiteSpace(webUrl)
                && !string.IsNullOrWhiteSpace(mime))
            {
                results.Add(new ConnectorSourceMetadata(ProviderId, id, name, eTag, webUrl, mime, size, modified));
            }
        }

        return results;
    }

    protected override ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken) =>
        GetBoundedTextAsync(
            new Uri($"/v1.0/drives/items/{Uri.EscapeDataString(sourceId)}/content", UriKind.Relative),
            cancellationToken);
}

public sealed class GoogleDriveConnector(
    OAuthProviderPolicy policy,
    LiveResourceAuthorizer authorizer,
    HttpClient httpClient,
    TimeProvider clock)
    : ReadOnlyConnectorBase(policy, authorizer, httpClient, clock)
{
    public const string DefaultProviderId = "google-drive";
    public const string DriveFileScope = "https://www.googleapis.com/auth/drive.file";

    public static OAuthProviderPolicy CreateDefaultPolicy(IEnumerable<string> allowedRedirectUris) =>
        new(
            DefaultProviderId,
            "https://accounts.google.com",
            "https://accounts.google.com/o/oauth2/v2/auth",
            allowedRedirectUris,
            [DriveFileScope]);

    protected override async ValueTask<IReadOnlyList<ConnectorSourceMetadata>> FetchCatalogAsync(
        ConnectorConnection connection,
        CancellationToken cancellationToken)
    {
        var json = await GetBoundedTextAsync(
            new Uri("/drive/v3/files?fields=files(id,name,version,webViewLink,mimeType,size,modifiedTime)", UriKind.Relative),
            cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<ConnectorSourceMetadata>();
        foreach (var file in files.EnumerateArray())
        {
            var id = file.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            var name = file.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            var version = file.TryGetProperty("version", out var verProp) ? verProp.GetString() : null;
            var link = file.TryGetProperty("webViewLink", out var linkProp) ? linkProp.GetString() : null;
            var mime = file.TryGetProperty("mimeType", out var mimeProp) ? mimeProp.GetString() : null;
            var size = file.TryGetProperty("size", out var sizeProp)
                && long.TryParse(sizeProp.ValueKind == JsonValueKind.String ? sizeProp.GetString() : sizeProp.GetRawText(), out var parsedSize)
                ? parsedSize
                : -1L;
            var modified = file.TryGetProperty("modifiedTime", out var modProp) && modProp.TryGetDateTimeOffset(out var parsedMod)
                ? parsedMod
                : DateTimeOffset.MinValue;

            if (!string.IsNullOrWhiteSpace(id)
                && !string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(version)
                && !string.IsNullOrWhiteSpace(link)
                && !string.IsNullOrWhiteSpace(mime))
            {
                results.Add(new ConnectorSourceMetadata(ProviderId, id, name, version, link, mime, size, modified));
            }
        }

        return results;
    }

    protected override ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken) =>
        GetBoundedTextAsync(
            new Uri($"/drive/v3/files/{Uri.EscapeDataString(sourceId)}?alt=media", UriKind.Relative),
            cancellationToken);
}

public sealed class BoxConnector(
    OAuthProviderPolicy policy,
    LiveResourceAuthorizer authorizer,
    HttpClient httpClient,
    TimeProvider clock)
    : ReadOnlyConnectorBase(policy, authorizer, httpClient, clock)
{
    public const string DefaultProviderId = "box";

    public static OAuthProviderPolicy CreateDefaultPolicy(IEnumerable<string> allowedRedirectUris) =>
        new(
            DefaultProviderId,
            "https://account.box.com",
            "https://account.box.com/api/oauth2/authorize",
            allowedRedirectUris,
            ["root_readonly", "item_preview"]);

    protected override async ValueTask<IReadOnlyList<ConnectorSourceMetadata>> FetchCatalogAsync(
        ConnectorConnection connection,
        CancellationToken cancellationToken)
    {
        var json = await GetBoundedTextAsync(new Uri("/2.0/folders/0/items", UriKind.Relative), cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<ConnectorSourceMetadata>();
        foreach (var entry in entries.EnumerateArray())
        {
            var id = entry.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            var name = entry.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            var etag = entry.TryGetProperty("etag", out var tagProp) ? tagProp.GetString() : null;
            var mime = entry.TryGetProperty("mime_type", out var mimeProp) ? mimeProp.GetString() : null;
            var size = entry.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var parsedSize) ? parsedSize : -1L;
            var modified = entry.TryGetProperty("modified_at", out var modProp) && modProp.TryGetDateTimeOffset(out var parsedMod)
                ? parsedMod
                : DateTimeOffset.MinValue;
            var url = entry.TryGetProperty("shared_link", out var linkObj)
                && linkObj.ValueKind == JsonValueKind.Object
                && linkObj.TryGetProperty("url", out var urlProp)
                ? urlProp.GetString()
                : null;

            if (!string.IsNullOrWhiteSpace(id)
                && !string.IsNullOrWhiteSpace(name)
                && !string.IsNullOrWhiteSpace(etag)
                && !string.IsNullOrWhiteSpace(url)
                && !string.IsNullOrWhiteSpace(mime))
            {
                results.Add(new ConnectorSourceMetadata(ProviderId, id, name, etag, url, mime, size, modified));
            }
        }

        return results;
    }

    protected override ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken) =>
        GetBoundedTextAsync(
            new Uri($"/2.0/files/{Uri.EscapeDataString(sourceId)}/content", UriKind.Relative),
            cancellationToken);
}
