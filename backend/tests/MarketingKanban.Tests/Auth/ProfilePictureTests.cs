using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Tests.Auth;

/// <summary>Profile pictures (#139): set and removed by their owner, shown to everyone signed in, never run as a page.</summary>
[Collection(DatabaseCollection.Name)]
public class ProfilePictureTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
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

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3];
    private static readonly byte[] Webp = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. "VP8 "u8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static MultipartFormDataContent Form(byte[] bytes, string fileName = "me.png", string contentType = "image/png")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "avatar", fileName } };
    }

    private static string? AvatarUrl(JsonElement json) =>
        json.GetProperty("avatarUrl") is { ValueKind: JsonValueKind.String } url ? url.GetString() : null;

    [Fact]
    public async Task A_user_sets_their_picture_and_another_user_loads_it()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");

        // The client's name and type don't matter: the type comes from the bytes.
        var upload = await As(ann).PutAsync("/api/auth/me/avatar", Form(Webp, "me.bin", "application/octet-stream"));

        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var url = AvatarUrl(await Json(upload));
        Assert.Equal($"/api/users/{ann.Id}/avatar?v=1", url);
        Assert.Equal(url, AvatarUrl(await Json(await As(ann).GetAsync("/api/auth/me"))));

        var picture = await As(bob).GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, picture.StatusCode);
        Assert.Equal("image/webp", picture.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Webp, await picture.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", picture.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("sandbox", picture.Headers.GetValues("Content-Security-Policy").Single());
        Assert.True(picture.Headers.CacheControl!.Private);
        Assert.Contains("immutable", picture.Headers.CacheControl.ToString());
        // An old or missing version is revalidated, so a changed picture shows up.
        Assert.True((await As(bob).GetAsync($"/api/users/{ann.Id}/avatar?v=0")).Headers.CacheControl!.NoCache);
    }

    [Fact]
    public async Task Pictures_need_a_session()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        await As(ann).PutAsync("/api/auth/me/avatar", Form(Png));

        var anonymous = Api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/users/{ann.Id}/avatar?v=1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync("/api/auth/me/avatar", Form(Png))).StatusCode);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>", "me.svg", "image/svg+xml")]
    [InlineData("<html><script>alert(1)</script></html>", "me.png", "image/png")]
    [InlineData("GIF89a....", "me.gif", "image/gif")]
    public async Task Only_png_jpeg_and_webp_are_accepted(string content, string name, string type)
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");

        var response = await As(ann).PutAsync("/api/auth/me/avatar", Form(Encoding.UTF8.GetBytes(content), name, type));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("AVATAR_INVALID", (await Json(response)).GetProperty("code").GetString());
        Assert.False(await NewContext().UserAvatars.AnyAsync());
        Assert.False((await NewContext().Users.SingleAsync(u => u.Id == ann.Id)).HasAvatar);
    }

    [Fact]
    public async Task A_request_without_a_file_gets_the_usual_error_shape()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");

        var response = await As(ann).PutAsync("/api/auth/me/avatar", new MultipartFormDataContent { { new StringContent("x"), "other" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("AVATAR_INVALID", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Two_uploads_at_once_both_succeed_with_their_own_version()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");

        var responses = await Task.WhenAll(
            As(ann).PutAsync("/api/auth/me/avatar", Form(Png)), As(ann).PutAsync("/api/auth/me/avatar", Form(Webp)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var user = await NewContext().Users.SingleAsync(u => u.Id == ann.Id);
        Assert.Equal(2, user.AvatarVersion);
        Assert.True(user.HasAvatar);
        Assert.Equal(1, await NewContext().UserAvatars.CountAsync());
    }

    [Fact]
    public async Task A_picture_over_the_limit_is_refused()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        var tooBig = new byte[AccountService.MaxAvatarBytes + 1];
        Png.CopyTo(tooBig, 0);

        var response = await As(ann).PutAsync("/api/auth/me/avatar", Form(tooBig));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await NewContext().UserAvatars.AnyAsync());
    }

    [Fact]
    public async Task Replacing_and_removing_move_the_version_on_so_no_cache_shows_the_old_one()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test");
        await As(ann).PutAsync("/api/auth/me/avatar", Form(Png));

        var replaced = await As(ann).PutAsync("/api/auth/me/avatar", Form(Webp));
        Assert.Equal($"/api/users/{ann.Id}/avatar?v=2", AvatarUrl(await Json(replaced)));
        Assert.Equal(1, await NewContext().UserAvatars.CountAsync());

        var removed = await As(ann).DeleteAsync("/api/auth/me/avatar");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Null(AvatarUrl(await Json(removed)));
        Assert.Equal(HttpStatusCode.NotFound, (await As(ann).GetAsync($"/api/users/{ann.Id}/avatar?v=2")).StatusCode);

        // Set again after removal: a new version, never one a browser may still hold for the old picture.
        var again = await As(ann).PutAsync("/api/auth/me/avatar", Form(Png));
        Assert.Equal($"/api/users/{ann.Id}/avatar?v=4", AvatarUrl(await Json(again)));
    }

    [Fact]
    public async Task The_picture_shows_on_tickets_and_in_the_assignee_picker()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test", WorkspaceRole.Admin);
        var client = As(ann);
        await client.PutAsync("/api/auth/me/avatar", Form(Png));
        var board = await Json(await client.PostAsJsonAsync("/api/boards", new { name = "Launch", prefix = "LCH" }));
        var boardId = board.GetProperty("id").GetString();
        var columnId = board.GetProperty("columns")[1].GetProperty("id").GetString();
        var ticket = await Json(await client.PostAsJsonAsync($"/api/boards/{boardId}/tickets", new { columnId, title = "Poster" }));

        var assigned = await Json(await client.PostAsJsonAsync(
            $"/api/boards/{boardId}/tickets/{ticket.GetProperty("id").GetString()}/assignees", new { userId = ann.Id }));
        var assignable = await Json(await client.GetAsync($"/api/boards/{boardId}/assignable-users"));

        var expected = $"/api/users/{ann.Id}/avatar?v=1";
        Assert.Equal(expected, AvatarUrl(assigned.GetProperty("assignees")[0]));
        Assert.Equal(expected, AvatarUrl(assigned.GetProperty("createdBy")));
        Assert.Equal(expected, AvatarUrl(assignable.EnumerateArray().Single()));
    }

    [Fact]
    public async Task The_picture_shows_in_the_user_list_and_the_board_members()
    {
        var ann = await TestUsers.AddAsync(Db, "ann@example.test", WorkspaceRole.Admin);
        var bob = await TestUsers.AddAsync(Db, "bob@example.test");
        var client = As(ann);
        await client.PutAsync("/api/auth/me/avatar", Form(Png));
        var board = await Json(await client.PostAsJsonAsync("/api/boards", new { name = "Launch", prefix = "LCH" }));
        var boardId = board.GetProperty("id").GetString();

        var users = (await Json(await client.GetAsync("/api/users"))).EnumerateArray()
            .ToDictionary(u => u.GetProperty("id").GetGuid(), AvatarUrl);
        var members = (await Json(await client.GetAsync($"/api/boards/{boardId}/members"))).EnumerateArray().ToList();

        var expected = $"/api/users/{ann.Id}/avatar?v=1";
        Assert.Equal(expected, users[ann.Id]);
        Assert.Null(users[bob.Id]);
        Assert.Equal(expected, AvatarUrl(Assert.Single(members)));
    }
}
