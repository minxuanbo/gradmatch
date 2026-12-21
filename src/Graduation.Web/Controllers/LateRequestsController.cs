using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

public sealed class LateRequestsController(ILateRequestStore store) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;

    [HttpGet("/me/late-applications"), RequiresPermission("application.submit")]
    public Task<IActionResult> Mine([FromQuery] long? topicId, CancellationToken token, int page = 1) =>
        Show(false, topicId, page, token);

    [HttpGet("/late-applications"), RequiresPermission("late.review")]
    public Task<IActionResult> Queue(CancellationToken token, int page = 1) => Show(true, null, page, token);

    [HttpPost("/me/late-applications/{topicId:long}"), RequiresPermission("application.submit")]
    public async Task<IActionResult> Submit([FromRoute] long topicId, [FromForm] string? reason,
        [FromForm] string? statement, [FromForm] bool confirmed, CancellationToken token)
    {
        if (topicId <= 0) return BadRequest();
        reason = reason?.ReplaceLineEndings("\n").Trim();
        statement = statement?.ReplaceLineEndings("\n").Trim();
        ViewData["Reason"] = reason;
        ViewData["Statement"] = statement;
        if (!ModelState.IsValid || !confirmed || reason is not { Length: > 0 and <= 500 }
            || statement is not { Length: > 0 and <= 2000 })
            return await Show(false, topicId, 1, token, LateIssue.Invalid);
        try
        {
            await store.SubmitAsync(Actor, topicId, reason, statement, token);
            return Back("/me/late-applications", "补报申请已提交，等待教务审批。请在这里查看进度。");
        }
        catch (LateRequestException e) { return await Show(false, topicId, 1, token, e.Issue); }
    }

    [HttpPost("/late-applications/{id:long}"), RequiresPermission("late.review")]
    public async Task<IActionResult> Decide([FromRoute] long id, [FromForm] byte[]? version, [FromForm] string? decision,
        [FromForm] string? feedback, [FromForm] bool confirmed, CancellationToken token, [FromQuery] int page = 1)
    {
        if (id <= 0 || page < 1) return BadRequest();
        feedback = feedback?.Trim();
        var accept = decision == "accept";
        if (!ModelState.IsValid || !confirmed || version?.Length != 8 || decision is not ("accept" or "decline")
            || !accept && feedback is not { Length: > 0 and <= 500 })
            return await Show(true, null, page, token, LateIssue.Invalid);
        try
        {
            await store.DecideAsync(Actor, id, version, accept, accept ? null : feedback, token);
            return Back("/late-applications", accept ? "已生成待审核报名，请由指导教师审核。" : "已驳回补报申请，学生可查看原因。");
        }
        catch (LateRequestException e) { return await Show(true, null, page, token, e.Issue); }
    }

    private async Task<IActionResult> Show(bool manage, long? topicId, int page, CancellationToken token,
        LateIssue issue = LateIssue.None)
    {
        if (issue is LateIssue.Forbidden or LateIssue.Self) return Forbid();
        if (page < 1 || topicId <= 0 || !ModelState.IsValid && issue == LateIssue.None) return BadRequest();
        try
        {
            var result = await store.ReadAsync(Actor, manage, topicId, page, token);
            if (topicId.HasValue && result.Target is null) issue = LateIssue.Topic;
            if (issue != LateIssue.None)
            {
                Response.StatusCode = issue switch { LateIssue.Invalid => 400, LateIssue.Unavailable => 503, _ => 409 };
                ViewData["Issue"] = issue;
            }
            return View("Index", result);
        }
        catch (LateRequestException e)
        {
            return e.Issue == LateIssue.Forbidden ? Forbid() : StatusCode(503, "补报服务暂不可用，请稍后刷新。");
        }
    }

    private IActionResult Back(string path, string message)
    {
        TempData["LateMessage"] = message;
        Response.Headers.Location = path;
        return StatusCode(303);
    }
}
