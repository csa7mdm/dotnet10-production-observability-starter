using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using Shared.Observability.Serilog;
using Xunit;

namespace Shared.Observability.Tests;

[Collection("Console capture")]
public class SerilogTests
{
    [Fact]
    public void Console_to_stderr_leaves_stdout_empty()
    {
        using var capture = new ConsoleCapture();
        var builder = CreateConsoleHostBuilder();
        builder.AddSerilogOutput();
        using var host = builder.Build();

        host.Services.GetRequiredService<ILogger<SerilogTests>>().LogInformation("Console record");

        Assert.Empty(capture.Output.ToString());
        Assert.Contains("Console record", capture.Error.ToString());
    }

    [Fact]
    public void File_sink_writes_trace_id()
    {
        var directory = Directory.CreateTempSubdirectory();
        var logPath = Path.Combine(directory.FullName, "test.log");

        try
        {
            var builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Serilog:Using:0"] = "Serilog.Sinks.File",
                ["Serilog:WriteTo:0:Name"] = "File",
                ["Serilog:WriteTo:0:Args:path"] = logPath,
                ["Serilog:WriteTo:0:Args:outputTemplate"] = "{TraceId} {Message:lj}{NewLine}"
            });
            builder.AddSerilogOutput();

            using var activity = new Activity("Write file log").SetIdFormat(ActivityIdFormat.W3C).Start();
            using (var host = builder.Build())
            {
                host.Services.GetRequiredService<ILogger<SerilogTests>>().LogInformation("File record");
            }

            Assert.Contains($"{activity.TraceId} File record", File.ReadAllText(logPath));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void OpenTelemetry_still_receives_logs_with_serilog_added()
    {
        var records = new List<LogRecord>();
        var builder = Host.CreateApplicationBuilder();
        builder.AddObservability();
        builder.Logging.AddOpenTelemetry(options => options.AddInMemoryExporter(records));
        builder.AddSerilogOutput();
        using var host = builder.Build();

        host.Services.GetRequiredService<ILogger<SerilogTests>>().LogInformation("OpenTelemetry record");

        Assert.Single(records, record => record.FormattedMessage == "OpenTelemetry record");
    }

    [Fact]
    public async Task Generic_host_writes_nothing_to_stdout()
    {
        using var capture = new ConsoleCapture();
        var builder = CreateConsoleHostBuilder();
        builder.AddObservability();
        builder.AddSerilogOutput();
        using var host = builder.Build();

        await host.StartAsync();
        host.Services.GetRequiredService<ILogger<SerilogTests>>().LogInformation("Generic host record");
        await host.StopAsync();

        Assert.Empty(capture.Output.ToString());
        Assert.Contains("Generic host record", capture.Error.ToString());
    }

    [Fact]
    public async Task Bootstrap_returns_1_and_logs_fatal_on_startup_exception()
    {
        using var capture = new ConsoleCapture();

        var exitCode = await SerilogBootstrap.RunAsync(() => throw new InvalidOperationException("boom"));

        Assert.Equal(1, exitCode);
        Assert.Empty(capture.Output.ToString());
        Assert.Contains(" FTL] Application startup failed", capture.Error.ToString());
        Assert.Contains("boom", capture.Error.ToString());
    }

    private static HostApplicationBuilder CreateConsoleHostBuilder()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:Console:LogLevel:Default"] = "None",
            ["Serilog:Using:0"] = "Serilog.Sinks.Console",
            ["Serilog:WriteTo:0:Name"] = "Console",
            ["Serilog:WriteTo:0:Args:standardErrorFromLevel"] = "Verbose"
        });
        return builder;
    }

    private sealed class ConsoleCapture : IDisposable
    {
        private readonly TextWriter originalOutput = Console.Out;
        private readonly TextWriter originalError = Console.Error;

        public ConsoleCapture()
        {
            Console.SetOut(Output);
            Console.SetError(Error);
        }

        public StringWriter Output { get; } = new();
        public StringWriter Error { get; } = new();

        public void Dispose()
        {
            Console.SetOut(originalOutput);
            Console.SetError(originalError);
            Output.Dispose();
            Error.Dispose();
        }
    }
}

[CollectionDefinition("Console capture", DisableParallelization = true)]
public class ConsoleCaptureCollection;
