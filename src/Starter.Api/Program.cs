using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Shared.Observability;
using Shared.Observability.Serilog;

var builder = WebApplication.CreateBuilder(args);

// 1. Two-call production observability (OTel logs/metrics/traces, W3C traceId, redaction, health probes, ProblemDetails)
builder.AddObservability();
builder.AddSerilogOutput();

// Example custom readiness check (replace with DB/Redis/Queue ping)
builder.Services.AddHealthChecks()
    .AddCheck("catalog-store", () => HealthCheckResult.Healthy("In-memory store ready"), tags: ["ready"]);

// Example custom ActivitySource & Meter (auto-discovered via default dotted prefix "Starter.*")
var activitySource = new ActivitySource("Starter.Api.Orders");
var meter = new Meter("Starter.Api.Orders", "1.0.0");
var ordersProcessed = meter.CreateCounter<long>("starter.orders.processed", description: "Count of orders processed");

var app = builder.Build();

// 2. Wire global ProblemDetails exception handler + /health/live + /health/ready
app.MapObservabilityEndpoints();

app.MapGet("/", () => Results.Ok(new
{
    service = "Starter.Api",
    status = "ok",
    endpoints = new[] { "/health/live", "/health/ready", "/api/v1/orders/{id}", "/api/v1/demo-error" }
}));

app.MapGet("/api/v1/orders/{id}", (string id, ILogger<Program> logger) =>
{
    using var span = activitySource.StartActivity("order.lookup");
    span?.SetTag("order.id", id);
    ordersProcessed.Add(1, new KeyValuePair<string, object?>("order.status", "found"));
    logger.LogInformation("Fetched order {OrderId} with trace correlation", id);
    return Results.Ok(new
    {
        orderId = id,
        status = "confirmed",
        traceId = Activity.Current?.TraceId.ToString()
    });
});

app.MapGet("/api/v1/demo-error", () =>
{
    throw new InvalidOperationException("Simulated unhandled error to demonstrate RFC 7807 ProblemDetails + traceId.");
});

app.Run();

public partial class Program;
