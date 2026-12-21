using System.Net;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using static AuthHttpClient;
using static RoleHttpTests;
using WebProgram = Graduation.Web.Program;

internal static class MenuHttpTests
{
    public static async Task RunAsync(WebApplicationBuilder builder)
    {
        builder.Configuration["ConnectionStrings:Graduation"] = null;
        var accounts = new MenuAccounts();
        builder.Host.ConfigureContainer<IServiceCollection>((_, services) => services.AddSingleton<IAccountAuthStore>(accounts));
        await using var app = WebProgram.Build(builder);
        app.Urls.Add("https://127.0.0.1:0");
        await app.StartAsync();
        var address = new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri;

        using var student = await SignInAsync(address, "student", accounts.Password);
        await MenuAsync(student, "/workspace", "/topics", "/me/applications", "/me/late-applications", "/me/favorites", "/me/result");
        await ExpectGetAsync(student, "/late-applications", HttpStatusCode.Forbidden);
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/roles"))
        {
            request.Headers.Accept.ParseAdd("text/html");
            using var response = await student.SendAsync(request);
            var html = await HtmlAsync(response);
            Require(response.StatusCode == HttpStatusCode.Forbidden && html.Contains("当前账号无权访问该资源。")
                && html.Contains("返回工作区") && !html.Contains("href=\"/roles\""), "越权页应保留 403、返回入口并隐藏受限菜单。");
        }
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/topics?page=0"))
        {
            request.Headers.Accept.ParseAdd("text/html");
            using var response = await student.SendAsync(request);
            var html = await HtmlAsync(response);
            Require(response.StatusCode == HttpStatusCode.BadRequest && html.Contains("请检查课题筛选条件和分页。")
                && html.Contains("清空筛选"), "筛选错误应保留 400、原因与恢复入口。");
        }
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/missing-page"))
        {
            request.Headers.Accept.ParseAdd("text/html");
            using var response = await student.SendAsync(request);
            Require(response.StatusCode == HttpStatusCode.NotFound && (await HtmlAsync(response)).Contains("找不到页面"),
                "已登录用户访问不存在的地址应显示 404。");
        }
        Console.WriteLine("PASS 浏览器 403、400、404 错误提示及恢复入口");
        using var admin = await SignInAsync(address, "admin", accounts.Password);
        await MenuAsync(admin, "/workspace", "/users", "/roles", "/batches", "/topics", "/exit-history", "/late-applications");
        await ExpectGetAsync(admin, "/me/late-applications", HttpStatusCode.Forbidden);
        using var teacher = await SignInAsync(address, "teacher", accounts.Password);
        await ExpectGetAsync(teacher, "/late-applications", HttpStatusCode.Forbidden);
        await ExpectGetAsync(teacher, "/me/late-applications", HttpStatusCode.Forbidden);
        Console.WriteLine("PASS 个人补报与教务审批的权限隔离");
        string[] teaching = ["/workspace", "/topics", "/topics/new", "/me/invitations", "/me/advisees"];
        await MenuAsync(teacher, teaching);
        Console.WriteLine("PASS #33 三类账号经 /login 进入 /workspace，主导航分别匹配当前权限");

        accounts.ExtraPermissions = ["topic.catalog", "role.grant"];
        await MenuAsync(teacher, [.. teaching, "/roles"]);
        await ExpectGetAsync(teacher, "/roles/new", HttpStatusCode.Forbidden);
        accounts.ExtraPermissions = ["topic.catalog", "role.grant", "role.manage"];
        await MenuAsync(teacher, [.. teaching, "/roles"]);
        await ExpectGetAsync(teacher, "/roles/new", HttpStatusCode.OK);
        accounts.ExtraPermissions = [];
        await ExpectGetAsync(teacher, "/roles/new", HttpStatusCode.Forbidden);
        await ExpectGetAsync(teacher, "/roles", HttpStatusCode.Forbidden);
        await MenuAsync(teacher, teaching);
        Console.WriteLine("PASS #33 同一教师会话兼任第二角色和撤权后刷新，课题目录仅一项，角色管理随授权增减");
        Console.WriteLine("PASS #33 角色菜单可见时新建页仍须独立授权，/roles/new 403→200→403，撤权后 /roles 403");
    }

    internal sealed class MenuAccounts : IAccountAuthStore
    {
        private readonly Account[] accounts = [new(1, "student"), new(2, "admin"), new(3, "teacher")];
        public string Password { get; } = Guid.NewGuid().ToString("N");
        public string[] ExtraPermissions { get; set; } = [];

        public Task<LoginAccount?> FindLoginAsync(string login, CancellationToken token)
        {
            var account = accounts.SingleOrDefault(a => a.Login == login);
            return Task.FromResult(account is null ? null :
                new LoginAccount(account, AccountPasswords.Hash(account, Password), true, false, 1));
        }

        public Task<AccountSession?> ReadSessionAsync(SessionKey key, CancellationToken token)
        {
            HashSet<string>? permissions = key switch
            {
                (1, 1) => ["account.self", "topic.catalog", "application.mine", "application.submit", "favorite.manage", "result.mine"],
                (2, 1) => ["account.self", "user.read", "user.create", "role.manage", "role.grant", "batch.manage", "topic.catalog", "exit.read", "late.review", .. ExtraPermissions],

                (3, 1) => ["account.self", "topic.participating", "topic.publish", "invite.respond", "result.advisees", .. ExtraPermissions],
                _ => null
            };
            return Task.FromResult(permissions is null ? null : new AccountSession(accounts[key.UserId - 1].Login, false, permissions));
        }

        public Task RevokeSessionsAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<LoginAccount?> GetOwnPasswordAsync(SessionKey key, CancellationToken token) => throw new NotSupportedException();
        public Task<bool> ChangeOwnPasswordAsync(SessionKey key, string hash, CancellationToken token) => throw new NotSupportedException();
    }

    private static async Task MenuAsync(HttpClient client, params string[] expected)
    {
        var html = await DiscoveryHttpTests.ReadAsync(client, "/workspace");
        Require(html.Contains("部分数据暂时无法加载") && html.Contains("重新加载"), "无数据库时应保留工作区和重试入口。");
        var nav = Regex.Match(html, @"<nav\b[^>]*>(.*?)</nav>", RegexOptions.Singleline).Groups[1].Value;
        var links = Regex.Matches(nav, "<a\\b[^>]*href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToArray();
        Require(links.Order().SequenceEqual(expected.Order()),
            $"主导航预期 {string.Join(", ", expected)}，实际 {string.Join(", ", links)}。");
    }
}
