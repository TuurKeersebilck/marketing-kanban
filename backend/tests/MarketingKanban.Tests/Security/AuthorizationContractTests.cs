using MarketingKanban.Api.Authorization;
using MarketingKanban.Api.Controllers;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Security;

/// <summary>
/// Pins who can reach every endpoint. Adding an endpoint, or changing how an existing one is
/// protected, fails these tests until the table below is updated: access is always a deliberate
/// decision, never inherited by accident from the controller an action was pasted into.
/// An endpoint that needs a permission declares it with [RequiresPermission] and shows up here as
/// "Permission:X"; the service still does the check, and PermissionDeclarationFilter fails the
/// request if it didn't. Plain "Authenticated" is only for endpoints every signed-in user may call.
/// The inventory reads per-endpoint metadata only: if auth (#7) adds a global FallbackPolicy or
/// RequireAuthorization() on MapControllers, teach EndpointInventory.AccessOf about it first.
/// </summary>
public class AuthorizationContractTests
{
    private const string Anonymous = EndpointInventory.Anonymous;
    private static string Requires(Permission permission) => $"Permission:{permission}";

    /// <summary>Every endpoint and its access. Keep sorted by route. Explain each Anonymous entry.</summary>
    private static readonly Dictionary<string, string> Contract = new()
    {
        // Signing in can't require being signed in. Rate-limited per IP and per email.
        ["POST /api/auth/login"] = Anonymous,
        // Google sign-in (#200): starts the trip to Google, and asks for the link that connects an account. Google's way
        // back, GET /api/auth/google/callback, is served by the authentication handler and isn't an endpoint.
        ["POST /api/auth/google"] = Anonymous,
        ["POST /api/auth/connect-link"] = Anonymous,
        // Idempotent: ends the session if there is one, so an expired cookie can still log out.
        ["POST /api/auth/logout"] = Anonymous,
        ["GET /api/auth/me"] = EndpointInventory.Authenticated,
        ["PUT /api/auth/me"] = EndpointInventory.Authenticated,
        // Profile pictures (#139): your own is set by you; anyone's is shown to everyone signed in (by GUID).
        ["PUT /api/auth/me/avatar"] = EndpointInventory.Authenticated,
        ["DELETE /api/auth/me/avatar"] = EndpointInventory.Authenticated,
        ["GET /api/users/{userId:guid}/avatar"] = EndpointInventory.Authenticated,
        ["POST /api/auth/change-password"] = EndpointInventory.Authenticated,
        // Forgotten password: always 202, never reveals whether the email exists. Rate-limited per IP.
        ["POST /api/auth/forgot-password"] = Anonymous,
        // Proof is the emailed one-hour token. Rate-limited per IP.
        ["POST /api/auth/reset-password"] = Anonymous,
        ["GET /api/boards"] = EndpointInventory.Authenticated,
        ["POST /api/boards"] = Requires(Permission.BoardCreate),
        ["POST /api/boards/import/trello"] = Requires(Permission.BoardCreate),
        ["POST /api/boards/import/trello/preview"] = Requires(Permission.BoardCreate),
        ["GET /api/boards/{boardId:guid}"] = Requires(Permission.BoardView),
        // Changing the prefix also needs BoardChangePrefix, checked in BoardService.UpdateAsync with HasAsync
        // (without it the sent prefix is ignored). Guarded by BoardTests.A_board_admin_renames_but_their_prefix_is_ignored.
        ["PUT /api/boards/{boardId:guid}"] = Requires(Permission.BoardManage),
        ["GET /api/boards/{boardId:guid}/auto-archive"] = Requires(Permission.BoardManage),
        ["PUT /api/boards/{boardId:guid}/auto-archive"] = Requires(Permission.BoardManage),
        ["PUT /api/boards/{boardId:guid}/fields"] = Requires(Permission.BoardManage),
        ["POST /api/boards/{boardId:guid}/fields"] = Requires(Permission.BoardManage),
        ["GET /api/feedback"] = Requires(Permission.WorkspaceManageSettings),
        ["GET /api/feedback/open-count"] = Requires(Permission.WorkspaceManageSettings),
        ["GET /api/feedback/{id:guid}"] = Requires(Permission.WorkspaceManageSettings),
        ["PUT /api/feedback/{id:guid}/done"] = Requires(Permission.WorkspaceManageSettings),
        ["DELETE /api/feedback/{id:guid}"] = Requires(Permission.WorkspaceManageSettings),
        ["GET /api/boards/{boardId:guid}/description-templates"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/description-templates"] = Requires(Permission.BoardManage),
        ["PUT /api/boards/{boardId:guid}/description-templates/{templateId:guid}"] = Requires(Permission.BoardManage),
        ["DELETE /api/boards/{boardId:guid}/description-templates/{templateId:guid}"] = Requires(Permission.BoardManage),
        // The caller's own, whatever their role (#261).
        ["GET /api/boards/{boardId:guid}/saved-filters"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/saved-filters"] = Requires(Permission.BoardView),
        ["PUT /api/boards/{boardId:guid}/saved-filters/{filterId:guid}"] = Requires(Permission.BoardView),
        ["DELETE /api/boards/{boardId:guid}/saved-filters/{filterId:guid}"] = Requires(Permission.BoardView),
        ["GET /api/boards/{boardId:guid}/activity"] = Requires(Permission.BoardManage),
        ["GET /api/boards/{boardId:guid}/activity/people"] = Requires(Permission.BoardManage),
        ["GET /api/boards/{boardId:guid}/deletions"] = Requires(Permission.BoardManage),
        ["POST /api/boards/{boardId:guid}/deletions/{deletionId:guid}/restore"] = Requires(Permission.BoardManage),
        ["DELETE /api/boards/{boardId:guid}/deletions/{deletionId:guid}"] = Requires(Permission.BoardManage),
        ["PUT /api/boards/{boardId:guid}/fields/{fieldId:guid}"] = Requires(Permission.BoardManage),
        ["GET /api/boards/{boardId:guid}/fields/{fieldId:guid}/usage"] = Requires(Permission.BoardManage),
        ["DELETE /api/boards/{boardId:guid}/fields/{fieldId:guid}"] = Requires(Permission.BoardManage),
        ["PUT /api/boards/{boardId:guid}/tickets/{ticketId:guid}/fields/{fieldId:guid}"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/archive"] = Requires(Permission.BoardArchive),
        ["DELETE /api/boards/{boardId:guid}"] = Requires(Permission.BoardDelete),
        ["POST /api/boards/{boardId:guid}/columns"] = Requires(Permission.BoardManage),
        ["PUT /api/boards/{boardId:guid}/columns/{columnId:guid}"] = Requires(Permission.BoardManage),
        ["POST /api/boards/{boardId:guid}/columns/{columnId:guid}/move"] = Requires(Permission.BoardManage),
        ["DELETE /api/boards/{boardId:guid}/columns/{columnId:guid}"] = Requires(Permission.BoardManage),
        ["POST /api/boards/{boardId:guid}/invites"] = Requires(Permission.BoardInvite),
        ["GET /api/boards/{boardId:guid}/invites"] = Requires(Permission.BoardInvite),
        ["DELETE /api/boards/{boardId:guid}/invites/{id:guid}"] = Requires(Permission.BoardInvite),
        ["GET /api/boards/{boardId:guid}/members"] = Requires(Permission.BoardView),
        ["PUT /api/boards/{boardId:guid}/members/{userId:guid}"] = Requires(Permission.BoardManageMembers),
        ["GET /api/boards/{boardId:guid}/tickets"] = Requires(Permission.BoardView),
        ["GET /api/boards/{boardId:guid}/tickets/search"] = Requires(Permission.BoardView),
        ["GET /api/boards/{boardId:guid}/tickets/{ticketId:guid}"] = Requires(Permission.BoardView),
        ["GET /api/boards/{boardId:guid}/tickets/{ticketId:guid}/activity"] = Requires(Permission.BoardView),
        ["GET /api/boards/{boardId:guid}/tickets/number/{number:int}"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/tickets"] = Requires(Permission.TicketCreate),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/duplicate"] = Requires(Permission.TicketCreate),
        ["PUT /api/boards/{boardId:guid}/tickets/{ticketId:guid}"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/move"] = Requires(Permission.TicketEdit),
        ["PUT /api/boards/{boardId:guid}/tickets/{ticketId:guid}/due-date"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/move-to-board"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/bulk"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/bulk/move-back"] = Requires(Permission.TicketEdit),
        ["GET /api/boards/{boardId:guid}/assignable-users"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/labels"] = Requires(Permission.TicketEdit),
        ["DELETE /api/boards/{boardId:guid}/tickets/{ticketId:guid}/labels/{labelId:guid}"] = Requires(Permission.TicketEdit),
        ["GET /api/boards/{boardId:guid}/labels"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/labels"] = Requires(Permission.LabelCreate),
        ["PUT /api/boards/{boardId:guid}/labels/{labelId:guid}"] = Requires(Permission.BoardManage),
        ["DELETE /api/boards/{boardId:guid}/labels/{labelId:guid}"] = Requires(Permission.BoardManage),
        ["GET /api/boards/{boardId:guid}/tickets/{ticketId:guid}/attachments"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/attachments"] = Requires(Permission.TicketEdit),
        ["GET /api/boards/{boardId:guid}/attachments/{attachmentId:guid}"] = Requires(Permission.BoardView),
        ["DELETE /api/boards/{boardId:guid}/attachments/{attachmentId:guid}"] = Requires(Permission.TicketEdit),
        ["PUT /api/boards/{boardId:guid}/tickets/{ticketId:guid}/reporter"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/assignees"] = Requires(Permission.TicketEdit),
        ["DELETE /api/boards/{boardId:guid}/tickets/{ticketId:guid}/assignees/{userId:guid}"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/watchers"] = Requires(Permission.TicketWatch),
        ["DELETE /api/boards/{boardId:guid}/tickets/{ticketId:guid}/watchers/{userId:guid}"] = Requires(Permission.TicketWatch),
        ["GET /api/boards/{boardId:guid}/recurring"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/recurring"] = Requires(Permission.RecurringManage),
        ["PUT /api/boards/{boardId:guid}/recurring/{id:guid}"] = Requires(Permission.RecurringManage),
        ["POST /api/boards/{boardId:guid}/recurring/{id:guid}/pause"] = Requires(Permission.RecurringManage),
        ["POST /api/boards/{boardId:guid}/recurring/{id:guid}/resume"] = Requires(Permission.RecurringManage),
        ["DELETE /api/boards/{boardId:guid}/recurring/{id:guid}"] = Requires(Permission.RecurringManage),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/archive"] = Requires(Permission.TicketEdit),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/restore"] = Requires(Permission.TicketEdit),
        ["DELETE /api/boards/{boardId:guid}/tickets/{ticketId:guid}"] = Requires(Permission.TicketDelete),
        ["GET /api/boards/{boardId:guid}/tickets/{ticketId:guid}/comments"] = Requires(Permission.BoardView),
        ["POST /api/boards/{boardId:guid}/tickets/{ticketId:guid}/comments"] = Requires(Permission.TicketComment),
        // Author only, checked in CommentService (403 COMMENT_NOT_YOURS).
        ["PUT /api/boards/{boardId:guid}/comments/{commentId:guid}"] = Requires(Permission.TicketComment),
        // Author, or CommentDeleteAny (Board Admins), checked in CommentService.
        ["DELETE /api/boards/{boardId:guid}/comments/{commentId:guid}"] = Requires(Permission.TicketComment),
        ["DELETE /api/boards/{boardId:guid}/members/{userId:guid}"] = Requires(Permission.BoardManageMembers),
        ["POST /api/boards/{boardId:guid}/restore"] = Requires(Permission.BoardArchive),
        ["POST /api/invites"] = Requires(Permission.WorkspaceManageUsers),
        ["GET /api/invites"] = Requires(Permission.WorkspaceManageUsers),
        ["PUT /api/invites/{id:guid}"] = Requires(Permission.WorkspaceManageUsers),
        ["POST /api/invites/{id:guid}/resend"] = Requires(Permission.WorkspaceManageUsers),
        ["DELETE /api/invites/{id:guid}"] = Requires(Permission.WorkspaceManageUsers),
        // Proof is the emailed seven-day invite token. Rate-limited per IP.
        ["POST /api/invites/accept"] = Anonymous,
        ["POST /api/invites/lookup"] = Anonymous,
        ["POST /api/settings/email/test"] = Requires(Permission.WorkspaceManageSettings),
        ["GET /api/settings/workspace"] = Requires(Permission.WorkspaceManageSettings),
        ["PUT /api/settings/workspace"] = Requires(Permission.WorkspaceManageSettings),
        ["GET /api/settings/notifications"] = Requires(Permission.WorkspaceManageSettings),
        ["PUT /api/settings/notifications/{notificationEvent}"] = Requires(Permission.WorkspaceManageSettings),
        // Everyone's own notification choices.
        ["GET /api/me/notifications"] = EndpointInventory.Authenticated,
        ["GET /api/me/inbox"] = EndpointInventory.Authenticated,
        ["POST /api/me/inbox/{id:guid}/read"] = EndpointInventory.Authenticated,
        ["POST /api/me/inbox/read-all"] = EndpointInventory.Authenticated,
        ["GET /api/search"] = EndpointInventory.Authenticated,
        ["GET /api/me/tasks"] = EndpointInventory.Authenticated,
        ["GET /api/calendar"] = EndpointInventory.Authenticated,
        ["GET /api/me/calendar-feed"] = EndpointInventory.Authenticated,
        ["POST /api/me/calendar-feed"] = EndpointInventory.Authenticated,
        ["DELETE /api/me/calendar-feed"] = EndpointInventory.Authenticated,
        // A calendar can't sign in (#260): the 256-bit secret in the address says whose feed it is. Read only, titles and dates,
        // the same 404 for anything else. Rate-limited per IP.
        ["GET /api/calendar/feed/{token}.ics"] = Anonymous,
        ["HEAD /api/calendar/feed/{token}.ics"] = Anonymous,
        ["GET /api/boards/overview"] = EndpointInventory.Authenticated,
        // Live updates (#35): signing in is enough to connect; joining a board checks BoardView in the hub.
        ["ANY /api/hubs/boards"] = EndpointInventory.Authenticated,
        ["ANY /api/hubs/boards/negotiate"] = EndpointInventory.Authenticated,
        ["PUT /api/me/notifications/{notificationEvent}"] = EndpointInventory.Authenticated,
        ["DELETE /api/me/notifications/{notificationEvent}"] = EndpointInventory.Authenticated,
        ["DELETE /api/settings/workspace/logo"] = Requires(Permission.WorkspaceManageSettings),
        ["PUT /api/settings/workspace/logo"] = Requires(Permission.WorkspaceManageSettings),
        ["GET /api/users"] = Requires(Permission.WorkspaceManageUsers),
        ["GET /api/users/lookup"] = EndpointInventory.Authenticated,
        ["POST /api/users/{userId:guid}/disable"] = Requires(Permission.WorkspaceManageUsers),
        ["POST /api/users/{userId:guid}/enable"] = Requires(Permission.WorkspaceManageUsers),
        ["POST /api/users/{userId:guid}/erase"] = Requires(Permission.WorkspaceManageUsers),
        ["PUT /api/users/{userId:guid}/role"] = Requires(Permission.WorkspaceManageUsers),
        // Name and logo: shown on the login page before signing in, and in emails.
        ["GET /api/workspace"] = Anonymous,
        // Mail clients load the logo from emails without a session. Only png/jpeg/webp, nosniff.
        ["GET /api/workspace/logo"] = Anonymous,
        // The privacy notice and terms (#239): people read them before they have an account.
        ["GET /api/legal/{kind}"] = Anonymous,
        ["GET /api/settings/legal"] = Requires(Permission.WorkspaceManageSettings),
        ["PUT /api/settings/legal/{kind}"] = Requires(Permission.WorkspaceManageSettings),
        ["PUT /api/settings/mcp"] = Requires(Permission.WorkspaceManageSettings),
        // AI assistants (#156). Only a bearer token of an approved connection, never the session cookie.
        ["POST /api/mcp/"] = $"Schemes:{MarketingKanban.Api.Mcp.McpTokenHandler.SchemeName}",
        // Where to sign in: public by nature.
        ["GET /.well-known/oauth-protected-resource/api/mcp"] = Anonymous,
        ["GET /.well-known/oauth-authorization-server"] = Anonymous,
        // An assistant introduces itself; stores and reveals nothing. Rate-limited per IP.
        ["POST /api/oauth/register"] = Anonymous,
        // Proof is the one-minute code with its PKCE verifier, or the refresh token. Rate-limited per IP.
        ["POST /api/oauth/token"] = Anonymous,
        // The consent page: the signed-in user connects their own account.
        ["GET /api/oauth/authorize"] = EndpointInventory.Authenticated,
        ["POST /api/oauth/authorize"] = EndpointInventory.Authenticated,
        ["GET /api/me/mcp"] = EndpointInventory.Authenticated,
        ["DELETE /api/me/mcp/{id:guid}"] = EndpointInventory.Authenticated,
        ["GET /api/settings/mcp/connections"] = Requires(Permission.WorkspaceManageUsers),
        ["DELETE /api/settings/mcp/connections/{id:guid}"] = Requires(Permission.WorkspaceManageUsers),
        // Docker healthcheck; reports only Healthy/Unhealthy.
        ["ANY /api/health"] = Anonymous,
    };

    [Fact]
    public void Every_endpoint_declares_its_access_explicitly()
    {
        var undeclared = EndpointInventory.Read()
            .Where(e => e.Access is EndpointInventory.Undeclared or EndpointInventory.AnonymousWithPermission)
            .Select(e => e.Route)
            .ToList();

        Assert.True(undeclared.Count == 0,
            "Add [Authorize], [RequiresPermission] or [AllowAnonymous] (and never [AllowAnonymous] with [RequiresPermission]) to: " + string.Join(", ", undeclared));
    }

    [Fact]
    public void Every_endpoint_matches_the_contract()
    {
        var actual = EndpointInventory.Read().ToDictionary(e => e.Route, e => e.Access);

        var problems = new List<string>();
        foreach (var (route, access) in actual)
        {
            if (!Contract.TryGetValue(route, out var expected))
                problems.Add($"NEW      {route} is {access}: add it to the contract");
            else if (expected != access)
                problems.Add($"CHANGED  {route} is {access}, contract says {expected}");
        }
        foreach (var route in Contract.Keys.Except(actual.Keys))
            problems.Add($"STALE    {route} is in the contract but no longer exists");

        Assert.True(problems.Count == 0, "Authorization contract violations:\n" + string.Join("\n", problems));
    }

    [Fact]
    public void An_unprotected_new_endpoint_is_caught()
    {
        // UnprotectedTestController has no [Authorize]/[AllowAnonymous]: exactly the mistake
        // these tests exist to catch.
        using var factory = new FactoryWithTestController();

        var inventory = EndpointInventory.Read(factory);

        var testEndpoint = Assert.Single(inventory, e => e.Route == "GET /api/contract-test/unprotected");
        Assert.Equal(EndpointInventory.Undeclared, testEndpoint.Access);
        Assert.DoesNotContain(testEndpoint.Route, Contract.Keys);
    }

    [Fact]
    public void Permissions_show_in_the_inventory_and_anonymous_plus_permission_is_caught()
    {
        using var factory = new FactoryWithTestController();

        var inventory = EndpointInventory.Read(factory).ToDictionary(e => e.Route, e => e.Access);

        Assert.Equal(Requires(Permission.BoardCreate), inventory["POST /api/permission-test/checked"]);
        Assert.Equal(EndpointInventory.AnonymousWithPermission,
            inventory["GET /api/contract-test/anonymous-with-permission"]);
    }

    private sealed class FactoryWithTestController() : ApiFactory(UnusedDatabase, "Production")
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
                services.AddControllers().AddApplicationPart(typeof(UnprotectedTestController).Assembly));
        }
    }
}

/// <summary>Deliberately declares no access: the contract tests must flag it.</summary>
[Route("api/contract-test")]
public sealed class UnprotectedTestController : ApiControllerBase
{
    [HttpGet("unprotected")]
    public IActionResult Unprotected() => NoContent();

    /// <summary>Anonymous wins over the permission's [Authorize]: the inventory must flag it.</summary>
    // ASP0026 warns about exactly this mistake at compile time; here it is the point of the test.
#pragma warning disable ASP0026
    [HttpGet("anonymous-with-permission")]
    [AllowAnonymous]
    [RequiresPermission(Permission.BoardCreate)]
    public IActionResult AnonymousWithPermission() => NoContent();
#pragma warning restore ASP0026
}
