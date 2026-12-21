using System.Diagnostics;
using System.Text.Json;
using JamulaAccelerator.Authorization;

namespace JamulaAccelerator.Connectors;

public sealed class MicrosoftGraphConnector : ReadOnlyConnectorBase
{
    public const string DefaultProviderId = "m365-graph";
    public const int MaxCatalogPages = 20;

    private readonly string _driveId;
    private readonly string _folderId;

    public MicrosoftGraphConnector(
        OAuthProviderPolicy policy,
        LiveResourceAuthorizer authorizer,
        HttpClient httpClient,
        TimeProvider clock,
        string driveId,
        string folderId = "root",
        IOAuthTokenExchanger? tokenExchanger = null,
        IPkceSessionStore? sessionStore = null)
        : base(policy, authorizer, httpClient, clock, tokenExchanger, sessionStore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driveId);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        _driveId = driveId;
        _folderId = folderId;
    }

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
            ["Sites.Selected", "User.Read"]);
    }

    protected override async ValueTask<IReadOnlyList<ConnectorSourceMetadata>> FetchCatalogAsync(
        ConnectorConnection connection,
        CancellationToken cancellationToken)
    {
        var escapedDrive = Uri.EscapeDataString(_driveId);
        var path = string.Equals(_folderId, "root", StringComparison.Ordinal)
            ? $"/v1.0/drives/{escapedDrive}/root/children"
            : $"/v1.0/drives/{escapedDrive}/items/{Uri.EscapeDataString(_folderId)}/children";

        var origin = HttpClient.BaseAddress;
        if (origin is null || origin.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(origin.UserInfo))
        {
            throw CatalogPagination.Failure(ProviderId, 1, "configured origin is invalid");
        }

        var catalogUri = new Uri(origin, path);
        var requestUri = catalogUri;
        var seenLinks = new HashSet<string>(StringComparer.Ordinal) { catalogUri.AbsoluteUri };
        var results = new List<ConnectorSourceMetadata>();
        for (var page = 1; ; page++)
        {
            var json = await GetBoundedTextAsync(requestUri, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                if (page > 1)
                {
                    throw CatalogPagination.Failure(ProviderId, page, "page response unavailable");
                }

                return [];
            }

            using var document = CatalogPagination.ParsePage(json, ProviderId, page);
            if (!document.RootElement.TryGetProperty("value", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                if (page > 1)
                {
                    throw CatalogPagination.Failure(ProviderId, page, "page response missing value array");
                }

                return [];
            }

            foreach (var item in items.EnumerateArray())
            {
                if (TryParseGraphItem(ProviderId, item, out var metadata))
                {
                    results.Add(metadata);
                }
            }

            if (!document.RootElement.TryGetProperty("@odata.nextLink", out var nextLink))
            {
                return results;
            }

            if (!CatalogPagination.TryGetString(nextLink, out var nextLinkValue)
                || !TryGetGraphContinuation(nextLinkValue, origin, catalogUri, out var nextUri))
            {
                throw CatalogPagination.Failure(ProviderId, page, "continuation URL is invalid");
            }

            if (!seenLinks.Add(nextUri.AbsoluteUri))
            {
                throw CatalogPagination.Failure(ProviderId, page, "continuation URL repeated");
            }

            if (page == MaxCatalogPages)
            {
                throw CatalogPagination.Failure(ProviderId, page, $"page limit of {MaxCatalogPages} exceeded");
            }

            requestUri = nextUri;
        }
    }

    private static bool TryGetGraphContinuation(string? value, Uri origin, Uri catalogUri, out Uri continuation)
    {
        continuation = null!;
        if (string.IsNullOrWhiteSpace(value)
            || value.Contains('#')
            || value.Contains('\\')
            || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || value.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (value.StartsWith('/'))
        {
            if (!Uri.TryCreate(origin, value, out continuation!))
            {
                return false;
            }
        }
        else if (!Uri.TryCreate(value, UriKind.Absolute, out continuation!))
        {
            return false;
        }

        return continuation.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(continuation.UserInfo)
            && !continuation.GetComponents(UriComponents.StrongAuthority, UriFormat.UriEscaped).Contains('@')
            && Uri.Compare(origin, continuation, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            && string.Equals(continuation.AbsolutePath, catalogUri.AbsolutePath, StringComparison.Ordinal);
    }

    protected override async ValueTask<ConnectorSourceMetadata?> FetchMetadataAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken)
    {
        var path = $"/v1.0/drives/{Uri.EscapeDataString(_driveId)}/items/{Uri.EscapeDataString(sourceId)}";
        var json = await GetBoundedTextAsync(new Uri(path, UriKind.Relative), cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return TryParseGraphItem(ProviderId, document.RootElement, out var metadata) ? metadata : null;
    }

    protected override ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        string expectedVersion,
        CancellationToken cancellationToken) =>
        GetBoundedTextAsync(
            new Uri($"/v1.0/drives/{Uri.EscapeDataString(_driveId)}/items/{Uri.EscapeDataString(sourceId)}/content", UriKind.Relative),
            cancellationToken,
            ifMatchVersion: expectedVersion,
            expectedVersion: expectedVersion);

    private static bool TryParseGraphItem(
        string providerId,
        JsonElement item,
        out ConnectorSourceMetadata metadata)
    {
        metadata = null!;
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

        if (string.IsNullOrWhiteSpace(id)
            || string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(eTag)
            || string.IsNullOrWhiteSpace(webUrl)
            || string.IsNullOrWhiteSpace(mime))
        {
            return false;
        }

        metadata = new ConnectorSourceMetadata(providerId, id, name, eTag, webUrl, mime, size, modified);
        return true;
    }
}

public sealed class GoogleDriveConnector(
    OAuthProviderPolicy policy,
    LiveResourceAuthorizer authorizer,
    HttpClient httpClient,
    TimeProvider clock,
    IOAuthTokenExchanger? tokenExchanger = null,
    IPkceSessionStore? sessionStore = null)
    : ReadOnlyConnectorBase(policy, authorizer, httpClient, clock, tokenExchanger, sessionStore)
{
    public const string DefaultProviderId = "google-drive";
    public const string DriveFileScope = "https://www.googleapis.com/auth/drive.file";
    public const int MaxCatalogPages = 20;

    private const string CatalogBasePath =
        "/drive/v3/files?fields=nextPageToken,files(id,name,version,webViewLink,mimeType,size,modifiedTime)&pageSize=50";

    private const string MetadataFields = "id,name,version,webViewLink,mimeType,size,modifiedTime";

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
        var results = new List<ConnectorSourceMetadata>();
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        string? pageToken = null;

        for (var page = 1; ; page++)
        {
            var path = string.IsNullOrEmpty(pageToken)
                ? CatalogBasePath
                : $"{CatalogBasePath}&pageToken={Uri.EscapeDataString(pageToken)}";

            var json = await GetBoundedTextAsync(new Uri(path, UriKind.Relative), cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                if (page > 1)
                {
                    throw CatalogPagination.Failure(ProviderId, page, "page response unavailable");
                }

                return [];
            }

            using var document = CatalogPagination.ParsePage(json, ProviderId, page);
            if (!document.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            {
                if (page > 1)
                {
                    throw CatalogPagination.Failure(ProviderId, page, "page response missing files array");
                }

                return [];
            }

            foreach (var file in files.EnumerateArray())
            {
                if (TryParseDriveFile(ProviderId, file, out var metadata))
                {
                    results.Add(metadata);
                }
            }

            if (!document.RootElement.TryGetProperty("nextPageToken", out var nextProp))
            {
                return results;
            }

            if (!CatalogPagination.TryGetString(nextProp, out var nextToken) || nextToken is null || !IsValidPageToken(nextToken))
            {
                throw CatalogPagination.Failure(ProviderId, page, "continuation token is invalid");
            }

            if (!seenTokens.Add(nextToken))
            {
                throw CatalogPagination.Failure(ProviderId, page, "continuation token repeated");
            }

            if (page == MaxCatalogPages)
            {
                throw CatalogPagination.Failure(ProviderId, page, $"page limit of {MaxCatalogPages} exceeded");
            }

            pageToken = nextToken;
        }
    }

    private static bool IsValidPageToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        for (var i = 0; i < token.Length; i++)
        {
            var c = token[i];
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                return false;
            }

            if (char.IsSurrogate(c))
            {
                if (!char.IsHighSurrogate(c) || i + 1 == token.Length || !char.IsLowSurrogate(token[++i]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    protected override async ValueTask<ConnectorSourceMetadata?> FetchMetadataAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken)
    {
        var json = await GetBoundedTextAsync(
            new Uri($"/drive/v3/files/{Uri.EscapeDataString(sourceId)}?fields={MetadataFields}", UriKind.Relative),
            cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return TryParseDriveFile(ProviderId, document.RootElement, out var metadata) ? metadata : null;
    }

    protected override ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        string expectedVersion,
        CancellationToken cancellationToken) =>
        GetBoundedTextAsync(
            new Uri($"/drive/v3/files/{Uri.EscapeDataString(sourceId)}/revisions/{Uri.EscapeDataString(expectedVersion)}?alt=media", UriKind.Relative),
            cancellationToken,
            expectedVersion: expectedVersion,
            additionalVersionHeader: "X-Drive-Revision");

    private static bool TryParseDriveFile(
        string providerId,
        JsonElement file,
        out ConnectorSourceMetadata metadata)
    {
        metadata = null!;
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

        if (string.IsNullOrWhiteSpace(id)
            || string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(version)
            || string.IsNullOrWhiteSpace(link)
            || string.IsNullOrWhiteSpace(mime))
        {
            return false;
        }

        metadata = new ConnectorSourceMetadata(providerId, id, name, version, link, mime, size, modified);
        return true;
    }
}

public sealed class BoxConnector(
    OAuthProviderPolicy policy,
    LiveResourceAuthorizer authorizer,
    HttpClient httpClient,
    TimeProvider clock,
    IOAuthTokenExchanger? tokenExchanger = null,
    IPkceSessionStore? sessionStore = null)
    : ReadOnlyConnectorBase(policy, authorizer, httpClient, clock, tokenExchanger, sessionStore)
{
    public const string DefaultProviderId = "box";

    private const string BoxFields = "id,type,name,etag,size,modified_at,file_version";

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
        var json = await GetBoundedTextAsync(
            new Uri($"/2.0/folders/0/items?fields={BoxFields}", UriKind.Relative),
            cancellationToken).ConfigureAwait(false);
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
            if (TryParseBoxFile(ProviderId, entry, out var metadata))
            {
                results.Add(metadata);
            }
        }

        return results;
    }

    protected override async ValueTask<ConnectorSourceMetadata?> FetchMetadataAsync(
        ConnectorConnection connection,
        string sourceId,
        CancellationToken cancellationToken)
    {
        var json = await GetBoundedTextAsync(
            new Uri($"/2.0/files/{Uri.EscapeDataString(sourceId)}?fields={BoxFields}", UriKind.Relative),
            cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return TryParseBoxFile(ProviderId, document.RootElement, out var metadata) ? metadata : null;
    }

    protected override ValueTask<string?> FetchContentAsync(
        ConnectorConnection connection,
        string sourceId,
        string expectedVersion,
        CancellationToken cancellationToken) =>
        GetBoundedTextAsync(
            new Uri($"/2.0/files/{Uri.EscapeDataString(sourceId)}/content?version={Uri.EscapeDataString(expectedVersion)}", UriKind.Relative),
            cancellationToken,
            ifMatchVersion: expectedVersion,
            expectedVersion: expectedVersion,
            requireAllowedContentType: true);

    private static bool TryParseBoxFile(
        string providerId,
        JsonElement entry,
        out ConnectorSourceMetadata metadata)
    {
        metadata = null!;
        var type = entry.TryGetProperty("type", out var typeProp) ? typeProp.GetString() : null;
        if (!string.IsNullOrWhiteSpace(type) && !string.Equals(type, "file", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var id = entry.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        var name = entry.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
        var version = entry.TryGetProperty("file_version", out var fvProp)
            && fvProp.ValueKind == JsonValueKind.Object
            && fvProp.TryGetProperty("id", out var fvIdProp)
            && !string.IsNullOrWhiteSpace(fvIdProp.GetString())
            ? fvIdProp.GetString()
            : (entry.TryGetProperty("etag", out var tagProp) ? tagProp.GetString() : null);
        var size = entry.TryGetProperty("size", out var sizeProp) && sizeProp.TryGetInt64(out var parsedSize) ? parsedSize : -1L;
        var modified = entry.TryGetProperty("modified_at", out var modProp) && modProp.TryGetDateTimeOffset(out var parsedMod)
            ? parsedMod
            : DateTimeOffset.MinValue;

        if (string.IsNullOrWhiteSpace(id)
            || string.IsNullOrWhiteSpace(name)
            || string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        var mime = InferSupportedMimeType(name);
        if (mime is null)
        {
            return false;
        }

        var canonicalUri = $"https://app.box.com/file/{Uri.EscapeDataString(id)}";
        metadata = new ConnectorSourceMetadata(providerId, id, name, version, canonicalUri, mime, size, modified);
        return true;
    }

    internal static string? InferSupportedMimeType(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".txt" => "text/plain",
            ".md" => "text/markdown",
            ".csv" => "text/csv",
            ".json" => "application/json",
            _ => null
        };
}

internal static class CatalogPagination
{
    public static bool TryGetString(JsonElement value, out string? text)
    {
        text = null;
        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            text = value.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static JsonDocument ParsePage(string json, string provider, int page)
    {
        try
        {
            var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
        }
        catch (JsonException)
        {
            // Provider data can contain private values; do not retain the parser exception.
        }

        throw Failure(provider, page, "page response is invalid");
    }

    public static InvalidOperationException Failure(string provider, int page, string reason)
    {
        var message = $"Connector {provider} catalog page {page}: {reason}.";
        Trace.TraceWarning(message);
        return new InvalidOperationException(message);
    }
}
