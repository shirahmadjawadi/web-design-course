namespace UniversityLoanFund.Domain.Shares;

public sealed class CourseShareData
{
    public required int SchemaVersion { get; init; }
    public required List<CourseShareOption> Options { get; init; }
    public required List<CourseShareSelection> Selections { get; init; }
    public required List<CourseShareRequest> Requests { get; init; }
    public required List<CourseShareDecision> Decisions { get; init; }
    public required List<CourseShareOptionEvent> OptionEvents { get; init; }
}
public sealed class CourseShareOption
{
    public required Guid Id { get; init; }
    public required long AmountRials { get; set; }
    public required bool IsActive { get; set; }
    public required bool IsDefault { get; set; }
    public required int DisplayOrder { get; set; }
    public required long Version { get; set; }
}
public sealed record CourseShareSelection(Guid Id, Guid MemberId, Guid OptionId, long AmountRials,
    DateOnly EffectiveDate, Guid ActorId, DateTimeOffset OccurredAtUtc, string Reason, Guid? RequestId);
public sealed record CourseShareRequest(Guid Id, Guid MemberId, Guid OptionId, long AmountRials,
    string Explanation, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseShareDecision(Guid Id, Guid RequestId, string Kind, Guid ActorId,
    string Reason, DateOnly? EffectiveDate, DateTimeOffset OccurredAtUtc);
public sealed record CourseShareOptionEvent(Guid Id, Guid OptionId, Guid ActorId, long AmountRials,
    bool IsActive, bool IsDefault, int DisplayOrder, long Version, DateTimeOffset OccurredAtUtc);
