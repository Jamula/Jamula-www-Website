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
using OpenTelemetry;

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

// 2. Reject insecure non-loopback HTTP OTLP endpoint, allow HTTPS or loopback, allow offline unset.
ExpectThrows<InvalidOperationException>(() =>
{
    var badBuilder = WebApplication.CreateBuilder();
    badBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://collector.external.example:4317"
    });
    badBuilder.AddJamulaServiceDefaults();
}, "Plain HTTP external OTLP endpoint must fail closed.");

var httpsOtlpBuilder = WebApplication.CreateBuilder();
httpsOtlpBuilder.Logging.ClearProviders();
httpsOtlpBuilder.AddJamulaServiceDefaults(options =>
{
    options.OtlpEndpoint = "https://otlp.client.internal:4317";
});
await using (var httpsApp = httpsOtlpBuilder.Build())
{
    Check(httpsApp.Services.GetRequiredService<OperationTelemetry>() is not null, "OperationTelemetry must be registered.");
}

// 3. Offline WebApplication with ServiceDefaults, health probes, and content-suppressed security headers.
var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
builder.AddJamulaServiceDefaults();

await using var app = builder.Build();
app.UseContentSuppressedSecurityHeaders();
app.MapJamulaDefaultEndpoints();
app.MapGet("/ping", () =>
{
    var baggageCount = Baggage.Current.Count;
    return new { ok = true, baggageCount };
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

    var ping = await client.GetStringAsync("/ping");
    Check(ping.Contains("\"baggageCount\":0", StringComparison.Ordinal), "Ambient OpenTelemetry baggage must be cleared per request.");
}
finally
{
    await app.StopAsync();
}

Console.WriteLine("ServiceDefaults content-suppressed OpenTelemetry, OTLP guard, and health checks passed.");
