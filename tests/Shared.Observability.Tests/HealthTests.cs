using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using Xunit;

namespace Shared.Observability.Tests;

[Collection("OpenTelemetry listeners")]
public class HealthTests
{
    private readonly List<LogRecord> logs = [];

    [Fact]
    public async Task Live_is_200_while_a_ready_check_fails()
    {
        await using var app = await StartApp(configureChecks: checks =>
            checks.AddCheck("dependency", () => HealthCheckResult.Unhealthy(), tags: [HealthTags.Ready]));
        using var client = app.GetTestClient();
        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }

    [Fact]
    public async Task Untagged_check_counts_as_ready()
    {
        await using var app = await StartApp(configureChecks: checks =>
            checks.AddCheck("dependency", () => HealthCheckResult.Unhealthy()));
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Throwing_check_gives_503_without_message()
    {
        await using var app = await StartApp(configureChecks: AddThrowingCheck);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Detailed_json_in_development()
    {
        await using var app = await StartApp(Environments.Development, detailed: true,
            configureChecks: AddThrowingCheck);
        using var client = app.GetTestClient();
        using var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("application/json", live.Content.Headers.ContentType?.MediaType);
        using var liveReport = JsonDocument.Parse(await live.Content.ReadAsStringAsync());
        var liveRoot = liveReport.RootElement;
        Assert.Equal("Healthy", liveRoot.GetProperty("status").GetString());
        Assert.True(liveRoot.GetProperty("totalDurationMs").GetDouble() >= 0);
        var self = liveRoot.GetProperty("entries").GetProperty("self");
        Assert.Equal("Healthy", self.GetProperty("status").GetString());
        Assert.True(self.GetProperty("durationMs").GetDouble() >= 0);

        using var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var body = await ready.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Password=y", body);
        using var readyReport = JsonDocument.Parse(body);
        var dependency = readyReport.RootElement.GetProperty("entries").GetProperty("dependency");
        Assert.Equal("Unhealthy", dependency.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, dependency.GetProperty("description").ValueKind);
    }

    [Fact]
    public async Task Detailed_is_ignored_outside_development()
    {
        await using var app = await StartApp(detailed: true);
        using var client = app.GetTestClient();
        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal("Healthy", await live.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync());
        var warning = Assert.Single(logs, log => log.LogLevel == LogLevel.Warning);
        Assert.Contains(Environments.Production, warning.FormattedMessage);
    }

    private async Task<WebApplication> StartApp(string? environment = null,
        bool detailed = false, Action<IHealthChecksBuilder>? configureChecks = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment ?? Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Observability:Health:Detailed"] = detailed.ToString()
        });
        builder.AddObservability();
        configureChecks?.Invoke(builder.Services.AddHealthChecks());
        builder.Logging.AddOpenTelemetry(options => options.AddInMemoryExporter(logs));

        var app = builder.Build();
        app.MapObservabilityEndpoints();
        await app.StartAsync();
        return app;
    }

    private static void AddThrowingCheck(IHealthChecksBuilder checks) =>
        checks.AddCheck("dependency", () => throw new InvalidOperationException("conn string Server=x;Password=y"),
            tags: [HealthTags.Ready]);
}
