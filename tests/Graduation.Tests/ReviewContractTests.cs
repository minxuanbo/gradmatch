using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Application.Topics;
using Graduation.Application.Users;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static AuthHttpClient;
using WebProgram = Graduation.Web.Program;

internal static partial class ReviewContractTests
{
    public static void OfflineContracts()
    {
        var root = Root();
        var leaveSql = File.ReadAllText(Path.Combine(root, "database/103-leave-joint.sql"));
        var removeSql = File.ReadAllText(Path.Combine(root, "database/105-remove-joint.sql"));
        var transferSql = File.ReadAllText(Path.Combine(root, "database/107-transfer-lead.sql"));
        var leaveProc = Block(leaveSql, @"CREATE OR ALTER PROCEDURE dbo\.LeaveJoint\b");
        var removeProc = Block(removeSql, @"CREATE OR ALTER PROCEDURE dbo\.RemoveJoint\b");
        Require(leaveSql.Contains("i.State = 'Accepted' AND t.State = 'Published'", StringComparison.Ordinal)
            && Regex.IsMatch(leaveProc,
                @"WHERE i\.Id = @InvitationId[\s\S]*?AND t\.State = 'Published'[\s\S]*?THROW 51700")
            && Regex.IsMatch(leaveProc,
                @"UPDATE i[\s\S]*?AND t\.State = 'Published';[\s\S]*?IF @@ROWCOUNT <> 1 THROW 51801"),
            "103 必须在收件箱、授权和写入阶段拒绝已撤回课题的 LeaveJoint。");
        Require(Regex.IsMatch(removeProc,
                @"WHERE i\.Id = @InvitationId[\s\S]*?AND t\.State = 'Published'[\s\S]*?THROW 51700")
            && Regex.IsMatch(removeProc,
                @"UPDATE i[\s\S]*?JOIN dbo\.Topic t[\s\S]*?AND t\.State = 'Published'[\s\S]*?IF @@ROWCOUNT <> 1 THROW 51801"),
            "105 必须在授权和写入阶段拒绝已撤回课题的 RemoveJoint。");
        var invitationList105 = Block(removeSql, @"CREATE OR ALTER PROCEDURE dbo\.InvitationList\b");
        var invitationList107 = Block(transferSql, @"CREATE OR ALTER PROCEDURE dbo\.InvitationList\b");
        Require(invitationList105.Length > 0
            && invitationList105.Contains("IF @State <> 'Published' THROW 51701", StringComparison.Ordinal)
            && Normalize(invitationList105) == Normalize(invitationList107),
            "105/107 的 InvitationList 必须保持同一已发布课题入口契约。");

        var web = typeof(WebProgram).Assembly;
        var rowVersion = web.GetType("Graduation.Web.RowVersion", throwOnError: true)!;
        var parse = rowVersion.GetMethod("ParseHex", BindingFlags.Public | BindingFlags.Static)!;
        var parsed = (byte[]?)parse.Invoke(null, ["0123456789ABCDEF"]);
        Require(parsed is { Length: 8 } && parsed.SequenceEqual(Convert.FromHexString("0123456789ABCDEF")),
            "共享 RowVersion 必须把 16 个十六进制字符解析为原始 8 字节。");
        foreach (var invalid in new string?[] { null, "", "0123456789ABCDE", "0123456789ABCDEF0",
                     new string('0', 32), "0123456789ABCDEG" })
            Require(parse.Invoke(null, [invalid]) is null, $"共享 RowVersion 不应接受无效版本：{invalid ?? "null"}。");
        var controllers = Directory.GetFiles(Path.Combine(root, "src/Graduation.Web/Controllers"), "*.cs");
        Require(controllers.All(path =>
                !File.ReadAllText(path).Contains("Convert.FromHexString", StringComparison.Ordinal)
                && !File.ReadAllText(path).Contains("new byte[16]", StringComparison.Ordinal))
            && controllers.Count(path => File.ReadAllText(path).Contains("RowVersion.ParseHex", StringComparison.Ordinal)) >= 10,
            "控制器版本校验必须统一走共享 RowVersion 解析。");

        var viewRoot = Path.Combine(root, "src/Graduation.Web/Views");
        var views = Directory.GetFiles(viewRoot, "*.cshtml", SearchOption.AllDirectories);
        foreach (var path in views)
        {
            var view = File.ReadAllText(path);
            var relative = Path.GetRelativePath(viewRoot, path);
            Require(!view.Contains("AddHours(", StringComparison.Ordinal),
                $"{relative} 不得手工按 UTC+8 偏移时间。");
            foreach (Match label in Regex.Matches(view, @"<label\b[^>]*>", RegexOptions.IgnoreCase))
            {
                var bound = label.Value.Contains("asp-for=", StringComparison.Ordinal);
                var forMatch = Regex.Match(label.Value, @"\sfor=""([^""]+)""");
                Require(bound || forMatch.Success, $"{relative} 存在未显式关联的 label：{label.Value}");
                if (!bound && forMatch.Success)
                    Require(view.Contains($"id=\"{forMatch.Groups[1].Value}\"", StringComparison.Ordinal)
                        || view.Contains($"asp-for=\"{forMatch.Groups[1].Value}\"", StringComparison.Ordinal),
                        $"{relative} 的 label for 缺少对应 id：{forMatch.Groups[1].Value}");
            }
        }
        var beijing = File.ReadAllText(Path.Combine(root, "src/Graduation.Web/Models/BeijingTime.cs"));
        Require(beijing.Contains("DisplayFormat = \"yyyy-MM-dd HH:mm\"", StringComparison.Ordinal)
            && beijing.Contains("TimeSpan.FromHours(8)", StringComparison.Ordinal)
            && beijing.Contains("CultureInfo.InvariantCulture", StringComparison.Ordinal),
            "北京时间格式必须固定为 yyyy-MM-dd HH:mm 且使用 UTC+8。");
        foreach (var relative in new[]
                 {
                     "Admissions/Index.cshtml", "Advisees/Index.cshtml", "Applications/Index.cshtml",
                     "AuditLog/Index.cshtml", "Batches/Index.cshtml",
                     "Discovery/Details.cshtml", "ExitHistory/Index.cshtml", "Favorites/Index.cshtml",
                     "Inbox/Index.cshtml", "Invitations/Index.cshtml", "Results/Index.cshtml", "Roster/Index.cshtml"
                 })
        {
            var view = File.ReadAllText(Path.Combine(viewRoot, relative));
            Require(view.Contains("北京", StringComparison.Ordinal)
                && view.Contains("BeijingTime.", StringComparison.Ordinal),
                $"{relative} 必须用北京时间显示并标明时区。");
        }
        var batchForm = File.ReadAllText(Path.Combine(viewRoot, "Batches/Form.cshtml"));
        Require(batchForm.Contains("北京时间", StringComparison.Ordinal),
            "Batches/Form.cshtml 必须标明时段输入为北京时间。");
        foreach (var relative in new[] { "AuditLog/Index.cshtml", "ExitHistory/Index.cshtml" })
        {
            var view = File.ReadAllText(Path.Combine(viewRoot, relative));
            Require(view.Contains("role=\"status\"", StringComparison.Ordinal)
                && view.Contains("正在加载", StringComparison.Ordinal),
                $"{relative} 缺少可访问的加载状态节点。");
        }
        Console.WriteLine("PASS 撤回课题拒绝、105/107 契约、共享 RowVersion 与视图标签/北京时间/加载静态契约");
    }

    private sealed class DemoAccountStore : IAccountAuthStore
    {
        public LoginAccount Login { get; private set; } = new(new(1, "S01"),
            AuthDatabaseDeployment.HashSeed("Graduation_Demo", "S01", "123456"), true, true, 1);

        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken token) =>
            Task.FromResult(login == Login.Account.Login ? Login : null);

        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken token) =>
            Task.FromResult(key.Version == Login.SessionVersion
                ? new AccountSession("学生", Login.MustChangePassword, new HashSet<string> { "account.self" }) : null);

        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken token) =>
            Task.FromResult<LoginAccount?>(Login);

        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string hash, CancellationToken token)
        {
            Login = Login with { PasswordHash = hash, MustChangePassword = false, SessionVersion = Login.SessionVersion + 1 };
            return Task.FromResult(true);
        }

        public Task RevokeSessionsAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
    }

    public static async Task DemoPasswordAsync()
    {
        var store = new DemoAccountStore();
        const string initial = "123456";
        Require(store.Login.PasswordHash != AuthDatabaseDeployment.HashSeed("Graduation_Demo", "S02", initial)
            && !AccountPasswords.Verify(store.Login with { MustChangePassword = false }, initial)
            && !AccountPasswords.HasValidLength(initial), "演示初始密码须独立加盐，不能用作正式密码。");
        var rejected = false;
        try { AuthDatabaseDeployment.HashSeed("Graduation_Test", "S01", initial); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected, "测试库不得接受六位演示初始密码。");

        await using var app = await StartAsync(store);
        using var client = Create(new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri);
        const string change = "/account/password";
        using var login = await SignInAsync(client, "S01", initial);
        AssertRedirect(login, change);
        using var blocked = await client.GetAsync("/workspace");
        Require(blocked.StatusCode == HttpStatusCode.Redirect && blocked.Headers.Location?.OriginalString == change,
            "首次登录必须改密。");
        using var form = await client.GetAsync(change);
        var markup = await HtmlAsync(form);
        Require(markup.Contains("data-val-minlength-min=\"8\"") && markup.Contains("data-val-maxlength-max=\"128\"")
            && markup.Contains("至少需要 8 个字符"), "改密表单应下发 8 位下限及 128 位上限。");
        var token = await TokenAsync(form);
        Task<HttpResponseMessage> Change(string password) => PostFormAsync(client, change, token, new()
        {
            ["CurrentPassword"] = initial, ["NewPassword"] = password, ["ConfirmPassword"] = password
        });
        foreach (var invalid in new[] { new string('x', 7), new string('x', 129) })
        {
            using var result = await Change(invalid);
            Require(result.StatusCode == HttpStatusCode.BadRequest && store.Login.MustChangePassword,
                "过短或过长的新密码应被拒绝。");
        }
        var next = Guid.NewGuid().ToString("N")[..8];
        using var changed = await Change(next);
        AssertRedirect(changed, "/login");
        using var old = await SignInAsync(client, "S01", initial);
        Require(old.StatusCode == HttpStatusCode.Unauthorized, "改密后初始密码应失效。");
        using var updated = await SignInAsync(client, "S01", next);
        AssertRedirect(updated, "/workspace");
        Console.WriteLine("PASS Demo 独立加盐、首登强制改密、7/129 位拒绝、8 位重登及旧密码失效");
    }

    public static async Task AuthenticationAsync()
    {
        var accounts = new MenuHttpTests.MenuAccounts();
        await using var app = await StartAsync(accounts);
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using (var anonymous = Create(address))
        {
            using var loginPage = await anonymous.GetAsync("/login");
            RequireNoStore(loginPage, "GET /login 200");
            using var unhandled = await anonymous.GetAsync("/__contract-exception");
            Require(unhandled.StatusCode == HttpStatusCode.InternalServerError && NoStore(unhandled),
                "未处理异常 500 须由统一错误处理返回并设置 no-store。");
            using var workspace = await anonymous.GetAsync("/workspace");
            Require(workspace.StatusCode == HttpStatusCode.Redirect && NoStore(workspace), "匿名工作区跳转须 no-store。");
            using var missing = await anonymous.GetAsync("/no-such-page");
            Require(missing.StatusCode == HttpStatusCode.NotFound && NoStore(missing), "404 须 no-store。");
            using var logout = await anonymous.PostAsync("/logout", null);
            Require(logout.StatusCode == HttpStatusCode.Unauthorized && NoStore(logout), "匿名 401 须 no-store。");
            using var wrong = await SignInAsync(anonymous, "student", "wrong-password");
            Require(wrong.StatusCode == HttpStatusCode.Unauthorized && NoStore(wrong), "登录失败 401 须 no-store。");
            using var badForm = await SignInAsync(anonymous, "student", "");
            Require(badForm.StatusCode == HttpStatusCode.BadRequest && NoStore(badForm), "登录字段错误 400 须 no-store。");
        }
        using (var student = Create(address))
        {
            using var signedIn = await SignInAsync(student, "student", accounts.Password);
            Require(signedIn.StatusCode == HttpStatusCode.SeeOther && NoStore(signedIn), "登录成功 303 须 no-store。");
            using var workspace = await student.GetAsync("/workspace");
            Require(workspace.StatusCode == HttpStatusCode.OK && NoStore(workspace), "正常页面 200 须 no-store。");
            using var denied = await student.GetAsync("/users");
            Require(denied.StatusCode == HttpStatusCode.Forbidden && NoStore(denied), "越权 403 须 no-store。");
            using var badRequest = await student.PostAsync("/topics/1/favorite", null);
            Require(badRequest.StatusCode == HttpStatusCode.BadRequest && NoStore(badRequest), "防伪 400 须 no-store。");
        }
        Console.WriteLine("PASS 全局 no-store 覆盖 200/303/302/400/401/403/404/500");

        var attempts = new MenuHttpTests.MenuAccounts();
        await using (var limited = await StartAsync(attempts))
        {
            var limitedAddress = new UriBuilder(limited.Urls.Single()) { Host = "localhost" }.Uri;
            async Task<HttpResponseMessage> Attempt(string login, string password)
            {
                var client = Create(limitedAddress);
                var response = await SignInAsync(client, login, password);
                client.Dispose();
                return response;
            }
            for (var i = 0; i < 4; i++)
                using (var failed = await Attempt("student", "wrong"))
                    Require(failed.StatusCode == HttpStatusCode.Unauthorized, "前四次失败应为 401。");
            using (var success = await Attempt("student", attempts.Password))
                Require(success.StatusCode == HttpStatusCode.SeeOther, "成功登录不得消耗账号失败额度。");
            for (var i = 0; i < 4; i++)
                using (var failed = await Attempt("student", "wrong"))
                    Require(failed.StatusCode == HttpStatusCode.Unauthorized, "成功后账号连续失败应清零。");
            using (var success = await Attempt("student", attempts.Password))
                Require(success.StatusCode == HttpStatusCode.SeeOther, "清零后可重新累计四次失败再成功。");
            for (var i = 0; i < 5; i++)
                using (var failed = await Attempt("student", "wrong"))
                    Require(failed.StatusCode == HttpStatusCode.Unauthorized, $"第 {i + 1} 次连续失败应记录为 401。");
            using (var blocked = await Attempt("student", attempts.Password))
                Require(blocked.StatusCode == HttpStatusCode.TooManyRequests && NoStore(blocked),
                    "达到五次连续失败后，即使密码正确也必须返回 429。");
        }
        var limiter = new LoginRateLimit();
        for (var i = 0; i < 10; i++) limiter.RecordSuccess(" Student ");
        for (var i = 0; i < 4; i++) limiter.RecordFailure(i % 2 == 0 ? "student" : " Student ", "203.0.113.1");
        Require(!limiter.IsBlocked("STUDENT", "203.0.113.2"), "成功记录不得占用失败额度。");
        limiter.RecordFailure("student", "203.0.113.1");
        Require(limiter.IsBlocked(" student ", "203.0.113.3"), "账号键应忽略大小写与首尾空白。");
        limiter = new LoginRateLimit();
        for (var i = 0; i < 4; i++) limiter.RecordFailure("teacher", $"source-{i}");
        limiter.RecordSuccess(" TEACHER ");
        for (var i = 0; i < 4; i++) limiter.RecordFailure("teacher", "source-reset");
        Require(!limiter.IsBlocked("teacher", "source-final"), "成功应清除该账号的连续失败。");
        limiter.RecordFailure("teacher", "source-final");
        Require(limiter.IsBlocked("teacher", "source-other"), "清零后新的第五次连续失败仍须阻断。");
        limiter = new LoginRateLimit();
        for (var i = 0; i < 29; i++) limiter.RecordFailure($"account-{i}", "203.0.113.9");
        Require(!limiter.IsBlocked("fresh-account", "203.0.113.9"), "来源失败未到 30 次不应阻断。");
        limiter.RecordFailure("account-29", "203.0.113.9");
        Require(limiter.IsBlocked("fresh-account", "203.0.113.9")
            && !limiter.IsBlocked("fresh-account", "203.0.113.10"),
            "同一来源 30 次失败应阻断该来源，其他来源不受影响。");
        Console.WriteLine("PASS 登录仅失败计数、成功清零、五/三十阈值阻断及账号来源隔离");
    }

    public static async Task FilteredRedirectsAsync()
    {
        var accounts = new MenuHttpTests.MenuAccounts
        {
            ExtraPermissions = ["user.disable", "user.enable", "invite.send"]
        };
        var users = new RedirectUserStore();
        var topics = new FavoritesHttpTests.FakeTopicStore();
        await using var app = await StartAsync(accounts, services =>
        {
            services.AddSingleton<IUserStore>(users);
            services.AddSingleton<ITopicStore>(topics);
        });
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var admin = Create(address);
        using var adminLogin = await SignInAsync(admin, "admin", accounts.Password);
        Require(adminLogin.StatusCode == HttpStatusCode.SeeOther, "管理员登录失败。");
        var adminToken = await TokenAsync(await admin.GetAsync("/workspace"));
        using (var list = await admin.GetAsync("/users?q=alice&enabled=true&page=2&pageSize=10"))
        {
            Require(list.StatusCode == HttpStatusCode.OK, $"用户列表包含可操作行时应正常渲染，实际 {(int)list.StatusCode}。");
            var html = await HtmlAsync(list);
            var disableAction = WebUtility.HtmlDecode(Regex.Match(html,
                "<form[^>]+action=\"([^\"]*/users/2/disable[^\"]*)\"").Groups[1].Value);
            var enableAction = WebUtility.HtmlDecode(Regex.Match(html,
                "<form[^>]+action=\"([^\"]*/users/3/enable[^\"]*)\"").Groups[1].Value);
            Require(disableAction.Contains("q=alice") && disableAction.Contains("page=2") && disableAction.Contains("pageSize=10")
                && enableAction.Contains("q=alice") && enableAction.Contains("page=2") && enableAction.Contains("pageSize=10"),
                "用户列表操作表单应保留筛选、状态和分页条件。");
        }
        foreach (var action in new[] { "disable", "enable" })
        {
            using var response = await PostFormAsync(admin,
                $"/users/2/{action}?q=alice&enabled=true&page=2&pageSize=10", adminToken,
                new Dictionary<string, string>
                {
                    ["version"] = "0000000000000001", ["confirmed"] = "true"
                });
            AssertRedirect(response, "/users", ("q", "alice"), ("enabled", "true"),
                ("page", "2"), ("pageSize", "10"));
            Require(users.LastAction == action, $"用户 {action} 未调用存储。");
        }
        Console.WriteLine("PASS 用户停用/启用 303 保留搜索、状态与分页");

        using var teacher = Create(address);
        using var teacherLogin = await SignInAsync(teacher, "teacher", accounts.Password);
        Require(teacherLogin.StatusCode == HttpStatusCode.SeeOther, "教师登录失败。");
        var teacherToken = await TokenAsync(await teacher.GetAsync("/workspace"));
        using (var sent = await PostFormAsync(teacher,
                   "/topics/5/invitations?candidates=true&q=alice&page=2&pageSize=10", teacherToken,
                   new Dictionary<string, string> { ["InviteeId"] = "7" }))
        {
            AssertRedirect(sent, "/topics/5/candidates", ("q", "alice"), ("page", "2"), ("pageSize", "10"));
            Require(topics.LastSentInvitee == 7, "发送邀请未调用存储。");
        }
        using (var removed = await PostFormAsync(teacher,
                   "/topics/5/invitations/9/remove?q=alice&page=2&pageSize=10", teacherToken,
                   new Dictionary<string, string>
                   {
                       ["Version"] = "0000000000000001", ["Confirmed"] = "true"
                   }))
        {
            AssertRedirect(removed, "/topics/5/invitations", ("q", "alice"),
                ("page", "2"), ("pageSize", "10"));
            Require(topics.LastRemovedInvitation == 9
                && topics.LastRemovedVersion?.SequenceEqual(Convert.FromHexString("0000000000000001")) == true,
                "移除联指未传递 8 字节版本。");
        }
        Console.WriteLine("PASS 邀请发送/移除 303 保留候选页、搜索与分页");
    }

    private static async Task<WebApplication> StartAsync(IAccountAuthStore accounts,
        Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(WebProgram).Assembly.GetName().Name,
            EnvironmentName = "Production"
        });
        builder.Logging.ClearProviders();
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) =>
        {
            services.AddSingleton(accounts);
            configure?.Invoke(services);
        });
        var app = WebProgram.Build(builder);
        app.MapGet("/__contract-exception", () => { throw new InvalidOperationException("contract probe"); });
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        return app;
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, string token,
        Dictionary<string, string> fields)
    {
        var values = new Dictionary<string, string>(fields)
        {
            ["__RequestVerificationToken"] = token
        };
        using var content = new FormUrlEncodedContent(values);
        return await client.PostAsync(path, content);
    }

    private static void AssertRedirect(HttpResponseMessage response, string path, params (string Key, string Value)[] query)
    {
        var location = response.Headers.Location;
        var target = location is null ? null
            : location.IsAbsoluteUri ? location : new Uri(new Uri("https://localhost"), location);
        Require(response.StatusCode == HttpStatusCode.SeeOther && target?.AbsolutePath == path,
            $"重定向应为 303 {path}，实际 {(int)response.StatusCode} {location}。");
        var actual = QueryHelpers.ParseQuery(target!.Query);
        foreach (var (key, value) in query)
            Require(actual.TryGetValue(key, out var found)
                && string.Equals(found.ToString(), value, StringComparison.OrdinalIgnoreCase),
                $"重定向 {location} 未保留 {key}={value}。");
    }

    private static void RequireNoStore(HttpResponseMessage response, string label) =>
        Require(NoStore(response), $"{label} 缺少 Cache-Control: no-store。");

    private static bool NoStore(HttpResponseMessage response) => response.Headers.CacheControl?.NoStore == true;

    private static string Root()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "database", "106-global-statistics.sql")))
            current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("找不到仓库根目录。");
    }

    private static string Block(string sql, string start) =>
        Regex.Match(sql, start + @"[\s\S]*?\r?\nGO\b", RegexOptions.IgnoreCase).Value;

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private sealed class RedirectUserStore : IUserStore
    {
        public string? LastAction { get; private set; }
        public Task ChangeAsync(SessionKey actor, long id, byte[] version, string action, string? hash,
            CancellationToken ct)
        {
            LastAction = action;
            return Task.CompletedTask;
        }
        public Task<UserRoles> RolesAsync(SessionKey actor, long id, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveRolesAsync(SessionKey actor, long id, byte[] version, long[] roleIds, CancellationToken ct) => throw new NotSupportedException();
        public UserOptions Options { get; } = new([new(5, "软件工程")], [new(2, "教师"), new(3, "学生")]);
        public List<ImportAccount> Imported { get; } = [];
        public Task<UserOptions> OptionsAsync(SessionKey actor, CancellationToken ct) => Task.FromResult(Options);
        public Task CreateAsync(SessionKey actor, NewUser user, string hash, CancellationToken ct) => throw new NotSupportedException();
        public Task ImportAsync(SessionKey actor, IReadOnlyList<ImportAccount> accounts, CancellationToken ct)
        {
            if (Imported.Count != 0) throw new UserOperationException(UserFailure.Login, accounts[0].Row);
            Imported.AddRange(accounts);
            return Task.CompletedTask;
        }
        public Task<UserPage> ListAsync(SessionKey actor, string search, bool? enabled, int page, int pageSize,
            CancellationToken ct) => Task.FromResult(new UserPage(2, page, pageSize, search, enabled,
                [
                    new UserRow(2, "alice", "Alice", true, "0000000000000001", null, null, null, null),
                    new UserRow(3, "bob", "Bob", false, "0000000000000002", null, null, null, null)
                ]));
    }
}
