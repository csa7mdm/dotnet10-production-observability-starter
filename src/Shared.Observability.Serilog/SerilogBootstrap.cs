using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;
using BootstrapLog = Serilog.Log;

namespace Shared.Observability.Serilog;

public static partial class SerilogBootstrap
{
    public static async Task<int> RunAsync(Func<Task> main)
    {
        BootstrapLog.Logger = new LoggerConfiguration()
            .WriteTo.Console(standardErrorFromLevel: LogEventLevel.Verbose)
            .CreateLogger();

        try
        {
            await main();
            return 0;
        }
        catch (Exception exception)
        {
            using var provider = new SerilogLoggerProvider(BootstrapLog.Logger);
            LogStartupFailure(provider.CreateLogger(typeof(SerilogBootstrap).FullName!), exception);
            return 1;
        }
        finally
        {
            await BootstrapLog.CloseAndFlushAsync();
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Critical, Message = "Application startup failed")]
    private static partial void LogStartupFailure(Microsoft.Extensions.Logging.ILogger logger, Exception exception);
}
