using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Tests.Infrastructure;

namespace MarketingKanban.Tests.Security;

/// <summary>Changing requests under /api need X-Requested-With; reads don't.</summary>
public sealed class CsrfHeaderTests : IDisposable
{
    // No database: every request here stops before one is needed.
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _bare;

    public CsrfHeaderTests()
    {
        _bare = _factory.CreateClient();
        _bare.DefaultRequestHeaders.Remove("X-Requested-With");
    }

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("POST", "/api/auth/logout")]
    [InlineData("POST", "/api/auth/login")]
    [InlineData("PUT", "/api/boards/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/boards/00000000-0000-0000-0000-000000000001/members/00000000-0000-0000-0000-000000000002")]
    public async Task A_changing_request_without_the_header_is_refused_before_anything_runs(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };

        var response = await _bare.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("CSRF_CHECK_FAILED", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Reads_need_no_header()
    {
        var response = await _bare.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task With_the_header_the_request_goes_through_to_the_endpoint()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/does-not-exist");
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await _bare.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode); // routing ran, the check let it through
    }
}
