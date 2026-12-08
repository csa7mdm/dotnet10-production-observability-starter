using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Shared.Observability;

public static class ObservabilityExtensions
{
    public static TBuilder AddObservability<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        Telemetry.Add(builder);
        Redaction.Add(builder);

        builder.Services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = context =>
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier);
        Health.Add(builder);

        return builder;
    }

    public static WebApplication MapObservabilityEndpoints(this WebApplication app)
    {
        app.UseExceptionHandler();
        Health.Map(app);

        return app;
    }
}
