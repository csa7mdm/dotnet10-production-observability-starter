using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Shared.Observability;

public static class HealthTags
{
    public const string Live = "live";
    public const string Ready = "ready";
}

internal static class Health
{
    internal static void Add(IHostApplicationBuilder builder) =>
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: [HealthTags.Live]);

    internal static void Map(WebApplication app)
    {
        var detailed = app.Configuration.GetValue<bool>("Observability:Health:Detailed");
        var development = app.Environment.IsDevelopment();
        if (detailed && !development)
        {
            Log.DetailedHealthIgnored(app.Logger, app.Environment.EnvironmentName);
        }

        var live = new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(HealthTags.Live)
        };
        var ready = new HealthCheckOptions
        {
            Predicate = check => !check.Tags.Contains(HealthTags.Live) || check.Tags.Contains(HealthTags.Ready)
        };

        if (detailed && development)
        {
            live.ResponseWriter = WriteDetailedReport;
            ready.ResponseWriter = WriteDetailedReport;
        }

        app.MapHealthChecks("/health/live", live).AllowAnonymous();
        app.MapHealthChecks("/health/ready", ready).AllowAnonymous();
    }

    private static Task WriteDetailedReport(HttpContext context, HealthReport report) =>
        context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            entries = report.Entries.ToDictionary(entry => entry.Key, entry => new
            {
                status = entry.Value.Status.ToString(),
                durationMs = entry.Value.Duration.TotalMilliseconds,
                // The framework copies thrown exception messages into the description.
                description = entry.Value.Exception is null ? entry.Value.Description : null
            })
        }, JsonSerializerOptions.Default, context.RequestAborted);
}
