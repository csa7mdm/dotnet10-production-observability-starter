using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.ObjectPool;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Shared.Observability;

internal static class Telemetry
{
    internal static void Add(IHostApplicationBuilder builder)
    {
        var applicationName = builder.Environment.ApplicationName;
        var sources = new List<string> { applicationName, $"{applicationName}.*", "Shared.*" };
        foreach (var entry in builder.Configuration.GetSection("Observability:Sources").GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(entry.Value))
            {
                sources.Add(entry.Value);
            }
        }

        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddOpenTelemetry(options =>
        {
            options.IncludeFormattedMessage = true;
            options.IncludeScopes = true;
            options.AddProcessor(new RedactedAttributeProcessor());
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                var serviceVersion = Assembly.GetEntryAssembly()?
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

                if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_SERVICE_NAME"]))
                {
                    resource.AddService(serviceName: applicationName, serviceVersion: serviceVersion);
                }
                else if (serviceVersion is not null)
                {
                    resource.AddAttributes([new("service.version", serviceVersion)]);
                }

                resource.AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]);
            })
            .WithTracing(tracing => tracing
                .AddSource([.. sources])
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddMeter([.. sources])
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }
    }

    private sealed class RedactedAttributeProcessor : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord record)
        {
            if (record.Attributes is not { } attributes)
            {
                return;
            }

            // Microsoft logging returns its redaction wrappers to a pool after the log call.
            // Materialize their redacted strings before an exporter can buffer the record.
            KeyValuePair<string, object?>[]? materialized = null;
            for (var index = 0; index < attributes.Count; index++)
            {
                var attribute = attributes[index];
                if (attribute.Value is IResettable pooled
                    && pooled.GetType().Assembly == typeof(LoggingRedactionExtensions).Assembly)
                {
                    materialized ??= attributes.ToArray();
                    materialized[index] = new(attribute.Key, pooled.ToString());
                }
            }

            if (materialized is not null)
            {
                record.Attributes = materialized;
            }
        }
    }
}
