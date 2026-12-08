using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Compliance.Classification;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Xunit;

namespace Shared.Observability.Tests;

[Collection("OpenTelemetry listeners")]
public partial class ErrorTests
{
    private readonly List<Activity> spans = [];
    private readonly List<LogRecord> logs = [];

    [Fact]
    public async Task Unhandled_exception_in_production_gives_problem_details_with_trace_id_and_no_stack()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/error");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var problem = JsonDocument.Parse(body);
        var span = Assert.Single(spans, span => Equals(span.GetTagItem("http.route"), "/error"));
        Assert.Equal(span.TraceId.ToString(), problem.RootElement.GetProperty("traceId").GetString());
        Assert.DoesNotContain("hunter2", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain(" at ", body);
    }

    [Fact]
    public async Task Unhandled_exception_is_logged_once()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/error");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Single(logs, log => log.LogLevel >= LogLevel.Error
            && log.Exception is InvalidOperationException { Message: "db password=hunter2" });
    }

    [Fact]
    public async Task Project_exception_handler_runs_first()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        using var handled = await client.GetAsync("/argument");
        using var unhandled = await client.GetAsync("/error");

        Assert.Equal(HttpStatusCode.BadRequest, handled.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, unhandled.StatusCode);
        Assert.Equal("application/problem+json", unhandled.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Classified_log_value_is_erased()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/classified");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var log = Assert.Single(logs, log => log.EventId.Id == 100);
        Assert.Equal(string.Empty, Assert.IsType<string>(ClassifiedToken(log)));
        Assert.False(ContainsSecret(log, "tok-123"));
    }

    [Fact]
    public async Task Classified_log_value_uses_Hmac_when_configured()
    {
        await using var app = await StartApp(new Dictionary<string, string?>
        {
            ["Observability:Redaction:Hmac:Key"] = Convert.ToBase64String(new byte[32]),
            ["Observability:Redaction:Hmac:KeyId"] = "7"
        });
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/classified");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var log = Assert.Single(logs, log => log.EventId.Id == 100);
        Assert.StartsWith("7:", Assert.IsType<string>(ClassifiedToken(log)));
        Assert.False(ContainsSecret(log, "tok-123"));
    }

    [Fact]
    public async Task QuerySecret_never_reaches_logs_or_spans()
    {
        await using var app = await StartApp();
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/items/1?token=secret123");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(spans, span => span.Kind == ActivityKind.Server
            && Equals(span.GetTagItem("http.route"), "/items/{id}"));
        Assert.All(spans, span => Assert.DoesNotContain(span.TagObjects,
            tag => tag.Value?.ToString()?.Contains("secret123", StringComparison.Ordinal) == true));
        Assert.DoesNotContain(logs, log => ContainsSecret(log, "secret123"));
    }

    private async Task<WebApplication> StartApp(Dictionary<string, string?>? configuration = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(configuration);
        builder.AddObservability();
        builder.Services.AddExceptionHandler<ProjectExceptionHandler>();
        builder.Services.ConfigureOpenTelemetryTracerProvider((_, tracing) => tracing.AddInMemoryExporter(spans));
        builder.Logging.AddOpenTelemetry(options => options.AddInMemoryExporter(logs));

        var app = builder.Build();
        app.MapObservabilityEndpoints();
        app.MapGet("/error", () => { throw new InvalidOperationException("db password=hunter2"); });
        app.MapGet("/argument", () => { throw new ArgumentException("invalid argument"); });
        app.MapGet("/classified", (ILogger<ErrorTests> logger) =>
        {
            LogClassifiedToken(logger, "tok-123");
            return Results.Ok();
        });
        app.MapGet("/items/{id}", (int id) => id);
        await app.StartAsync();
        return app;
    }

    private static object? ClassifiedToken(LogRecord log) =>
        Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<KeyValuePair<string, object?>>>(log.Attributes),
            attribute => string.Equals(attribute.Key, "Token", StringComparison.OrdinalIgnoreCase)).Value;

    private static bool ContainsSecret(LogRecord log, string secret) =>
        log.FormattedMessage?.Contains(secret, StringComparison.Ordinal) == true
        || log.Body?.Contains(secret, StringComparison.Ordinal) == true
        || log.Attributes?.Any(
            attribute => attribute.Value?.ToString()?.Contains(secret, StringComparison.Ordinal) == true) == true;

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Read token {Token}")]
    private static partial void LogClassifiedToken(ILogger logger, [Secret] string token);

    private sealed class SecretAttribute() : DataClassificationAttribute(new DataClassification("Tests", "Secret"));

    private sealed class ProjectExceptionHandler : IExceptionHandler
    {
        public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
        {
            if (exception is not ArgumentException)
            {
                return ValueTask.FromResult(false);
            }

            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return ValueTask.FromResult(true);
        }
    }
}
