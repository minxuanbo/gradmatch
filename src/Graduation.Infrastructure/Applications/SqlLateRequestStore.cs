using System.Data;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;

namespace Graduation.Infrastructure.Applications;

public sealed class SqlLateRequestStore(string? configuration) : ILateRequestStore
{
    public Task<LatePage> ReadAsync(SessionKey actor, bool manage, long? topicId, int page, CancellationToken token) =>
        ExecuteAsync<LatePage>("dbo.LateRead", actor, async cmd =>
        {
            cmd.Parameters.Add("@Manage", SqlDbType.Bit).Value = manage;
            cmd.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = (object?)topicId ?? DBNull.Value;
            cmd.Parameters.Add("@Offset", SqlDbType.BigInt).Value = (page - 1L) * 10;
            using var r = await cmd.ExecuteReaderAsync(token);
            LateTarget? target = null;
            if (await r.ReadAsync(token))
                target = new(r.GetInt64(0), r.GetString(1), r.GetInt16(2), r.GetString(3), r.GetDateTime(4), Map(r.GetInt32(5)));
            await r.NextResultAsync(token);
            await r.ReadAsync(token);
            var total = r.GetInt32(0);
            await r.NextResultAsync(token);
            var rows = new List<LateRequest>();
            while (await r.ReadAsync(token))
                rows.Add(new(r.GetInt64(0), r.GetInt16(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetDateTime(5), r.GetDateTime(6), r.GetString(7), r.GetString(8), r.GetString(9),
                    r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? null : r.GetDateTime(11),
                    (byte[])r[12], Map(r.GetInt32(13))));
            var suggestions = new List<LateTarget>();
            if (await r.NextResultAsync(token))
                while (await r.ReadAsync(token))
                    suggestions.Add(new(r.GetInt64(0), r.GetString(1), r.GetInt16(2), r.GetString(3),
                        r.GetDateTime(4), LateIssue.None));
            return new(manage, target, suggestions, rows, total, page);
        }, token);

    public Task SubmitAsync(SessionKey actor, long topicId, string reason, string statement, CancellationToken token) =>
        ExecuteAsync("dbo.LateSubmit", actor, cmd =>
        {
            cmd.Parameters.Add("@TopicId", SqlDbType.BigInt).Value = topicId;
            cmd.Parameters.Add("@Reason", SqlDbType.NVarChar, -1).Value = reason;
            cmd.Parameters.Add("@Statement", SqlDbType.NVarChar, -1).Value = statement;
            return cmd.ExecuteNonQueryAsync(token);
        }, token);

    public Task DecideAsync(SessionKey actor, long id, byte[] version, bool accept, string? feedback, CancellationToken token) =>
        ExecuteAsync("dbo.LateDecide", actor, cmd =>
        {
            cmd.Parameters.Add("@Id", SqlDbType.BigInt).Value = id;
            cmd.Parameters.Add("@Version", SqlDbType.VarBinary, -1).Value = version;
            cmd.Parameters.Add("@Accept", SqlDbType.Bit).Value = accept;
            cmd.Parameters.Add("@Feedback", SqlDbType.NVarChar, -1).Value = (object?)feedback ?? DBNull.Value;
            return cmd.ExecuteNonQueryAsync(token);
        }, token);

    private static LateIssue Map(int number) => number switch
    {
        0 => LateIssue.None,
        52501 => LateIssue.Forbidden,
        52502 => LateIssue.Window,
        52503 => LateIssue.Topic,
        52504 => LateIssue.AlreadyApplied,
        52505 => LateIssue.Ineligible,
        52506 => LateIssue.Full,
        52507 or 2601 or 2627 => LateIssue.Duplicate,
        52508 => LateIssue.Invalid,
        52509 => LateIssue.Self,
        52510 => LateIssue.Changed,
        _ => LateIssue.Unavailable
    };

    private async Task<T> ExecuteAsync<T>(string procedure, SessionKey actor, Func<SqlCommand, Task<T>> run,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(configuration)) throw new LateRequestException(LateIssue.Unavailable);
        try
        {
            using var connection = new SqlConnection(GraduationSqlConnection.ForCourseDatabase(configuration).ConnectionString);
            await connection.OpenAsync(token);
            using var cmd = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
            cmd.Parameters.Add("@UserId", SqlDbType.BigInt).Value = actor.UserId;
            cmd.Parameters.Add("@SessionVersion", SqlDbType.Int).Value = actor.Version;
            return await run(cmd);
        }
        catch (SqlException e) { throw new LateRequestException(Map(e.Number)); }
    }
}
