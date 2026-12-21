using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using Graduation.Application.Authentication;
using Graduation.Application.Users;
using Graduation.Web.Authentication;
using Graduation.Web.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web.Controllers;

[Route("users/import"), RequiresPermission("user.create"), RequiresPermission("user.grant")]
public sealed class UserImportController(IUserStore store, IDataProtectionProvider protection) : Controller
{
    private SessionKey Actor => CookieSessionEvents.ReadKey(User)!.Value;
    private ITimeLimitedDataProtector Protector => protection.CreateProtector(
        "UserImport.v1", Actor.UserId.ToString(), Actor.Version.ToString()).ToTimeLimitedDataProtector();

    [HttpGet("")]
    public IActionResult Index() => View(new ImportPage());

    [HttpGet("template")]
    public async Task<IActionResult> Template(CancellationToken ct)
    {
        try
        {
            var options = await store.OptionsAsync(Actor, ct);
            return File(UserWorkbook.Template(options.Majors), UserWorkbook.Mime, "师生批量导入模板.xlsx");
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    [HttpPost("preview"), RequestSizeLimit(2 * UserWorkbook.MaxBytes)]
    public async Task<IActionResult> Preview(IFormFile? file, CancellationToken ct)
    {
        if (file is not { Length: > 0 and <= UserWorkbook.MaxBytes } ||
            !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || Request.Form.Files.Count != 1)
            return Invalid("请选择一份不超过 1 MB 的 .xlsx 文件。");
        List<ImportLine> lines;
        try
        {
            using var stream = file.OpenReadStream();
            lines = UserWorkbook.Read(stream);
        }
        catch (FormatException ex) { return Invalid(ex.Message); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or XmlException or NotSupportedException or ArgumentException)
        {
            return Invalid("无法读取表格，请重新下载模板，填写后另存为未加密的 .xlsx 文件。");
        }
        try
        {
            var (users, errors) = UserImport.Validate(lines, await store.OptionsAsync(Actor, ct));
            if (errors.Count > 0) return Invalid(errors.ToArray());
            var ticket = Protector.Protect(JsonSerializer.Serialize(users), TimeSpan.FromMinutes(15));
            return View("Index", new ImportPage(users, ticket));
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    [HttpPost("confirm"), RequestSizeLimit(2 * UserWorkbook.MaxBytes)]
    public async Task<IActionResult> Confirm([FromForm] string? ticket, CancellationToken ct)
    {
        const string expired = "预览已失效，请重新上传表格并核对。";
        if (string.IsNullOrEmpty(ticket)) return Invalid(expired);
        List<ImportCandidate>? preview;
        try
        {
            preview = JsonSerializer.Deserialize<List<ImportCandidate>>(Protector.Unprotect(ticket));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return Invalid(expired);
        }
        if (preview == null) return Invalid(expired);
        try
        {
            var (users, errors) = UserImport.Validate(preview.Select(x => x.Line).ToList(), await store.OptionsAsync(Actor, ct));
            if (errors.Count > 0) return Invalid(errors.ToArray());
            if (!users.SequenceEqual(preview)) return Invalid("角色或专业已变更，请重新上传核对。");

            // 密码散列在事务外计算，避免占用全局写锁。明文仅随成功响应交付给当前操作者。
            var inserts = new List<ImportAccount>();
            var passwords = new List<string[]>();
            foreach (var (line, user) in users)
            {
                ct.ThrowIfCancellationRequested();
                var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
                inserts.Add(new(line.Row, user, AccountPasswords.Hash(new(0, user.Login), password)));
                passwords.Add([line.Identity, user.Login, user.DisplayName, password]);
            }
            var result = Convert.ToBase64String(UserWorkbook.Passwords(passwords));
            await store.ImportAsync(Actor, inserts, ct);
            return View("Index", new ImportPage(users, PasswordFile: result));
        }
        catch (UserOperationException ex) { return Failure(ex); }
    }

    private IActionResult Failure(UserOperationException ex)
    {
        if (ex.Failure == UserFailure.Forbidden) return Forbid();
        string? reason = ex.Failure switch
        {
            UserFailure.Login => "登录名已存在",
            UserFailure.Student => "学号已存在",
            UserFailure.Employee => "工号已存在",
            UserFailure.Role => "角色已不可用",
            UserFailure.Invalid => "用户资料或专业无效",
            _ => null
        };
        if (reason == null)
        {
            Response.StatusCode = 503;
            return View("Index", new ImportPage(Errors: ["暂时无法确认操作结果，请先返回用户列表核对，再决定是否重试。"]));
        }
        Response.StatusCode = 409;
        return View("Index", new ImportPage(Errors: [$"第 {ex.Row} 行：{reason}。本批未创建任何账号，请修改后重新上传。"]));
    }

    private ViewResult Invalid(params string[] errors)
    {
        Response.StatusCode = 400;
        return View("Index", new ImportPage(Errors: errors));
    }
}

public sealed record ImportPage(List<ImportCandidate>? Users = null, string? Ticket = null,
    string? PasswordFile = null, string[]? Errors = null);
