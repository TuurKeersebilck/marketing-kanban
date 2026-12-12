using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Workspaces;

[Collection(DatabaseCollection.Name)]
public class WorkspaceSettingsTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class Factory(string cs) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => services.AddTestAuthentication());
        }
    }

    private ApiFactory? _api;
    private ApiFactory Api => _api ??= CreateApi(cs => new Factory(cs));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);
    private HttpClient Anonymous() => Api.CreateClient();

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];
    private static readonly byte[] Webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. "VP8 "u8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private static MultipartFormDataContent LogoForm(byte[] bytes, string fileName = "logo.png", string contentType = "image/png")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "logo", fileName } };
    }

    private async Task<Workspace> Stored() => await NewContext().Workspaces.SingleAsync();

    [Fact]
    public async Task A_new_instance_has_the_default_workspace_and_anyone_can_read_its_name()
    {
        var response = await Anonymous().GetAsync("/api/workspace");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await Json(response);
        Assert.Equal("Marketing Kanban", json.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("logoUrl").ValueKind);
        Assert.Equal("Europe/Brussels", (await Stored()).TimeZone);
    }

    [Fact]
    public async Task An_admin_changes_name_and_timezone()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await As(admin).PutAsJsonAsync("/api/settings/workspace", new { name = "  Acme Marketing ", timeZone = "America/New_York" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Acme Marketing", (await Json(response)).GetProperty("name").GetString());
        var stored = await Stored();
        Assert.Equal("Acme Marketing", stored.Name);
        Assert.Equal("America/New_York", stored.TimeZone);
        Assert.Equal("Acme Marketing", (await Json(await Anonymous().GetAsync("/api/workspace"))).GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("", "Europe/Brussels", "name")]
    [InlineData("Acme", "Mars/Olympus", "timeZone")]
    [InlineData("Acme", "W. Europe Standard Time", "timeZone")] // Windows id: the browser's list only has IANA ids
    public async Task Invalid_settings_are_refused_per_field(string name, string timeZone, string field)
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await As(admin).PutAsJsonAsync("/api/settings/workspace", new { name, timeZone });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Json(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"No error for {field}: {errors}");
        Assert.Equal("Marketing Kanban", (await Stored()).Name);
    }

    [Fact]
    public async Task A_member_cant_read_or_change_settings_or_the_logo()
    {
        var member = await TestUsers.AddAsync(Db, "member@example.test");

        var get = await As(member).GetAsync("/api/settings/workspace");
        var put = await As(member).PutAsJsonAsync("/api/settings/workspace", new { name = "Hacked", timeZone = "UTC" });
        var logo = await As(member).PutAsync("/api/settings/workspace/logo", LogoForm(Png));
        var delete = await As(member).DeleteAsync("/api/settings/workspace/logo");

        Assert.All([get, put, logo, delete], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        var stored = await Stored();
        Assert.Equal("Marketing Kanban", stored.Name);
        Assert.Null(stored.Logo);
    }

    [Fact]
    public async Task Anonymous_callers_cant_change_settings()
    {
        var put = await Anonymous().PutAsJsonAsync("/api/settings/workspace", new { name = "Hacked", timeZone = "UTC" });
        var logo = await Anonymous().PutAsync("/api/settings/workspace/logo", LogoForm(Png));

        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, logo.StatusCode);
    }

    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("webp", "image/webp")]
    public async Task An_admin_uploads_a_logo_and_anyone_can_load_it(string kind, string expectedType)
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var bytes = kind switch { "png" => Png, "jpeg" => Jpeg, _ => Webp };

        // The client's name and type don't matter: the type comes from the bytes.
        var upload = await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(bytes, "whatever.bin", "application/octet-stream"));

        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var logoUrl = (await Json(upload)).GetProperty("logoUrl").GetString();
        Assert.Equal("/api/workspace/logo?v=1", logoUrl);

        var logo = await Anonymous().GetAsync(logoUrl);
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal(expectedType, logo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(bytes, await logo.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", logo.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("immutable", logo.Headers.CacheControl!.ToString());
        // An unversioned or old URL is revalidated, so a changed logo shows up.
        Assert.True((await Anonymous().GetAsync("/api/workspace/logo?v=0")).Headers.CacheControl!.NoCache);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>", "logo.png", "image/png")]
    [InlineData("<html><script>alert(1)</script></html>", "logo.jpg", "image/jpeg")]
    [InlineData("GIF89a....", "logo.gif", "image/gif")]
    public async Task Anything_but_png_jpeg_or_webp_is_refused_whatever_it_claims_to_be(string content, string name, string type)
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(Encoding.UTF8.GetBytes(content), name, type));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("LOGO_INVALID", await Code(response));
        Assert.Null((await Stored()).Logo);
    }

    [Fact]
    public async Task A_logo_over_2_mb_is_refused()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var tooBig = new byte[WorkspaceService.MaxLogoBytes + 1];
        Png.CopyTo(tooBig, 0);

        var response = await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(tooBig));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("LOGO_INVALID", await Code(response));
        Assert.Null((await Stored()).Logo);
    }

    [Fact]
    public async Task A_logo_of_exactly_2_mb_is_accepted()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        var max = new byte[WorkspaceService.MaxLogoBytes];
        Png.CopyTo(max, 0);

        var response = await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(max));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_far_too_large_request_is_cut_off_before_it_is_read()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);

        var response = await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(new byte[10 * 1024 * 1024]));

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge, $"Got {response.StatusCode}");
        Assert.Null((await Stored()).Logo);
    }

    [Fact]
    public async Task Removing_the_logo_goes_back_to_initials()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(Png));

        var response = await As(admin).DeleteAsync("/api/settings/workspace/logo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Json(response)).GetProperty("logoUrl").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await Anonymous().GetAsync("/api/workspace/logo")).StatusCode);
    }

    [Fact]
    public async Task Emails_carry_the_workspace_name_and_logo()
    {
        var admin = await TestUsers.AddAsync(Db, "admin@example.test", WorkspaceRole.Admin);
        await As(admin).PutAsJsonAsync("/api/settings/workspace", new { name = "Acme <Marketing>", timeZone = "UTC" });
        await As(admin).PutAsync("/api/settings/workspace/logo", LogoForm(Png));

        var invite = await As(admin).PostAsJsonAsync("/api/invites", new { email = "new@example.test" });

        Assert.Equal(HttpStatusCode.OK, invite.StatusCode);
        var mail = await NewContext().EmailMessages.SingleAsync();
        Assert.Contains("Acme &lt;Marketing&gt;", mail.HtmlBody);
        Assert.Contains("invited you to Acme <Marketing>", mail.Subject);
        // Absolute (from APP_URL): mail clients have no base URL.
        Assert.Contains("src=\"https://kanban.example.test/api/workspace/logo?v=1\"", mail.HtmlBody);
    }

    [Fact]
    public void The_database_allows_only_one_workspace()
    {
        Db.Workspaces.Add(new Workspace { Id = 2 });
        Assert.Throws<DbUpdateException>(() => Db.SaveChanges());
    }
}
