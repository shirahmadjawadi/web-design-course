namespace UniversityLoanFund.Domain.Completion;

public sealed class CourseDemoData
{
    public required int SchemaVersion { get; init; }
    public required List<CourseAdjustment> Adjustments { get; init; }
    public required List<CourseReversal> Reversals { get; init; }
    public required List<CourseCashOpening> CashOpenings { get; init; }
    public required List<CourseNotice> Notices { get; init; }
    public required List<CourseNoticeRead> NoticeReads { get; init; }
}
public sealed record CourseAdjustment(Guid Id, Guid MemberId, string Direction, long AmountRials, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseReversal(Guid Id, string Kind, Guid TargetId, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseCashOpening(Guid Id, long AmountRials, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseNotice(Guid Id, Guid MemberId, string Title, string Body, string Path, DateTimeOffset OccurredAtUtc);
public sealed record CourseNoticeRead(Guid NoticeId, Guid ActorId, DateTimeOffset OccurredAtUtc);
