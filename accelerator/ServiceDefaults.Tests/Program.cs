using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using JamulaAccelerator.ServiceDefaults;
using JamulaAccelerator.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException($"Check failed: {message}");
    }
}

void ExpectThrows<T>(Action action, string message) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name}: {message}");
}

// 1. ContentSuppressingActivityProcessor strips sensitive tags, query strings, and baggage.
var processor = new ContentSuppressingActivityProcessor();
Check(!ContentSuppressingActivityProcessor.IsBlockedTag(""), "Empty tag is not blocked.");
Check(ContentSuppressingActivityProcessor.IsBlockedTag("prompt"), "Exact prompt tag must be blocked.");
Check(ContentSuppressingActivityProcessor.IsBlockedTag("gen_ai.prompt.0"), "Prefix gen_ai.prompt must be blocked.");
Check(ContentSuppressingActivityProcessor.IsBlockedTag("http.request.header.authorization"), "Header tags must be blocked.");
Check(!ContentSuppressingActivityProcessor.IsBlockedTag("outcome"), "Outcome tag must remain allowed.");
Check(ContentSuppressingActivityProcessor.StripQueryAndFragment("") == "", "Empty URL remains empty.");
Check(ContentSuppressingActivityProcessor.StripQueryAndFragment("https://example.test/api") == "https://example.test/api",
    "URL without query remains unchanged.");
Check(ContentSuppressingActivityProcessor.StripQueryAndFragment("https://example.test/api?token=abc#frag") == "https://example.test/api",
    "Query and fragment must be stripped.");

ExpectThrows<ArgumentNullException>(() => processor.OnEnd(null!), "OnEnd(null) must throw.");

using (var activity = new Activity("test.span").Start())
{
    activity.SetTag("outcome", "success");
    activity.SetTag("prompt", "secret prompt text");
    activity.SetTag("gen_ai.completion", "secret answer");
    activity.SetTag("url.query", "?code=secret");
    activity.SetTag("url.full", "https://api.example.test/v1/query?q=confidential#top");
    activity.SetBaggage("tenant_secret", "do-not-export");

    processor.OnEnd(activity);

    Check(activity.GetTagItem("outcome")?.ToString() == "success", "Allowed outcome tag must be preserved.");
    Check(activity.GetTagItem("prompt") is null, "Prompt tag must be stripped.");
    Check(activity.GetTagItem("gen_ai.completion") is null, "GenAI completion tag must be stripped.");
    Check(activity.GetTagItem("url.query") is null, "url.query must be stripped.");
    Check(activity.GetTagItem("url.full")?.ToString() == "https://api.example.test/v1/query", "url.full query must be stripped.");
    Check(!activity.Baggage.Any(), "Activity baggage must be cleared.");
}

// 1b. ContentSuppressingLogProcessor direct guards and allowlist checks.
var logProcessor = new ContentSuppressingLogProcessor();
ExpectThrows<ArgumentNullException>(() => logProcessor.OnEnd(null!), "LogProcessor.OnEnd(null) must throw.");
Check(!ContentSuppressingLogProcessor.IsAllowedAttribute(""), "Empty log attribute must not be allowed.");
Check(ContentSuppressingLogProcessor.IsAllowedAttribute("outcome"), "Outcome log attribute must be allowed.");
Check(!ContentSuppressingLogProcessor.IsAllowedAttribute("QueryString"), "QueryString log attribute must not be allowed.");
Check(!ContentSuppressingLogProcessor.IsAllowedAttribute("prompt"), "Prompt log attribute must not be allowed.");

// 2. Reject insecure non-loopback HTTP OTLP endpoints (common and signal-specific) and invalid schemes/URIs.
ExpectThrows<InvalidOperationException>(() =>
{
    var badBuilder = WebApplication.CreateBuilder();
    badBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://collector.external.example:4317"
    });
    badBuilder.AddJamulaServiceDefaults();
}, "Plain HTTP external OTLP endpoint must fail closed.");

ExpectThrows<InvalidOperationException>(() =>
{
    var badTracesBuilder = WebApplication.CreateBuilder();
    badTracesBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://otlp.client.internal:4317",
        ["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = "http://external.example:4318/v1/traces"
    });
    badTracesBuilder.AddJamulaServiceDefaults();
}, "Safe common endpoint with insecure OTEL_EXPORTER_OTLP_TRACES_ENDPOINT must fail closed.");

ExpectThrows<InvalidOperationException>(() =>
{
    var badMetricsBuilder = WebApplication.CreateBuilder();
    badMetricsBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://otlp.client.internal:4317",
        ["OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"] = "http://external.example:4318/v1/metrics"
    });
    badMetricsBuilder.AddJamulaServiceDefaults();
}, "Safe common endpoint with insecure OTEL_EXPORTER_OTLP_METRICS_ENDPOINT must fail closed.");

ExpectThrows<InvalidOperationException>(() =>
{
    var badLogsBuilder = WebApplication.CreateBuilder();
    badLogsBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"] = "http://external.example:4318/v1/logs"
    });
    badLogsBuilder.AddJamulaServiceDefaults();
}, "Insecure OTEL_EXPORTER_OTLP_LOGS_ENDPOINT must fail closed even when common endpoint is unset.");

ExpectThrows<InvalidOperationException>(() =>
{
    var badSchemeBuilder = WebApplication.CreateBuilder();
    badSchemeBuilder.AddJamulaServiceDefaults(options =>
    {
        options.OtlpTracesEndpoint = "ftp://localhost:4318/v1/traces";
    });
}, "Non-HTTP/HTTPS scheme on loopback must fail closed.");

ExpectThrows<InvalidOperationException>(() =>
{
    var malformedBuilder = WebApplication.CreateBuilder();
    malformedBuilder.AddJamulaServiceDefaults(options =>
    {
        options.OtlpEndpoint = "not-a-valid-uri";
    });
}, "Malformed OTLP URI must fail closed.");

ExpectThrows<InvalidOperationException>(() =>
{
    var directBuilder = WebApplication.CreateBuilder();
    directBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = "http://external.example:4318/v1/traces"
    });
    directBuilder.ConfigureContentSuppressedOpenTelemetry(new ServiceDefaultsOptions
    {
        OtlpEndpoint = "https://otlp.client.internal:4317"
    });
}, "Direct ConfigureContentSuppressedOpenTelemetry must still reject insecure signal-specific config overrides.");

// Valid programmatic common + signal-specific endpoints explicitly configure each signal's OTLP exporter.
var httpsOtlpBuilder = WebApplication.CreateBuilder();
httpsOtlpBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
{
    ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf"
});
httpsOtlpBuilder.Logging.ClearProviders();
httpsOtlpBuilder.AddJamulaServiceDefaults(options =>
{
    options.OtlpEndpoint = "https://otlp.client.internal:4317";
    options.OtlpTracesEndpoint = "https://traces.client.internal:4318/v1/traces";
    options.OtlpMetricsEndpoint = "http://127.0.0.1:4318/v1/metrics";
});
await using (var httpsApp = httpsOtlpBuilder.Build())
{
    Check(httpsApp.Services.GetRequiredService<OperationTelemetry>() is not null, "OperationTelemetry must be registered.");
    Check(httpsApp.Services.GetRequiredService<TracerProvider>() is not null, "TracerProvider must resolve.");
    Check(httpsApp.Services.GetRequiredService<MeterProvider>() is not null, "MeterProvider must resolve.");
    Check(httpsApp.Services.GetRequiredService<ILoggerFactory>() is not null, "ILoggerFactory must resolve.");

    var otlpOptions = httpsApp.Services.GetRequiredService<IOptionsMonitor<OtlpExporterOptions>>();
    Check(otlpOptions.Get("traces").Endpoint == new Uri("https://traces.client.internal:4318/v1/traces"),
        "Traces exporter must receive its validated signal-specific endpoint.");
    Check(otlpOptions.Get("traces").Protocol == OtlpExportProtocol.HttpProtobuf,
        "Named traces exporter must preserve configured OTLP protocol.");
    Check(otlpOptions.Get("metrics").Endpoint == new Uri("http://127.0.0.1:4318/v1/metrics"),
        "Metrics exporter must receive its validated loopback HTTP endpoint.");
    Check(otlpOptions.Get("logs").Endpoint == new Uri("https://otlp.client.internal:4317"),
        "Logs exporter must inherit the validated programmatic common endpoint.");
}

// 3. Offline WebApplication with ServiceDefaults, health probes, security headers, and exported log sanitization.
const string promptCanary = "CANARY_PROMPT_SECRET_991";
const string queryCanary = "CANARY_QUERY_SECRET_882";
const string httpQueryCanary = "CANARY_HTTP_QUERY_SECRET_773";
const string bodyCanary = "CANARY_RAW_BODY_SECRET_664";
const string exceptionCanary = "CANARY_EXCEPTION_SECRET_555";
const string unhandledExceptionCanary = "CANARY_UNHANDLED_EXCEPTION_446";
const string scopeCanary = "CANARY_SCOPE_SECRET_337";

var exportedLogs = new ConcurrentQueue<ExportedLogSnapshot>();
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(LogLevel.Information);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
builder.AddJamulaServiceDefaults();
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.AddProcessor(new SimpleLogRecordExportProcessor(new InMemoryLogRecordExporter(exportedLogs)));
});

await using var app = builder.Build();
app.UseContentSuppressedSecurityHeaders();
app.MapJamulaDefaultEndpoints();
app.MapGet("/ping", () =>
{
    var baggageCount = Baggage.Current.Count;
    return new { ok = true, baggageCount };
});
app.MapGet("/boom", () =>
{
    throw new InvalidOperationException(unhandledExceptionCanary);
});

await app.StartAsync();
try
{
    var baseAddress = app.Services.GetRequiredService<IServer>()
        .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };

    var health = await client.GetAsync("/health");
    Check(health.StatusCode == HttpStatusCode.OK, "Health endpoint should return 200.");
    Check(health.Headers.CacheControl?.NoStore == true, "Cache-Control no-store must be set.");
    Check(health.Headers.GetValues("X-Content-Type-Options").Single() == "nosniff", "nosniff header must be set.");
    Check(health.Headers.GetValues("Referrer-Policy").Single() == "no-referrer", "Referrer-Policy must be set.");
    Check(health.Headers.GetValues("Content-Security-Policy").Single().Contains("default-src 'none'", StringComparison.Ordinal),
        "CSP header must be set.");

    var alive = await client.GetAsync("/alive");
    Check(alive.StatusCode == HttpStatusCode.OK, "Aliveness endpoint should return 200.");

    var ping = await client.GetStringAsync($"/ping?secret={httpQueryCanary}");
    Check(ping.Contains("\"baggageCount\":0", StringComparison.Ordinal), "Ambient OpenTelemetry baggage must be cleared per request.");

    var boom = await client.GetAsync($"/boom?secret={httpQueryCanary}");
    Check(boom.StatusCode == HttpStatusCode.InternalServerError, "Boom endpoint should return 500.");

    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("JamulaAccelerator.Test");
    using (logger.BeginScope(new Dictionary<string, object> { ["secret"] = scopeCanary }))
    {
        logger.LogInformation(
            new EventId(1001, "PromptHandled"),
            "Prompt {prompt} query {QueryString} outcome {outcome} status {status_code}",
            promptCanary,
            $"?q={queryCanary}",
            "denied?extra=1",
            403);
        logger.LogWarning(new EventId(1002, "RawBody"), bodyCanary);
        logger.LogError(
            new EventId(1003, "ConnectorFailed"),
            new InvalidOperationException(exceptionCanary),
            "Connector failed for {prompt} with {operation}",
            promptCanary,
            "sync");
        logger.LogError(
            new EventId(1004, "ExplicitExceptionType"),
            new InvalidOperationException(exceptionCanary),
            "Explicit {exception.type}",
            "CustomError");
        logger.Log(
            LogLevel.Information,
            new EventId(1005, "CustomState"),
            promptCanary,
            null,
            static (state, _) => state);
    }
}
finally
{
    await app.StopAsync();
}

var snapshots = exportedLogs.ToArray();
Check(snapshots.Length >= 5, $"Expected exported log records to be captured, saw {snapshots.Length}.");

string[] canaries =
[
    promptCanary,
    queryCanary,
    httpQueryCanary,
    bodyCanary,
    exceptionCanary,
    unhandledExceptionCanary,
    scopeCanary
];

foreach (var record in snapshots)
{
    Check(record.Body is null, $"Exported log Body must be null (category {record.CategoryName}).");
    Check(record.FormattedMessage is null, $"Exported log FormattedMessage must be null (category {record.CategoryName}).");
    Check(record.ExceptionText is null, $"Exported log Exception must be null (category {record.CategoryName}).");
    Check(record.ScopeCount == 0, $"Exported log Scopes must be empty (category {record.CategoryName}).");

    foreach (var attr in record.Attributes)
    {
        Check(ContentSuppressingLogProcessor.IsAllowedAttribute(attr.Key),
            $"Unallowed attribute '{attr.Key}' leaked in category {record.CategoryName}.");
        foreach (var canary in canaries)
        {
            Check(attr.Value is null || !attr.Value.Contains(canary, StringComparison.Ordinal),
                $"Canary '{canary}' leaked in attribute '{attr.Key}' of category {record.CategoryName}.");
        }
    }
}

var promptHandledRecord = snapshots.Single(r => r.CategoryName == "JamulaAccelerator.Test" && r.EventId.Id == 1001);
Check(promptHandledRecord.Attributes.Any(a => a.Key == "outcome" && a.Value == "denied"),
    "Allowed outcome attribute must be preserved and stripped of query strings.");
Check(promptHandledRecord.Attributes.Any(a => a.Key == "status_code" && a.Value == "403"),
    "Allowed non-string scalar attribute must be preserved.");

var connectorFailedRecord = snapshots.Single(r => r.CategoryName == "JamulaAccelerator.Test" && r.EventId.Id == 1003);
Check(connectorFailedRecord.Attributes.Any(a => a.Key == "exception.type" && a.Value == nameof(InvalidOperationException)),
    "Exception type name without message must be preserved.");
Check(connectorFailedRecord.Attributes.Any(a => a.Key == "operation" && a.Value == "sync"),
    "Allowed operation attribute must be preserved on error logs.");

var explicitExceptionTypeRecord = snapshots.Single(r => r.CategoryName == "JamulaAccelerator.Test" && r.EventId.Id == 1004);
Check(explicitExceptionTypeRecord.Attributes.Count(a => string.Equals(a.Key, "exception.type", StringComparison.OrdinalIgnoreCase)) == 1,
    "Existing exception.type attribute must not be duplicated.");

Check(snapshots.Any(r => r.CategoryName == "Microsoft.AspNetCore.Hosting.Diagnostics"),
    "ASP.NET Core request-start/end log records must be captured and verified for query-string suppression.");
Check(snapshots.Any(r => r.CategoryName is not null
        && r.CategoryName.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)
        && r.Attributes.Any(a => a.Key == "exception.type" && a.Value == nameof(InvalidOperationException))),
    "ASP.NET Core unhandled exception log record must be captured and stripped of exception messages.");

Console.WriteLine("ServiceDefaults content-suppressed OpenTelemetry, OTLP guard, and health checks passed.");

internal sealed record ExportedLogSnapshot(
    string? CategoryName,
    EventId EventId,
    string? Body,
    string? FormattedMessage,
    string? ExceptionText,
    int ScopeCount,
    IReadOnlyList<KeyValuePair<string, string?>> Attributes);

internal sealed class InMemoryLogRecordExporter(ConcurrentQueue<ExportedLogSnapshot> sink) : BaseExporter<LogRecord>
{
    public override ExportResult Export(in Batch<LogRecord> batch)
    {
        foreach (var record in batch)
        {
            var attrs = new List<KeyValuePair<string, string?>>();
            if (record.Attributes is not null)
            {
                foreach (var kv in record.Attributes)
                {
                    attrs.Add(new KeyValuePair<string, string?>(kv.Key, kv.Value?.ToString()));
                }
            }

            var scopes = new List<string>();
            record.ForEachScope(static (scope, list) =>
            {
                foreach (var kv in scope)
                {
                    list.Add($"{kv.Key}={kv.Value}");
                }
            }, scopes);

            sink.Enqueue(new ExportedLogSnapshot(
                record.CategoryName,
                record.EventId,
                record.Body,
                record.FormattedMessage,
                record.Exception?.ToString(),
                scopes.Count,
                attrs));
        }

        return ExportResult.Success;
    }
}
