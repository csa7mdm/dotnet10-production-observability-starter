using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Starter.Api.Tests;

public sealed class BuyerSmokeTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Health_Live_And_Ready_Return_200()
    {
        using var client = factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task Orders_Endpoint_Returns_Correlated_TraceId()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/orders/ord-1001");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ord-1001", body.GetProperty("orderId").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Unhandled_Exception_Returns_ProblemDetails_With_TraceId_And_No_StackTrace_In_Production()
    {
        using var prodFactory = factory.WithWebHostBuilder(b => b.UseSetting("environment", "Production"));
        using var client = prodFactory.CreateClient();

        var response = await client.GetAsync("/api/v1/demo-error");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("InvalidOperationException", raw);

        var body = JsonDocument.Parse(raw).RootElement;
        Assert.True(body.TryGetProperty("traceId", out var traceId));
        Assert.False(string.IsNullOrWhiteSpace(traceId.GetString()));
    }
}
