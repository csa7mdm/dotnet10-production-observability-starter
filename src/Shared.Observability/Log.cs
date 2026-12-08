using Microsoft.Extensions.Logging;

namespace Shared.Observability;

internal static partial class Log
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning,
        Message = "Detailed health responses are disabled in the {EnvironmentName} environment.")]
    internal static partial void DetailedHealthIgnored(ILogger logger, string environmentName);
}
