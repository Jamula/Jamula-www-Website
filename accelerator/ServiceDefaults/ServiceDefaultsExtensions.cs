using System.Diagnostics;
using JamulaAccelerator.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace JamulaAccelerator.ServiceDefaults;

public sealed class ServiceDefaultsOptions
{
    public string HealthEndpointPath { get; set; } = "/health";
    public string AlivenessEndpointPath { get; set; } = "/alive";
    public string? OtlpEndpoint { get; set; }
    public string? OtlpTracesEndpoint { get; set; }
    public string? OtlpMetricsEndpoint { get; set; }
    public string? OtlpLogsEndpoint { get; set; }
}

/// <summary>
/// Strips query strings, user/prompt content, credentials, and ambient baggage from exported spans.
/// </summary>
public sealed class ContentSuppressingActivityProcessor : BaseProcessor<Activity>
{
    private static readonly string[] BlockedTagPrefixes =
    [
        "gen_ai.prompt",
        "gen_ai.completion",
        "gen_ai.content",
        "http.request.header",
        "http.response.header",
        "db.statement",
        "enduser.",
        "user."
    ];

    private static readonly HashSet<string> BlockedExactTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "url.query",
        "http.query",
        "authorization",
        "cookie",
        "prompt",
        "question",
        "answer",
        "content",
        "excerpt",
        "query",
        "token",
        "secret",
        "email"
    };

    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var tagsToClear = new List<string>();
        string? sanitizedUrl = null;
        foreach (var tag in data.TagObjects)
        {
            if (IsBlockedTag(tag.Key))
            {
                tagsToClear.Add(tag.Key);
            }
            else if (string.Equals(tag.Key, "url.full", StringComparison.OrdinalIgnoreCase)
                && tag.Value is string rawUrl)
            {
                sanitizedUrl = StripQueryAndFragment(rawUrl);
            }
        }

        foreach (var key in tagsToClear)
        {
            data.SetTag(key, null);
        }

        if (sanitizedUrl is not null)
        {
            data.SetTag("url.full", sanitizedUrl);
        }

        foreach (var baggage in data.Baggage.ToArray())
        {
            data.SetBaggage(baggage.Key, null);
        }
    }

    public static bool IsBlockedTag(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (BlockedExactTags.Contains(key))
        {
            return true;
        }

        foreach (var prefix in BlockedTagPrefixes)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string StripQueryAndFragment(string rawUrl)
    {
        if (string.IsNullOrEmpty(rawUrl))
        {
            return rawUrl;
        }

        var cut = rawUrl.IndexOfAny(['?', '#']);
        return cut >= 0 ? rawUrl[..cut] : rawUrl;
    }
}

/// <summary>
/// Strips log bodies, formatted messages, exceptions, and non-allowlisted structured attributes
/// from exported OpenTelemetry log records.
/// </summary>
public sealed class ContentSuppressingLogProcessor : BaseProcessor<LogRecord>
{
    private static readonly HashSet<string> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "outcome",
        "operation",
        "component",
        "provider",
        "status_code",
        "http.request.method",
        "http.response.status_code",
        "error.type",
        "exception.type"
    };

    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var exceptionType = data.Exception?.GetType().Name;
        data.Body = null;
        data.FormattedMessage = null;
        data.Exception = null;

        List<KeyValuePair<string, object?>>? sanitized = null;
        if (data.Attributes is not null)
        {
            foreach (var attribute in data.Attributes)
            {
                if (!IsAllowedAttribute(attribute.Key))
                {
                    continue;
                }

                var value = attribute.Value is string text
                    ? ContentSuppressingActivityProcessor.StripQueryAndFragment(text)
                    : attribute.Value;
                sanitized ??= [];
                sanitized.Add(new KeyValuePair<string, object?>(attribute.Key, value));
            }
        }

        if (exceptionType is not null
            && (sanitized is null || !sanitized.Any(pair => string.Equals(pair.Key, "exception.type", StringComparison.OrdinalIgnoreCase))))
        {
            sanitized ??= [];
            sanitized.Add(new KeyValuePair<string, object?>("exception.type", exceptionType));
        }

        data.Attributes = sanitized;
    }

    public static bool IsAllowedAttribute(string key) =>
        !string.IsNullOrWhiteSpace(key) && AllowedAttributes.Contains(key);
}

public static class ServiceDefaultsExtensions
{
    public static TBuilder AddJamulaServiceDefaults<TBuilder>(
        this TBuilder builder,
        Action<ServiceDefaultsOptions>? configure = null)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new ServiceDefaultsOptions
        {
            OtlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"],
            OtlpTracesEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"],
            OtlpMetricsEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"],
            OtlpLogsEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"]
        };
        configure?.Invoke(options);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<OperationTelemetry>();

        builder.ConfigureContentSuppressedOpenTelemetry(options);
        builder.AddDefaultHealthChecks();
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        return builder;
    }

    public static TBuilder ConfigureContentSuppressedOpenTelemetry<TBuilder>(
        this TBuilder builder,
        ServiceDefaultsOptions options)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        var commonEndpoint = ValidateOptionalOtlpEndpoint(
            FirstNonEmpty(options.OtlpEndpoint, builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]),
            "OTEL_EXPORTER_OTLP_ENDPOINT");
        var tracesEndpoint = ResolveSignalEndpoint(
            options.OtlpTracesEndpoint,
            builder.Configuration["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"],
            commonEndpoint,
            "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT");
        var metricsEndpoint = ResolveSignalEndpoint(
            options.OtlpMetricsEndpoint,
            builder.Configuration["OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"],
            commonEndpoint,
            "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT");
        var logsEndpoint = ResolveSignalEndpoint(
            options.OtlpLogsEndpoint,
            builder.Configuration["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"],
            commonEndpoint,
            "OTEL_EXPORTER_OTLP_LOGS_ENDPOINT");

        builder.Logging.AddOpenTelemetry(logging =>
        {
            // Keep prompt, document, query, and exception payloads out of exported telemetry logs.
            logging.IncludeFormattedMessage = false;
            logging.IncludeScopes = false;
            logging.ParseStateValues = true;
            logging.AddProcessor(new ContentSuppressingLogProcessor());
            if (logsEndpoint is not null)
            {
                logging.AddOtlpExporter("logs", exporter => exporter.Endpoint = logsEndpoint);
            }
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(OperationTelemetry.InstrumentationName)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
                if (metricsEndpoint is not null)
                {
                    metrics.AddOtlpExporter("metrics", exporter => exporter.Endpoint = metricsEndpoint);
                }
            })
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(OperationTelemetry.InstrumentationName)
                    .AddProcessor(new ContentSuppressingActivityProcessor())
                    .AddAspNetCoreInstrumentation(aspNet =>
                    {
                        aspNet.RecordException = false;
                        aspNet.Filter = httpContext =>
                            !httpContext.Request.Path.StartsWithSegments(options.HealthEndpointPath)
                            && !httpContext.Request.Path.StartsWithSegments(options.AlivenessEndpointPath);
                    })
                    .AddHttpClientInstrumentation(http =>
                    {
                        http.RecordException = false;
                    });
                if (tracesEndpoint is not null)
                {
                    tracing.AddOtlpExporter("traces", exporter => exporter.Endpoint = tracesEndpoint);
                }
            });

        return builder;
    }

    private static string? FirstNonEmpty(string? primary, string? fallback) =>
        !string.IsNullOrWhiteSpace(primary) ? primary : fallback;

    private static Uri? ResolveSignalEndpoint(
        string? configuredSignalEndpoint,
        string? environmentSignalEndpoint,
        Uri? commonEndpoint,
        string settingName)
    {
        var signalEndpoint = ValidateOptionalOtlpEndpoint(
            FirstNonEmpty(configuredSignalEndpoint, environmentSignalEndpoint),
            settingName);
        return signalEndpoint ?? commonEndpoint;
    }

    private static Uri? ValidateOptionalOtlpEndpoint(string? rawEndpoint, string settingName)
    {
        if (string.IsNullOrWhiteSpace(rawEndpoint))
        {
            return null;
        }

        if (!Uri.TryCreate(rawEndpoint, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttps
                && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)))
        {
            throw new InvalidOperationException(
                $"{settingName} must be an absolute HTTPS URI or HTTP loopback URI.");
        }

        return endpoint;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        return builder;
    }

    public static IApplicationBuilder UseContentSuppressedSecurityHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            Baggage.Current = default;
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            await next().ConfigureAwait(false);
        });
    }

    public static WebApplication MapJamulaDefaultEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = app.Services.GetService<ServiceDefaultsOptions>() ?? new ServiceDefaultsOptions();
        app.MapHealthChecks(options.HealthEndpointPath).AllowAnonymous();
        app.MapHealthChecks(options.AlivenessEndpointPath, new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("live")
        }).AllowAnonymous();

        return app;
    }
}
