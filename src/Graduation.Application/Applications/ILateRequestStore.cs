using Graduation.Application.Authentication;

namespace Graduation.Application.Applications;

public enum LateIssue
{
    None, Forbidden, Window, Topic, AlreadyApplied, Ineligible, Full, Duplicate, Invalid, Self, Changed, Unavailable
}

public sealed class LateRequestException(LateIssue issue) : Exception
{
    public LateIssue Issue { get; } = issue;
}

public sealed record LateTarget(long Id, string Title, short Year, string Lead, DateTime Deadline, LateIssue Issue);

public sealed record LateRequest(long Id, short Year, string Title, string Student, string StudentNo,
    DateTime RequestedAt, DateTime Deadline, string State, string Reason, string Statement,
    string? Feedback, DateTime? DecidedAt, byte[] Version, LateIssue Issue);

public sealed record LatePage(bool Manage, LateTarget? Target, IReadOnlyList<LateTarget> Suggestions,
    IReadOnlyList<LateRequest> Rows, int Total, int Page);

public interface ILateRequestStore
{
    Task<LatePage> ReadAsync(SessionKey actor, bool manage, long? topicId, int page, CancellationToken token);
    Task SubmitAsync(SessionKey actor, long topicId, string reason, string statement, CancellationToken token);
    Task DecideAsync(SessionKey actor, long id, byte[] version, bool accept, string? feedback, CancellationToken token);
}
