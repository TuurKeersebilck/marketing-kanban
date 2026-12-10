using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

[Route("api/settings/email")]
public sealed class EmailSettingsController(TestEmailService testEmail) : ApiControllerBase
{
    /// <summary>Queues a test email to the caller. 202: it is sent by the outbox worker within seconds.</summary>
    [HttpPost("test")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public async Task<ActionResult<TestEmailQueued>> SendTest(CancellationToken ct) =>
        Accepted(await testEmail.SendToSelfAsync(ct));
}
