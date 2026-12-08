using Microsoft.Extensions.Hosting;
using Serilog;

namespace Shared.Observability.Serilog;

public static class SerilogOutputExtensions
{
    public static TBuilder AddSerilogOutput<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddSerilog(
            new LoggerConfiguration()
                .ReadFrom.Configuration(builder.Configuration)
                .Enrich.FromLogContext()
                .CreateLogger(),
            dispose: true);

        return builder;
    }
}
