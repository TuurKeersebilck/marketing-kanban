using System.Net;
using System.Text.Json;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Api.Controllers;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Authorization;

/// <summary>
/// [RequiresPermission] through the real pipeline: it requires a signed-in user, and an action that
/// succeeds without the service granting the declared permission fails outside Production.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class PermissionDeclarationTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string connectionString, string environment) : ApiFactory(connectionString, environment)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddControllers().AddApplicationPart(typeof(PermissionTestController).Assembly);
                services.AddTestAuthentication();
            });
        }
    }

    private async Task<(HttpClient Client, Guid Admin, Guid Member)> ArrangeAsync(string environment = "Development")
    {
        var admin = new User { Id = Guid.NewGuid(), UserName = "admin", DisplayName = "Admin", WorkspaceRole = WorkspaceRole.Admin };
        var member = new User { Id = Guid.NewGuid(), UserName = "member", DisplayName = "Member" };
        Db.Users.AddRange(admin, member);
        await Db.SaveChangesAsync();

        var factory = CreateApi(cs => new Factory(cs, environment));
        return (factory.CreateClient(), admin.Id, member.Id);
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();

    [Fact]
    public async Task Declared_and_checked_permission_succeeds()
    {
        var (client, admin, _) = await ArrangeAsync();

        var response = await client.As(admin).PostAsync("/api/permission-test/checked", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("unchecked")]
    [InlineData("checks-another-permission")]
    public async Task Declared_but_not_checked_fails_outside_production(string action)
    {
        var (client, admin, _) = await ArrangeAsync();

        var response = await client.As(admin).PostAsync($"/api/permission-test/{action}", null);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("INTERNAL_ERROR", await CodeOf(response));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Declared_but_not_checked_is_only_logged_outside_development(string environment)
    {
        var (client, admin, _) = await ArrangeAsync(environment);

        var response = await client.As(admin).PostAsync("/api/permission-test/unchecked", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_refused_check_keeps_its_own_status()
    {
        var (client, _, member) = await ArrangeAsync();

        var response = await client.As(member).PostAsync("/api/permission-test/checked", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FORBIDDEN", await CodeOf(response));
    }

    [Theory]
    [InlineData("not-found", HttpStatusCode.NotFound)]
    [InlineData("problem", HttpStatusCode.Conflict)]
    public async Task A_failed_action_isnt_reported_as_drift(string action, HttpStatusCode expected)
    {
        var (client, admin, _) = await ArrangeAsync();

        var response = await client.As(admin).PostAsync($"/api/permission-test/{action}", null);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Requires_a_signed_in_user()
    {
        var (client, _, _) = await ArrangeAsync();

        var response = await client.PostAsync("/api/permission-test/checked", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHORIZED", await CodeOf(response));
    }
}

/// <summary>Test-only endpoints, each declaring BoardCreate (a workspace permission: no board needed).</summary>
[Route("api/permission-test")]
public sealed class PermissionTestController(IAccessService access) : ApiControllerBase
{
    [HttpPost("checked")]
    [RequiresPermission(Permission.BoardCreate)]
    public async Task<IActionResult> Checked(CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardCreate, ct);
        return NoContent();
    }

    [HttpPost("unchecked")]
    [RequiresPermission(Permission.BoardCreate)]
    public IActionResult Unchecked() => NoContent();

    [HttpPost("checks-another-permission")]
    [RequiresPermission(Permission.BoardCreate)]
    public async Task<IActionResult> ChecksAnother(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        return NoContent();
    }

    [HttpPost("not-found")]
    [RequiresPermission(Permission.BoardCreate)]
    public IActionResult NotFoundWithoutCheck() => NotFound();

    /// <summary>ProblemDetails carrying a 4xx while the result's own StatusCode stays null.</summary>
    [HttpPost("problem")]
    [RequiresPermission(Permission.BoardCreate)]
    public IActionResult ProblemWithoutCheck() => new ObjectResult(new ProblemDetails { Status = 409 });
}
