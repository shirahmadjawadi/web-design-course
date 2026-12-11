namespace UniversityLoanFund.Domain.Members;

public sealed class CourseMemberData
{
    public required int SchemaVersion { get; init; }
    public required List<long> InitialShareOptionsRials { get; init; }
    public required List<CourseMember> Members { get; init; }
    public required List<CourseProfileChange> ProfileChanges { get; init; }
    public required List<CourseMembershipEvidence> MembershipEvidence { get; init; }
    public required List<CourseOpeningProposal> OpeningProposals { get; init; }
    public required List<CourseOpeningDecision> OpeningDecisions { get; init; }
}
public sealed class CourseMember
{
    public required Guid Id { get; init; }
    public required Guid AccountId { get; init; }
    public required string PersonnelCode { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string Email { get; set; }
    public required long? InitialShareRials { get; init; }
    public required long Version { get; set; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
}
public sealed record CourseProfileChange(Guid Id, Guid MemberId, Guid ActorId, string Field,
    string PreviousValue, string NewValue, DateTimeOffset OccurredAtUtc);
public sealed record CourseMembershipEvidence(Guid Id, Guid MemberId, Guid ActorId, string Kind,
    DateOnly? StartedOn, string Reason, DateTimeOffset OccurredAtUtc);
public sealed record CourseOpeningProposal(Guid Id, Guid MemberId, long AmountRials, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseOpeningDecision(Guid Id, Guid ProposalId, Guid ActorId, bool Approved, string Reason, DateTimeOffset OccurredAtUtc);
