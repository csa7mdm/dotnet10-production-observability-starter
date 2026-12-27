# .NET 10 Production Observability & ServiceDefaults Starter

Drop-in OpenTelemetry logs, metrics, and traces, W3C trace correlation, PII log redaction, Kubernetes health probes (`/health/live`, `/health/ready`), RFC 7807 `ProblemDetails` with `traceId`, optional async Serilog sinks, and a full Docker OTel + Jaeger stack in two lines of C#.

## Architecture

```mermaid
flowchart LR
  Client["HTTP Client / API Gateway"] --> API["Starter.Api (.NET 10 Minimal API)"]
  API --> Obs["Shared.Observability (OTel + Health + Redaction + ProblemDetails)"]
  Obs --> Serilog["Shared.Observability.Serilog (Async Console/File Sinks)"]
  Obs --> OTel["OpenTelemetry Collector (OTLP gRPC :4317)"]
  OTel --> Jaeger["Jaeger Trace UI (:16686)"]
  API --> Health["/health/live & /health/ready"]
```

## Two-Call Integration

```csharp
builder.AddObservability();
builder.AddSerilogOutput(); // Optional async Serilog output

var app = builder.Build();
app.MapObservabilityEndpoints();
```

## Measured Production Benchmarks (.NET 10 Release TestServer)

| Metric | Baseline (A) | + `AddObservability` (B) | Delta (B - A) |
|---|---:|---:|---:|
| Request p50 (ms) | `0.0877` | `0.0981` | **`+0.0104 ms`** |
| Startup median (ms) | `1.8837` | `7.4668` | **`+5.5831 ms`** |
| 5-Min Collector-Down Stress | - | **16,284,055 HTTP 200s** | **0 dropped requests** (`99.88 MiB` peak RSS) |

## Repository Structure

```text
ObservabilityStarter.slnx
Directory.Build.props                # net10.0, Nullable=enable, TreatWarningsAsErrors=true
Directory.Packages.props             # Central Package Management (CPM)
src/
  Shared.Observability/              # Core NuGet-packable ServiceDefaults library
  Shared.Observability.Serilog/      # Optional async Serilog sink integration
  Starter.Api/                       # Production-ready .NET 10 reference host
tests/
  Shared.Observability.Tests/        # Redaction, Health, Telemetry, Error, Serilog xUnit tests
  Starter.Api.Tests/                 # End-to-end buyer smoke tests via WebApplicationFactory
deploy/otel/                         # OpenTelemetry Collector config
docker-compose.yml                   # 1-command API + OTel Collector + Jaeger UI
.github/workflows/                   # 3-OS build/test, CodeQL, tag-driven NuGet release
```

## Quick Start (< 5 Minutes)

### Prerequisites
- .NET 10 SDK (`dotnet --version` >= `10.0`)
- Docker Desktop (optional, for OTel Collector + Jaeger UI)

### 1. Build & Run Full Verification Suite
```bash
cp .env.example .env
dotnet test ObservabilityStarter.slnx --configuration Release
```

### 2. Run Locally (Zero Docker Required)
```bash
dotnet run --project src/Starter.Api
# GET http://localhost:5000/health/live
# GET http://localhost:5000/health/ready
# GET http://localhost:5000/api/v1/orders/ord-1001
```

### 3. Run Full API + OTel Collector + Jaeger Stack (1 Command)
```bash
docker compose up --build -d
# API:       http://127.0.0.1:8080/api/v1/orders/ord-1001
# Health:    http://127.0.0.1:8080/health/ready
# Jaeger UI: http://127.0.0.1:16686
```

### 4. Pack Internal NuGet Packages
```bash
dotnet pack src/Shared.Observability/Shared.Observability.csproj -c Release -o artifacts
dotnet pack src/Shared.Observability.Serilog/Shared.Observability.Serilog.csproj -c Release -o artifacts
```

## Part of the Mizan / Maqam .NET Ecosystem
- [DotNetDevMCP](https://github.com/csa7mdm/DotNetDevMCP) - Zero-dependency local Roslyn + MSBuild MCP server for .NET coding agents
- [Mizan](https://github.com/csa7mdm/mizan) - Local-first multi-agent control plane

## License
MIT License. See [LICENSE](LICENSE).
