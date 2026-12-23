using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MarketingKanban.Api.Controllers;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Api;

/// <summary>
/// Runs requests through the real middleware pipeline (no database: migrations are off and these
/// endpoints never touch the DbContext). A test-only controller provides the failure cases.
/// </summary>
public class ApiPipelineTests(ApiPipelineTests.Factory factory) : IClassFixture<ApiPipelineTests.Factory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Domain_exception_through_the_pipeline_returns_its_status_and_code()
    {
        var response = await _client.GetAsync("/api/pipeline-test/missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal("TICKET_NOT_FOUND", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unknown_api_route_returns_not_found_error_shape()
    {
        var response = await _client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Wrong_method_on_existing_route_returns_405_not_404()
    {
        var response = await _client.DeleteAsync("/api/pipeline-test/missing");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal("METHOD_NOT_ALLOWED", (await ReadJson(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Attribute_validation_failure_returns_validation_failed_with_field_keys()
    {
        var response = await _client.PostAsJsonAsync("/api/pipeline-test/validate", new { title = "", id = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal("VALIDATION_FAILED", body.GetProperty("code").GetString());
        Assert.Equal("Title is required.", body.GetProperty("errors").GetProperty("title")[0].GetString());
    }

    [Fact]
    public async Task Unparseable_json_value_does_not_leak_framework_text()
    {
        var json = new StringContent("""{ "title": "ok", "id": "not-a-guid" }""", Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/pipeline-test/validate", json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("System.", raw);
        Assert.DoesNotContain("LineNumber", raw);
        Assert.Equal("Invalid value.", (await ReadJson(response)).GetProperty("errors").GetProperty("id")[0].GetString());
    }

    [Fact]
    public async Task Non_api_paths_are_left_alone()
    {
        var response = await _client.GetAsync("/not-api");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    /// <summary>What the API receives from a visitor who sent a made-up X-Forwarded-For (6.6.6.6) themselves.</summary>
    [Theory]
    [InlineData("", "6.6.6.6, 203.0.113.7, 172.18.0.1")] // host proxy -> frontend nginx, the setup in the README
    [InlineData("3", "6.6.6.6, 203.0.113.7, 198.51.100.1, 172.18.0.1")] // Cloudflare -> host proxy -> frontend nginx
    [InlineData("1", "6.6.6.6, 203.0.113.7")] // only the frontend nginx
    public async Task The_visitors_address_cannot_be_made_up(string hops, string forwardedFor)
    {
        await using var api = factory.WithWebHostBuilder(b => b.UseSetting("TRUSTED_PROXY_HOPS", hops));
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/pipeline-test/client");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Headers.Add("X-Forwarded-Proto", "https");

        var body = await ReadJson(await api.CreateClient().SendAsync(request));

        Assert.Equal("203.0.113.7", body.GetProperty("ip").GetString());
        Assert.Equal("https", body.GetProperty("scheme").GetString());
    }

    [Fact]
    public async Task Without_the_setting_a_longer_chain_gives_a_proxys_address_never_a_made_up_one()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/pipeline-test/client");
        request.Headers.Add("X-Forwarded-For", "6.6.6.6, 203.0.113.7, 198.51.100.1, 172.18.0.1");
        Assert.Equal("198.51.100.1", (await ReadJson(await _client.SendAsync(request))).GetProperty("ip").GetString());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("11")]
    [InlineData("two")]
    [InlineData("1.5")]
    public async Task A_wrong_number_of_proxies_stops_the_start(string hops)
    {
        await using var api = factory.WithWebHostBuilder(b => b.UseSetting("TRUSTED_PROXY_HOPS", hops));
        Assert.Contains("TRUSTED_PROXY_HOPS must be", Assert.ThrowsAny<Exception>(() => api.CreateClient()).ToString());
    }

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    public sealed class Factory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
                services.AddControllers().AddApplicationPart(typeof(PipelineTestController).Assembly));
        }
    }
}

[Route("api/pipeline-test")]
public sealed class PipelineTestController : ApiControllerBase
{
    [HttpGet("missing")]
    public IActionResult Missing() => throw new NotFoundException("TICKET_NOT_FOUND", "Ticket not found.");

    [HttpGet("client")]
    public IActionResult Client() => Ok(new
    {
        ip = HttpContext.Connection.RemoteIpAddress?.ToString(),
        scheme = HttpContext.Request.Scheme,
    });

    [HttpPost("validate")]
    public IActionResult Validate(ValidateRequest request) => NoContent();

    public sealed record ValidateRequest(
        [Required(ErrorMessage = "Title is required.")] string? Title,
        Guid Id);
}
