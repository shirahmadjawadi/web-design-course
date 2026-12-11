namespace UniversityLoanFund.Domain.Contributions;

public sealed class CourseContributionData
{
    public required int SchemaVersion { get; init; }
    public required int ProcessingDay { get; set; }
    public required List<CourseProcessingDayChange> SettingChanges { get; init; }
    public required List<CourseContributionBatch> Batches { get; init; }
    public required List<CourseContributionItem> Items { get; init; }
    public required List<CourseContributionFinalization> Finalizations { get; init; }
    public required List<CourseLateContribution> LatePayments { get; init; }
}
public sealed record CourseProcessingDayChange(Guid Id, int PreviousDay, int NextDay, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseContributionBatch(Guid Id, int PersianYear, int PersianMonth, DateTimeOffset PreparedAtUtc);
public sealed record CourseContributionItem(Guid Id, Guid BatchId, Guid MemberId, Guid OptionId, long AmountRials);
public sealed record CourseContributionDecision(Guid ItemId, bool Paid);
public sealed record CourseContributionFinalization(Guid Id, Guid BatchId, Guid ActorId,
    DateTimeOffset OccurredAtUtc, IReadOnlyList<CourseContributionDecision> Decisions);
public sealed record CourseLateContribution(Guid Id, Guid ItemId, Guid ActorId, DateTimeOffset OccurredAtUtc);
