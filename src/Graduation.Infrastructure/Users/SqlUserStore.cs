using System.Data;
using System.Text.Json;
using Graduation.Application.Authentication;
using Graduation.Application.Users;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Users;

public sealed class SqlUserStore(string? configuration) : IUserStore
{
    private readonly string? connectionString = string.IsNullOrWhiteSpace(configuration)
        ? null : GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString;

    public Task<UserPage> ListAsync(SessionKey actor, string search, bool? enabled, int page, int pageSize, CancellationToken ct) =>
        ExecuteAsync("dbo.UserList", actor, async command =>
        {
            command.Parameters.Add("@Search", SqlDbType.NVarChar, 80).Value = search;
            command.Parameters.Add("@Enabled", SqlDbType.Bit).Value = (object?)enabled ?? DBNull.Value;
            command.Parameters.Add("@Page", SqlDbType.Int).Value = page;
            command.Parameters.Add("@PageSize", SqlDbType.Int).Value = pageSize;
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            var total = reader.GetInt32(0);
            var current = reader.GetInt32(1);
            await reader.NextResultAsync(ct);
            var rows = new List<UserRow>();
            string? Text(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
            while (await reader.ReadAsync(ct))
                rows.Add(new UserRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3),
                    Convert.ToHexString(reader.GetFieldValue<byte[]>(4)), Text(5), Text(6), Text(7), Text(8)));
            return new UserPage(total, current, pageSize, search, enabled, rows);
        }, ct);

    public Task<UserOptions> OptionsAsync(SessionKey actor, CancellationToken ct) =>
        ExecuteAsync("dbo.UserCreateOptions", actor, async command =>
        {
            await using var reader = await command.ExecuteReaderAsync(ct);
            async Task<List<UserOption>> Options()
            {
                var items = new List<UserOption>();
                while (await reader.ReadAsync(ct))
                    items.Add(new UserOption(reader.GetInt64(0), reader.GetString(1)));
                return items;
            }
            var majors = await Options();
            await reader.NextResultAsync(ct);
            return new UserOptions(majors, await Options());
        }, ct);

    public Task CreateAsync(SessionKey actor, NewUser user, string hash, CancellationToken ct) =>
        ExecuteAsync("dbo.UserCreate", actor, command => InsertAsync(command, user, hash, ct), ct);

    public Task ImportAsync(SessionKey actor, IReadOnlyList<ImportAccount> accounts, CancellationToken ct) =>
        ExecuteAsync("dbo.UserCreate", actor, async command =>
        {
            // UserCreate 的内部 COMMIT 只减少嵌套层级。整批成功后才提交外层事务。
            await using var transaction = (SqlTransaction)await command.Connection!.BeginTransactionAsync(ct);
            command.Transaction = transaction;
            var actorParameters = command.Parameters.Cast<SqlParameter>().ToArray();
            foreach (var account in accounts)
            {
                try
                {
                    await InsertAsync(command, account.User, account.Hash, ct);
                }
                catch (SqlException error)
                {
                    throw new UserOperationException(MapFailure(error.Number), account.Row);
                }
                command.Parameters.Clear();
                command.Parameters.AddRange(actorParameters);
            }
            await transaction.CommitAsync(ct);
            return accounts.Count;
        }, ct);

    private static Task<int> InsertAsync(SqlCommand command, NewUser user, string hash, CancellationToken ct)
    {
        command.Parameters.Add("@Login", SqlDbType.NVarChar, -1).Value = user.Login;
        command.Parameters.Add("@DisplayName", SqlDbType.NVarChar, -1).Value = user.DisplayName;
        command.Parameters.Add("@StudentNo", SqlDbType.NVarChar, -1).Value = (object?)user.StudentNo ?? DBNull.Value;
        command.Parameters.Add("@MajorId", SqlDbType.BigInt).Value = (object?)user.MajorId ?? DBNull.Value;
        command.Parameters.Add("@EmployeeNo", SqlDbType.NVarChar, -1).Value = (object?)user.EmployeeNo ?? DBNull.Value;
        command.Parameters.Add("@RoleId", SqlDbType.BigInt).Value = (object?)user.RoleId ?? DBNull.Value;
        command.Parameters.Add("@PasswordHash", SqlDbType.NVarChar, -1).Value = hash;
        return command.ExecuteNonQueryAsync(ct);
    }

    public Task<UserRoles> RolesAsync(SessionKey actor, long id, CancellationToken ct) =>
        ExecuteAsync("dbo.UserRoles", actor, async command =>
        {
            command.Parameters.Add("@TargetId", SqlDbType.BigInt).Value = id;
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            var user = new UserRoles(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2),
                Convert.ToHexString(reader.GetFieldValue<byte[]>(3)), []);
            await reader.NextResultAsync(ct);
            while (await reader.ReadAsync(ct))
                user.Roles.Add(new RoleChoice(reader.GetInt64(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
            return user;
        }, ct);

    public Task SaveRolesAsync(SessionKey actor, long id, byte[] version, long[] roleIds, CancellationToken ct) =>
        ExecuteAsync("dbo.SaveUserRoles", actor, command =>
        {
            command.Parameters.Add("@TargetId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            command.Parameters.Add("@RoleIds", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(roleIds);
            return command.ExecuteNonQueryAsync(ct);
        }, ct);

    public Task ChangeAsync(SessionKey actor, long id, byte[] version, string action, string? hash, CancellationToken ct) =>
        ExecuteAsync("dbo.UserChange", actor, command =>
        {
            command.Parameters.Add("@TargetId", SqlDbType.BigInt).Value = id;
            command.Parameters.Add("@Version", SqlDbType.Binary, 8).Value = version;
            command.Parameters.Add("@Action", SqlDbType.VarChar, 16).Value = action;
            command.Parameters.Add("@PasswordHash", SqlDbType.NVarChar, -1).Value = (object?)hash ?? DBNull.Value;
            return command.ExecuteNonQueryAsync(ct);
        }, ct);

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> execute, CancellationToken ct)
    {
        if (connectionString is null)
            throw new UserOperationException(UserFailure.Unavailable);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(ct);
            await using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            command.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            return await execute(command);
        }
        catch (SqlException error)
        {
            throw new UserOperationException(MapFailure(error.Number));
        }
    }

    private static UserFailure MapFailure(int number) => number switch
    {
        51070 => UserFailure.Forbidden,
        51061 => UserFailure.Login,
        51062 => UserFailure.Student,
        51063 => UserFailure.Employee,
        51064 => UserFailure.Stale,
        51074 => UserFailure.LastGrant,
        51065 => UserFailure.Role,
        51060 => UserFailure.Invalid,
        _ => UserFailure.Unavailable
    };
}
