using Graduation.Application.Authentication;

namespace Graduation.Application.Users;

public sealed record UserRow(long Id, string Login, string DisplayName, bool Enabled, string Version,
    string? StudentNo, string? Major, string? EmployeeNo, string? LeadTopics);

public sealed record UserPage(int Total, int Page, int PageSize, string Search, bool? Enabled, List<UserRow> Users);

public sealed record UserOption(long Id, string Name);
public sealed record UserOptions(List<UserOption> Majors, List<UserOption> Roles);
public sealed record NewUser(string Login, string DisplayName, string? StudentNo, long? MajorId, string? EmployeeNo, long? RoleId);
public sealed record ImportAccount(int Row, NewUser User, string Hash);

public sealed record RoleChoice(long Id, string Name, bool Enabled, bool Selected);
public sealed record UserRoles(string Login, string DisplayName, bool Enabled, string Version, List<RoleChoice> Roles);

public interface IUserStore
{
    Task<UserRoles> RolesAsync(SessionKey actor, long id, CancellationToken ct);
    Task SaveRolesAsync(SessionKey actor, long id, byte[] version, long[] roleIds, CancellationToken ct);
    Task ChangeAsync(SessionKey actor, long id, byte[] version, string action, string? hash, CancellationToken ct);
    Task<UserOptions> OptionsAsync(SessionKey actor, CancellationToken ct);
    Task CreateAsync(SessionKey actor, NewUser user, string hash, CancellationToken ct);
    Task ImportAsync(SessionKey actor, IReadOnlyList<ImportAccount> accounts, CancellationToken ct);
    Task<UserPage> ListAsync(SessionKey actor, string search, bool? enabled, int page, int pageSize, CancellationToken ct);
}

public enum UserFailure { Forbidden, Invalid, Login, Student, Employee, Role, Stale, LastGrant, Unavailable }

public sealed class UserOperationException(UserFailure failure, int? row = null) : Exception
{
    public UserFailure Failure { get; } = failure;
    public int? Row { get; } = row;
}
