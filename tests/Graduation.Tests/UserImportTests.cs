using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Graduation.Application.Users;
using Graduation.Web.Models;
using Microsoft.Extensions.DependencyInjection;
using static AuthHttpClient;

internal static partial class ReviewContractTests
{
    public static async Task UserImportAsync()
    {
        var users = new RedirectUserStore();
        var accounts = new MenuHttpTests.MenuAccounts();
        await using var app = await StartAsync(accounts, services => services.AddSingleton<IUserStore>(users));
        using var admin = Create(new UriBuilder(app.Urls.Single()) { Host = "localhost" }.Uri);
        const string route = "/users/import";
        using var login = await SignInAsync(admin, "admin", accounts.Password);
        Require((await admin.GetAsync(route)).StatusCode == HttpStatusCode.Forbidden &&
            (await admin.GetAsync(route + "/template")).StatusCode == HttpStatusCode.Forbidden,
            "只有新建用户权限不能批量授权。");
        accounts.ExtraPermissions = ["user.grant"];
        var token = await TokenAsync(await admin.GetAsync(route));
        var template = await admin.GetByteArrayAsync(route + "/template");
        Require(UserWorkbook.Read(new MemoryStream(template)).Count == 0, "空模板不应含示例用户。");
        Task<HttpResponseMessage> Upload(byte[] bytes) => admin.PostAsync(route + "/preview",
            new MultipartFormDataContent
            {
                { new StringContent(token), "__RequestVerificationToken" },
                { new ByteArrayContent(bytes), "file", "users.xlsx" }
            });
        Require((await Upload(template)).StatusCode == HttpStatusCode.BadRequest &&
            (await Upload([0, 1, 2])).StatusCode == HttpStatusCode.BadRequest,
            "空表和损坏的文件不应进入预览。");

        var student = new ImportLine(2, "学生", "s1", "甲", "0001", "软件工程", "");
        var teacher = new ImportLine(3, "教师", "t1", "乙", "", "", "0002");
        foreach (var invalid in new[]
        {
            teacher with { Identity = "管理员" }, teacher with { StudentNo = "333" },
            teacher with { EmployeeNo = "" }, teacher with { Login = "S1" },
            student with { Major = "不存在" }, student with { EmployeeNo = "1" },
            student with { StudentNo = "" }, student with { Name = new string('a', 81) }
        })
        {
            var lines = invalid.Identity == "学生" ? new[] { teacher, invalid } : [student, invalid];
            var check = UserImport.Validate(lines, users.Options);
            Require(check.Errors.Count > 0 && check.Users.Count == 0, "非法资料不能部分导入。");
        }
        Require(UserImport.Validate([student, student with { Row = 4, Login = "s4" }], users.Options)
            .Errors.Any(e => e.Contains("学号")), "重复学号未拒绝。");
        Require(UserImport.Validate([teacher, teacher with { Row = 4, Login = "t4" }], users.Options)
            .Errors.Any(e => e.Contains("工号")), "重复工号未拒绝。");
        Require(UserImport.Validate(Enumerable.Repeat(student, UserImport.MaxRows + 1).ToList(), users.Options)
            .Users.Count == 0, "拒绝超出批量上限的文件。");

        using var sheet = new MemoryStream();
        sheet.Write(template);
        using (var zip = new ZipArchive(sheet, ZipArchiveMode.Update, true))
        {
            var part = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            using var stream = part.Open();
            var xml = XElement.Load(stream);
            var s = xml.Name.Namespace;
            void Fill(string address, string value)
            {
                var cell = xml.Descendants(s + "c").Single(c => (string?)c.Attribute("r") == address);
                cell.SetAttributeValue("t", "inlineStr");
                cell.Add(new XElement(s + "is", new XElement(s + "t", value)));
            }
            Fill("A2", "学生"); Fill("B2", "s1"); Fill("C2", "甲"); Fill("D2", "0001"); Fill("E2", "软件工程");
            Fill("A3", "教师"); Fill("B3", "t1"); Fill("C3", "乙"); Fill("F3", "0002");
            stream.SetLength(0);
            xml.Save(stream);
        }
        using var preview = await Upload(sheet.ToArray());
        var html = await HtmlAsync(preview);
        var ticket = Regex.Match(html, "name=\"ticket\" value=\"([^\"]+)\"").Groups[1].Value;
        Require(preview.IsSuccessStatusCode && ticket.Length > 0 && users.Imported.Count == 0 &&
            html.Contains("0001") && html.Contains("0002"), "预览应保留前导零，且无写入。");
        Task<HttpResponseMessage> Confirm(string data) => PostFormAsync(admin, route + "/confirm", token, new() { ["ticket"] = data });
        Require((await Confirm(ticket + "abc")).StatusCode == HttpStatusCode.BadRequest, "拒绝篡改的预览。");
        accounts.ExtraPermissions = [];
        Require((await Confirm(ticket)).StatusCode == HttpStatusCode.Forbidden && users.Imported.Count == 0, "确认时须重新授权。");
        accounts.ExtraPermissions = ["user.grant"];
        using var success = await Confirm(ticket);
        Require(success.IsSuccessStatusCode && (await HtmlAsync(success)).Contains("下载临时密码表") &&
            success.Headers.CacheControl?.NoStore == true &&
            users.Imported is [{ User: { StudentNo: "0001", MajorId: 5, RoleId: 3, EmployeeNo: null } },
                { User: { EmployeeNo: "0002", RoleId: 2, StudentNo: null, MajorId: null } }] &&
            users.Imported[0].Hash != users.Imported[1].Hash, "混合导入的数据、角色或密码交付不正确。");
        using var duplicate = await Confirm(ticket);
        Require(duplicate.StatusCode == HttpStatusCode.Conflict && (await HtmlAsync(duplicate)).Contains("第 2 行"),
            "已有账号冲突应返回出错行。");
        Console.WriteLine("PASS 批量导入双权限、模板、空表与损坏文件、师生资料、预览防篡改、确认和重复报错");
    }
}
