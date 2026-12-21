using System.Data;
using System.Text.RegularExpressions;
using Graduation.Application.Authentication;
using Graduation.Domain;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

internal static class AuthDatabaseDeployment
{
    private static readonly string[] Accounts = ["admin", "T01", "T02", "T03", "S01", "S02", "S03", "S04", "S05"];

    private static readonly string[] Baseline =
    [
        "001-auth-schema.sql", "002-auth-procedures.sql", "003-auth-seed.sql", "Grant-AppPermissions.sql",
        "010-role-permissions.sql", "Grant-RolePermissions.sql", "015-user-management.sql", "020-batch-windows.sql",
        "025-user-roles.sql", "030-topics.sql", "035-invitations.sql", "040-topic-discovery.sql",
        "045-reply-invite.sql", "050-applications.sql", "055-withdraw-application.sql", "060-roster-reject.sql",
        "065-review-approve.sql", "070-record-exit.sql", "075-topic-change.sql", "080-my-result.sql", "085-advisees.sql"
    ];

    internal static string HashSeed(string database, string login, string password)
    {
        var account = new Account(0, login);
        // The public classroom password is never accepted by the normal password setter.
        if (database == "Graduation_Demo" && password == "123456")
            return new Microsoft.AspNetCore.Identity.PasswordHasher<Account>().HashPassword(account, password);
        if (!AccountPasswords.HasValidLength(password))
            throw new InvalidOperationException("种子密码长度无效。");
        return AccountPasswords.Hash(account, password);
    }

    public record Batch(string Sql, bool BindLogin);

    public static IEnumerable<(string Name, Batch[] Batches)> Plan(string directory, string database)
    {
        if (database is not ("Graduation_Demo" or "Graduation_Test"))
            throw new InvalidOperationException("部署目标仅限 Graduation_Demo 或 Graduation_Test。");

        const string demoSeed = "900-demo-seed.sql";
        var extensions = new DirectoryInfo(directory).GetFiles("*.sql").Select(file => file.Name)
            .Where(name => name != demoSeed && Regex.IsMatch(name, @"^(09[0-9]|[1-9][0-9]{2,})-"))
            .Order(StringComparer.Ordinal);
        var names = Baseline.Concat(extensions);
        if (database == "Graduation_Demo") names = names.Append(demoSeed);
        foreach (var name in names)
        {
            var text = File.ReadAllText(Path.Combine(directory, name));
            var batches = Regex.Split(text, @"^[\t ]*GO[\t ]*\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                .Where(sql => !string.IsNullOrWhiteSpace(sql))
                .Select(sql => new Batch(sql, Regex.IsMatch(Regex.Replace(sql, @"--[^\r\n]*", ""), @"@AppLogin\b", RegexOptions.IgnoreCase)))
                .ToArray();
            yield return (name, batches);
        }
    }

    public static async Task RunAsync(string directory, string deploymentSecretPath, string appSecretPath, bool readyTestAccounts, bool upgradeRules)
    {
        var deployment = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(deploymentSecretPath, allowStandardInput: true).ConnectionString);
        var appSecrets = AuthSecrets.Read(appSecretPath);
        var app = GraduationSqlConnection.ForCourseDatabase(appSecrets.ConnectionString);

        if (app.InitialCatalog != deployment.InitialCatalog
            || !string.Equals(app.DataSource, deployment.DataSource, StringComparison.OrdinalIgnoreCase)
            || app.IntegratedSecurity || string.IsNullOrWhiteSpace(app.UserID)
            || (readyTestAccounts && app.InitialCatalog != "Graduation_Test"))
            throw new InvalidOperationException("部署和应用必须匹配同一作业库。预完成改密仅允许用于 Graduation_Test。");

        // Upgrade the complete 8eda4ae schema without replaying account, grant or demo seeds.
        string[] rules = ["020", "040", "065", "070", "080", "091", "098", "099", "108"];
        var scripts = Plan(directory, app.InitialCatalog)
            .Where(s => !upgradeRules || rules.Contains(s.Name.Split('-')[0])).ToArray();
        if (upgradeRules && !scripts.Select(s => s.Name.Split('-')[0]).SequenceEqual(rules))
            throw new InvalidOperationException("升级脚本缺失或顺序错误。");
        string stage = "验证输入";
        var hashes = new Dictionary<string, string>();
        foreach (var login in upgradeRules ? Array.Empty<string>() : Accounts)
        {
            if (!appSecrets.Passwords.TryGetValue(login, out var password) || string.IsNullOrEmpty(password))
                throw new InvalidOperationException("种子配置必须为全部九个账号提供有效密码。");
            hashes[login] = HashSeed(app.InitialCatalog, login, password);
        }

        try
        {
            stage = "连接目标库";
            await using var connection = new SqlConnection(deployment.ConnectionString);
            await connection.OpenAsync();
            if (connection.Database != app.InitialCatalog)
                throw new InvalidOperationException("连接实际到达的数据库与目标不一致。");

            stage = "快照隔离和部署锁";
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await using (var gate = new SqlCommand("""
                SET XACT_ABORT ON;
                IF NOT EXISTS (SELECT 1 FROM sys.databases WHERE database_id = DB_ID() AND snapshot_isolation_state = 1)
                    THROW 52904, 'Snapshot isolation must be enabled by the database administrator.', 1;
                DECLARE @Result int;
                EXEC @Result = sys.sp_getapplock
                    @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
                IF @Result < 0 THROW 51001, 'Graduation write lock unavailable.', 1;
                """, connection, transaction))
                await gate.ExecuteNonQueryAsync();

            if (upgradeRules)
            {
                stage = "检查升级前提";
                await using var preflight = new SqlCommand("""
                    IF OBJECT_ID('dbo.LeadTransferHistory', 'U') IS NULL OR COL_LENGTH('dbo.Application','PdfKey') IS NULL
                       OR USER_ID(@Login) IS NULL OR NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @Login AND sid = SUSER_SID(@Login))
                        THROW 52905, 'Expected an existing installation and its application login.', 1;
                    """, connection, transaction);
                preflight.Parameters.Add("@Login", SqlDbType.NVarChar, 128).Value = app.UserID;
                await preflight.ExecuteNonQueryAsync();
            }
            foreach (var (script, batches) in scripts)
            {
                stage = script;
                foreach (var batch in batches)
                {
                    await using var command = new SqlCommand(batch.Sql, connection, transaction);
                    if (script == "003-auth-seed.sql")
                    {
                        foreach (var (login, hash) in hashes)
                            command.Parameters.Add("@" + login, SqlDbType.NVarChar, 512).Value = hash;
                        command.Parameters.Add("@ReadyTestAccounts", SqlDbType.Bit).Value = readyTestAccounts;
                    }
                    if (batch.BindLogin)
                        command.Parameters.Add("@AppLogin", SqlDbType.NVarChar, 128).Value = app.UserID;

                    await command.ExecuteNonQueryAsync();
                }
            }

            stage = "查验种子";
            await using var counts = new SqlCommand("""
                SELECT (SELECT COUNT(*) FROM dbo.Role), (SELECT COUNT(*) FROM dbo.Permission),
                       (SELECT COUNT(*) FROM dbo.Account), (SELECT COUNT(*) FROM dbo.Teacher),
                       (SELECT COUNT(*) FROM dbo.Student), (SELECT COUNT(*) FROM dbo.Major),
                       (SELECT COUNT(DISTINCT PasswordHash COLLATE Latin1_General_100_BIN2) FROM dbo.Account);
                """, connection, transaction);
            await using var reader = await counts.ExecuteReaderAsync();
            await reader.ReadAsync();
            var summary = $"角色={reader.GetInt32(0)} 权限={reader.GetInt32(1)} 账号={reader.GetInt32(2)} "
                + $"教师={reader.GetInt32(3)} 学生={reader.GetInt32(4)} 专业={reader.GetInt32(5)} 不同散列={reader.GetInt32(6)}";
            await reader.CloseAsync();
            await transaction.CommitAsync();
            Console.WriteLine($"{app.InitialCatalog} 部署完成。{summary}");
        }
        catch (SqlException error)
        {
            throw new InvalidOperationException($"部署在 {stage} 失败（SQL 错误 {error.Number}，行 {error.LineNumber}）。");
        }
    }
}
