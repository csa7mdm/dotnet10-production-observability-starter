using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Xunit;

namespace Shared.Observability.Tests;

[Collection("OpenTelemetry listeners")]
public class TelemetryTests
{
    private readonly List<Activity> spans = [];
    private readonly List<Metric> metrics = [];
    private readonly List<LogRecord> logs = [];

    [Fact]
    public async Task Request_produces_server_span_with_route()
    {
        await using var app = BuildApp();
        await app.StartAsync();

        await GetOk(app);

        Assert.Single(spans, IsItemRequest);
    }

    [Fact]
    public async Task Request_records_http_server_request_duration()
    {
        await using var app = BuildApp();
        await app.StartAsync();

        await GetOk(app);
        Assert.True(app.Services.GetRequiredService<MeterProvider>().ForceFlush());

        Assert.Contains(metrics, metric => metric.Name == "http.server.request.duration");
    }

    [Fact]
    public async Task Log_inside_request_carries_span_trace_id()
    {
        await using var app = BuildApp();
        await app.StartAsync();

        await GetOk(app);

        var span = Assert.Single(spans, IsItemRequest);
        var log = Assert.Single(logs, record => record.FormattedMessage == "Read item 7");
        Assert.Equal(span.TraceId, log.TraceId);
    }

    [Theory]
    [InlineData(null, "Demo.App")]
    [InlineData("billing", "billing")]
    public async Task Service_name_defaults_to_application_name_and_respects_OTEL_SERVICE_NAME(
        string? configuredName, string expectedName)
    {
        await using var app = BuildApp(new Dictionary<string, string?>
        {
            ["OTEL_SERVICE_NAME"] = configuredName
        });
        await app.StartAsync();

        var resource = app.Services.GetRequiredService<TracerProvider>().GetResource();

        Assert.Contains(resource.Attributes, attribute =>
            attribute.Key == "service.name" && Equals(attribute.Value, expectedName));
        Assert.Contains(resource.Attributes, attribute =>
            attribute.Key == "deployment.environment.name" && Equals(attribute.Value, app.Environment.EnvironmentName));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Acme.*", true)]
    public async Task Custom_source_from_config_is_listened_to(string? configuredSource, bool expected)
    {
        await using var app = BuildApp(new Dictionary<string, string?>
        {
            ["Observability:Sources:0"] = configuredSource
        });
        await app.StartAsync();

        using var source = new ActivitySource("Acme.Jobs");
        using (source.StartActivity("Run job"))
        {
        }

        Assert.Equal(expected, spans.Exists(span => span.Source.Name == "Acme.Jobs"));
    }

    [Fact]
    public async Task Unreachable_otlp_endpoint_does_not_fail_requests()
    {
        await using var app = BuildApp(new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:9"
        });
        await app.StartAsync();
        using var client = app.GetTestClient();

        for (var index = 0; index < 50; index++)
        {
            using var response = await client.GetAsync("/items/7");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task Sampler_always_off_from_config_exports_no_spans()
    {
        await using var app = BuildApp(new Dictionary<string, string?>
        {
            ["OTEL_TRACES_SAMPLER"] = "always_off"
        });
        await app.StartAsync();

        await GetOk(app);

        Assert.DoesNotContain(spans, IsItemRequest);
    }

    private WebApplication BuildApp(Dictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = "Demo.App" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(configuration);
        builder.AddObservability();
        builder.Services.ConfigureOpenTelemetryTracerProvider((_, tracing) => tracing.AddInMemoryExporter(spans));
        builder.Services.ConfigureOpenTelemetryMeterProvider((_, telemetry) => telemetry.AddInMemoryExporter(metrics));
        builder.Logging.AddOpenTelemetry(options => options.AddInMemoryExporter(logs));

        var app = builder.Build();
        app.MapGet("/items/{id}", (int id, ILogger<TelemetryTests> logger) =>
        {
            logger.LogInformation("Read item {ItemId}", id);
            return id;
        });
        return app;
    }

    private static async Task GetOk(WebApplication app)
    {
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/items/7");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static bool IsItemRequest(Activity span) =>
        span.Kind == ActivityKind.Server && Equals(span.GetTagItem("http.route"), "/items/{id}");
}

// OpenTelemetry listeners share Activity sampling decisions across hosts in the same process.
[CollectionDefinition("OpenTelemetry listeners", DisableParallelization = true)]
public class OpenTelemetryListenersCollection;
