using Microsoft.Extensions.Compliance.Redaction;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Shared.Observability;

internal static class Redaction
{
    internal static void Add(IHostApplicationBuilder builder)
    {
        var hmac = builder.Configuration.GetSection("Observability:Redaction:Hmac");
        builder.Services.AddRedaction(redaction =>
        {
            if (hmac.Exists())
            {
                // Install the standard HMAC options binding and validation without enumerating classifications.
                redaction.SetHmacRedactor(hmac);
                redaction.SetFallbackRedactor<HmacRedactor>();
            }
            else
            {
                redaction.SetFallbackRedactor<ErasingRedactor>();
            }
        });
        builder.Logging.EnableRedaction();
    }
}
