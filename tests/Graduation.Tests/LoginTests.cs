using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

if (args is [var raceCommand, var racePath, var suite, var output]
    && (raceCommand == "--race-sql" && suite is "rounds" or "edges"
        || raceCommand == "--race28-sql" && suite is "rounds" or "edges" or "ordered" or "joint"))
{
    try { await TransactionRaceTests.RunAsync(racePath, suite, output, raceCommand == "--race28-sql"); }
    catch (Microsoft.Data.SqlClient.SqlException e)
    {
        Console.Error.WriteLine($"SQL {e.Number}，行 {e.LineNumber}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args is ["--race-check"])
{
    TransactionRaceTests.CheckEvidence();
    return;
}

if (args is ["--transfer-lead-offline", var transferMigration])
{
    TransferLeadOfflineTests.Run(transferMigration);
    return;
}

if (args is ["--verify-test-target", var targetPath])
{
    try
    {
        var target = Graduation.Infrastructure.Authentication.GraduationSqlConnection.ForCourseDatabase(
            AuthSecrets.Read(targetPath).ConnectionString);
        Require(target.InitialCatalog == "Graduation_Test", "目标不是 Graduation_Test。");
        Console.WriteLine("PASS SQL Client 离线确认目标 Graduation_Test，启用加密与证书验证");
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL SQL Client 离线目标检查（{error.GetType().Name}）。");
        Environment.ExitCode = 1;
    }
    return;
}

if (args is ["--ui26-host", var uiPath])
{
    var (host, address, _) = await TopicHttpTests.StartAsync(uiPath);
    await using var site = host;
    Console.WriteLine(address);
    await Console.In.ReadLineAsync();
    await site.StopAsync();
    return;
}

if (args is ["--result-sql", var resultPath])
{
    await ResultHttpTests.RunSqlAsync(resultPath);
    return;
}

if (args is ["--result-release-sql", var releasePath])
{
    await ResultReleaseHttpTests.RunSqlAsync(releasePath);
    return;
}

if (args is ["--correction-sql", var correctionPath])
{
    await AdmissionCorrectionHttpTests.RunSqlAsync(correctionPath);
    return;
}

if (args is ["--statistics-sql", var statisticsPath])
{
    await StatisticsHttpTests.RunSqlAsync(statisticsPath);
    return;
}

if (args is ["--exit-sql", var exitPath, .. var exitOptions] && exitOptions is [] or ["--x06"])
{
    await ExitHttpTests.RunSqlAsync(exitPath, exitOptions.Length == 1);
    return;
}

if (args is ["--approve-sql", var approvalPath, .. var options] && options is [] or ["--exclusive"])
{
    await ApprovalHttpTests.RunSqlAsync(approvalPath, options.Length == 1);
    return;
}

if (args is ["--advisees-sql", var adviseesPath, .. var adviseesOptions] && adviseesOptions is [] or ["--read-only"])
{
    await AdviseesHttpTests.RunSqlAsync(adviseesPath, adviseesOptions.Length > 0);
    return;
}

if (args is ["--roster-sql", var rosterPath])
{
    await RosterHttpTests.RunSqlAsync(rosterPath);
    return;
}

if (args is ["--statement-sql", var statementPath])
{
    await StatementHttpTests.RunSqlAsync(statementPath);
    return;
}

if (args is ["--pdf-sql", var pdfPath])
{
    await PdfHttpTests.RunSqlAsync(pdfPath);
    return;
}

if (args is ["--apply-sql", var applyPath])
{
    await ApplicationHttpTests.RunSqlAsync(applyPath);
    return;
}

if (args is [var userCommand, var userSecrets] && userCommand is "--users-sql" or "--user-roles-sql" or "--access-sql" or "--access28-sql")
{
    await UserHttpTests.RunAsync(userSecrets, userCommand);
    return;
}

if (args is ["--catalog-sql", var catalogPath])
{
    await PermissionCatalogTests.SqlAsync(catalogPath);
    return;
}

if (args is ["--roles-http"] or ["--roles-sql", _])
{
    await RoleHttpTests.RunAsync(args.ElementAtOrDefault(1));
    return;
}

if (args is ["--deployment-plan", var folder, var targetDatabase])
{
    foreach (var (name, batches) in AuthDatabaseDeployment.Plan(folder, targetDatabase))
    {
        var bindings = batches.Index().Where(item => item.Item.BindLogin).Select(item => item.Index + 1);
        Console.WriteLine(name + (bindings.Any() ? " @AppLogin=" + string.Join(",", bindings) : ""));
    }
    return;
}

if (args is ["--deploy-auth", var directory, var deploymentPath, var appPath, .. var flags]
    && (flags.Length == 0 || flags is ["--ready-test-accounts"] or ["--upgrade-rules"]))
{
    try { await AuthDatabaseDeployment.RunAsync(directory, deploymentPath, appPath, flags is ["--ready-test-accounts"], flags is ["--upgrade-rules"]); }
    catch (InvalidOperationException error)
    {
        Console.Error.WriteLine(error.Message);
        Environment.ExitCode = 1;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"部署失败，请检查文件、环境和配置（{error.GetType().Name}）。");
        Environment.ExitCode = 1;
    }
    return;
}

if (args is ["--joint-sql", var jointPath])
{
    await JointRightsHttpTests.RunSqlAsync(jointPath);
    return;
}

if (args is ["--leave-joint-sql", var leaveJointPath])
{
    await LeaveJointHttpTests.RunSqlAsync(leaveJointPath);
    return;
}

if (args is ["--remove-joint-sql", var removeJointPath])
{
    await RemoveJointTests.RunSqlAsync(removeJointPath);
    return;
}

if (args is ["--transfer-lead-sql", var transferLeadPath])
{
    await TransferLeadTests.RunSqlAsync(transferLeadPath);
    return;
}

if (args is ["--remove-joint-check"])
{
    RemoveJointTests.OfflineContract();
    return;
}

if (args is ["--several-topics-sql", var severalTopicsPath])
{
    await SeveralTopicsHttpTests.RunSqlAsync(severalTopicsPath);
    return;
}

if (args is ["--change-sql", var changePath])
{
    await TopicChangeHttpTests.RunSqlAsync(changePath);
    return;
}

if (args is ["--close-topic-sql", var closeTopicPath])
{
    await CloseTopicHttpTests.RunSqlAsync(closeTopicPath);
    return;
}

if (args is ["--reply-sql", var replySecretPath])
{
    await ReplyHttpTests.RunSqlAsync(replySecretPath);
    return;
}

if (args is ["--invite-sql", var inviteSecretPath])
{
    await InvitationHttpTests.RunSqlAsync(inviteSecretPath);
    return;
}

if (args is ["--response-time", ..])
{
    if (args is not [_, var performancePath, var startYear, "--exclusive", .. var traceFlags]
        || traceFlags is not ([] or ["--diagnose"])
        || !int.TryParse(startYear, out var year) || year is < 2500 or > 9980 || year % 10 != 0)
        throw new ArgumentException("主会话确认独占后使用 --response-time <本机配置> <起始学年> --exclusive [--diagnose]。");
    await ResponseTimeTests.RunAsync(performancePath, year, traceFlags.Length == 1);
    return;
}

if (args is ["--discovery-sql", var discoveryPath])
{
    await DiscoveryHttpTests.RunSqlAsync(discoveryPath);
    return;
}

if (args is ["--favorites-http"])
{
    await FavoritesHttpTests.OfflineAsync();
    return;
}

if (args is ["--favorites-sql", var favoritesPath])
{
    await FavoritesHttpTests.RunSqlAsync(favoritesPath);
    return;
}

if (args is ["--topic-sql", var topicSecretPath])
{
    await TopicHttpTests.RunSqlAsync(topicSecretPath);
    return;
}

if (args is ["--withdraw-sql", var withdrawalPath])
{
    await WithdrawalHttpTests.RunSqlAsync(withdrawalPath);
    return;
}

if (args is ["--batch-sql", var batchSecretPath])
{
    await BatchHttpTests.RunSqlAsync(batchSecretPath);
    return;
}

if (args is ["--manage-sql", var manageSecretPath])
{
    await CoreRecordsHttpTests.RunSqlAsync(manageSecretPath);
    return;
}

if (args is [var command, var secretPath] && command is "--sql" or "--password-sql" or "--first-password-sql" or "--auth28-sql")
{
    await AuthSqlHttpTests.RunAsync(secretPath, command);
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
    EnvironmentName = "Production"
});
builder.Logging.ClearProviders();

if (args is ["--catalog-http"])
{
    await PermissionCatalogTests.OfflineAsync(builder);
    return;
}

if (args is ["--correction-http"])
{
    await AdmissionCorrectionHttpTests.OfflineAsync(builder);
    return;
}

if (args is ["--menu-http"])
{
    await MenuHttpTests.RunAsync(builder);
    return;
}
if (args is ["--exit-history-http"])
{
    await ExitHistoryHttpTests.RunOfflineAsync();
    return;
}
if (args is ["--audit-log-http"])
{
    await AuditLogHttpTests.RunOfflineAsync();
    return;
}
if (args is ["--audit-log-sql", var auditPath])
{
    await AuditLogHttpTests.RunSqlAsync(auditPath);
    return;
}
if (args is ["--exit-history-sql", var exitHistoryPath])
{
    await ExitHistoryHttpTests.RunSqlAsync(exitHistoryPath);
    return;
}
if (args.Length != 0)
    throw new ArgumentException("无库 HTTP 测试可用无参数、--roles-http、--menu-http、--catalog-http、--correction-http、--favorites-http 或 --exit-history-http；数据库验收入口包括 --sql / --password-sql / --first-password-sql / --batch-sql / --manage-sql / --topic-sql / --users-sql / --user-roles-sql / --access-sql / --invite-sql / --discovery-sql / --reply-sql / --joint-sql / --leave-joint-sql / --remove-joint-sql / --transfer-lead-sql / --several-topics-sql / --change-sql / --close-topic-sql / --apply-sql / --withdraw-sql / --statement-sql / --pdf-sql / --roster-sql / --advisees-sql / --approve-sql / --exit-sql / --result-sql / --statistics-sql / --catalog-sql / --correction-sql / --exit-history-sql / --favorites-sql 和本机秘密文件路径。");

await using var app = WebProgram.Build(builder);
app.Urls.Add("http://127.0.0.1:0");
await app.StartAsync();

using var client = Create(new Uri(app.Urls.Single()));

foreach (var path in new[] { "/Home/Privacy", "/WeatherForecast", "/swagger/index.html", "/debug", "/test/permission/account.self" })
{
    using var page = await client.GetAsync(path);
    Require(page.StatusCode == HttpStatusCode.NotFound, $"生产站点不应公开 {path}。");
}
Console.WriteLine("PASS 模板、调试及测试路由均返回 404");
await LoginPageShowsChineseFormWithLabeledFields();
await EmptyPasswordReturnsFieldErrorAndKeepsAccount();
await LoginUnavailableDoesNotStartSession();
await LoginWithoutAntiforgeryTokenIsRejected();
await AnonymousWorkspaceRequiresLogin();
await CoreRecordsHttpTests.RunAsync();
await BatchHttpTests.AnonymousRequiresLoginAsync(client);
await BatchHttpTests.ReviewOrderAsync();
await TopicHttpTests.AnonymousRequiresLoginAsync(client);
await InvitationHttpTests.AnonymousRequiresLoginAsync(client);
await ReplyHttpTests.AnonymousRequiresLoginAsync(client);
await LeaveJointHttpTests.AnonymousRequiresLoginAsync(client);
using (var removeJoint = await client.PostAsync("/topics/1/invitations/1/remove", null))
    Require(removeJoint.StatusCode == HttpStatusCode.Unauthorized, $"匿名移除联指应返回 401，实际 {(int)removeJoint.StatusCode}。");
Console.WriteLine("PASS 匿名移除联指返回 401");
await TransferLeadTests.AnonymousRequiresLoginAsync(client);
await DiscoveryHttpTests.AnonymousRequiresLoginAsync(client);
await FavoritesHttpTests.AnonymousRequiresLoginAsync(client);
await UserHttpTests.AnonymousRequiresLoginAsync(client);
await ApplicationHttpTests.AnonymousRequiresLoginAsync(client);
await ApplicationHttpTests.InvalidStatementAsync();
await CloseTopicHttpTests.AnonymousRequiresLoginAsync(client);
await CloseTopicHttpTests.InvalidRequestAsync();
await PdfTests.OfflineAsync();
using var pdf = await client.GetAsync("/applications/1/pdf");
Require(pdf.StatusCode == HttpStatusCode.Redirect && pdf.Headers.Location?.AbsolutePath == "/login",
    $"匿名下载附件应跳转登录，实际 {(int)pdf.StatusCode}。");
Console.WriteLine("PASS 匿名下载附件跳转登录");
await WithdrawalHttpTests.AnonymousRequiresLoginAsync(client);
await RosterHttpTests.AnonymousRequiresLoginAsync(client);
ResponseTimeTests.CheckReport();
await ResponseTimeTests.CheckSqlTraceAsync();
await ExitHttpTests.AnonymousRequiresLoginAsync(client);
await ResultHttpTests.AnonymousRequiresLoginAsync(client);
await AdmissionCorrectionHttpTests.AnonymousRequiresLoginAsync(client);
await ExitHistoryHttpTests.RunOfflineAsync();
await AuditLogHttpTests.RunOfflineAsync();
ReviewContractTests.OfflineContracts();
await ReviewContractTests.DemoPasswordAsync();
await ReviewContractTests.AuthenticationAsync();
await ReviewContractTests.FilteredRedirectsAsync();
await ReviewContractTests.UserImportAsync();
await ResultReleaseHttpTests.OfflineAsync();
await ResultReleaseHttpTests.OfflineDisplaysAsync();
await StatisticsHttpTests.AnonymousRequiresLoginAsync(client);
await StatisticsHttpTests.OfflineAsync();
using var advisees = await client.GetAsync("/me/advisees");
Require(advisees.StatusCode == HttpStatusCode.Redirect && advisees.Headers.Location?.AbsolutePath == "/login",
    $"匿名访问我指导的学生应跳转登录，实际 {(int)advisees.StatusCode}。");
Console.WriteLine("PASS 匿名访问我指导的学生跳转登录");

async Task LoginPageShowsChineseFormWithLabeledFields()
{
    using var response = await client.GetAsync("/login");

    Require(response.StatusCode == HttpStatusCode.OK, $"GET /login 应返回 200，实际为 {(int)response.StatusCode}。");
    var html = await response.Content.ReadAsStringAsync();
    Require(html.Contains("毕设报名管理系统"), "缺少中文系统标题。");
    Require(html.Contains("<label for=\"Account\">账号"), "缺少关联账号输入框的标签。");
    Require(html.Contains("<label for=\"Password\">密码"), "缺少关联密码输入框的标签。");
    Require(html.Contains("type=\"password\""), "密码输入框应隐藏输入。");
    Console.WriteLine("PASS GET /login 显示中文登录表单");
}

async Task EmptyPasswordReturnsFieldErrorAndKeepsAccount()
{
    using var response = await SignInAsync(client, "student-example", "");

    Require(response.StatusCode == HttpStatusCode.BadRequest, $"空密码应返回 400，实际为 {(int)response.StatusCode}。");
    var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    Require(html.Contains("请输入密码"), "缺少密码必填错误。");
    Require(html.Contains("value=\"student-example\""), "提交失败应保留已输入的账号。");
    Console.WriteLine("PASS POST /login 缺少密码时返回字段错误并保留账号");
}

async Task LoginUnavailableDoesNotStartSession()
{
    const string syntheticPassword = "synthetic-form-value";
    using var response = await SignInAsync(client, "student-example", syntheticPassword);

    Require(response.StatusCode == HttpStatusCode.ServiceUnavailable, $"登录服务不可用应返回 503，实际为 {(int)response.StatusCode}。");
    Require(response.Headers.Location is null && !response.Headers.Contains("Set-Cookie"), "不可用时不应重定向或发放会话。");
    var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    Require(html.Contains("登录服务暂不可用，请稍后重试。"), "缺少可读的登录服务提示。");
    Require(!html.Contains(syntheticPassword), "响应不应回显密码。");
    Console.WriteLine("PASS POST /login 服务不可用时返回 503 且不建立会话");
}

async Task LoginWithoutAntiforgeryTokenIsRejected()
{
    using var form = new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["Account"] = "student-example",
        ["Password"] = "synthetic-form-value"
    });
    using var response = await client.PostAsync("/login", form);

    Require(response.StatusCode == HttpStatusCode.BadRequest, "缺少防伪令牌的提交应返回 400。");
    var message = await response.Content.ReadAsStringAsync();
    Require(message.Contains("请求未完成，请刷新页面后重试。"), "防伪校验失败应提供可读提示。");
    Console.WriteLine("PASS POST /login 缺少防伪令牌时拒绝提交");
}

async Task AnonymousWorkspaceRequiresLogin()
{
    using var page = await client.GetAsync("/workspace");
    Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.OriginalString.Contains("/login") == true,
        "匿名访问工作区应回到登录页。");
    using var logout = await client.PostAsync("/logout", null);
    Require(logout.StatusCode == HttpStatusCode.Unauthorized, "匿名登出请求应返回 401。");
    Require((await HtmlAsync(logout)).Contains("请重新登录"), "401 应明确提示重新登录。");
    Console.WriteLine("PASS 匿名读取工作区跳转登录，匿名写请求返回 401");
}
