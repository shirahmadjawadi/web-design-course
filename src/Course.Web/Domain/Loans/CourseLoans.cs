namespace UniversityLoanFund.Domain.Loans;

public sealed class CourseLoanData
{
    public required int SchemaVersion { get; init; }
    public required CourseLoanPolicy Policy { get; set; }
    public required List<CourseLoanPolicyChange> PolicyChanges { get; init; }
    public required List<CourseLoanRequest> Requests { get; init; }
    public required List<CourseLoanRequestEvent> Events { get; init; }
    public required List<CourseLoanMessage> Messages { get; init; }
    public required List<CourseLoanLifecycle> Lifecycle { get; init; }
}
public sealed record CourseLoanPolicy(long MaximumRials, int BalanceMultiplier, int MembershipMonths, int WaitingMonths, long Version);
public sealed record CourseLoanPolicyChange(Guid Id, CourseLoanPolicy Previous, CourseLoanPolicy Next, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanRequest(Guid Id, Guid MemberId, long AmountRials, long CeilingRials, int InstallmentCount, string Explanation, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanRequestEvent(Guid Id, Guid RequestId, string Kind, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanMessage(Guid Id, Guid RequestId, Guid ActorId, string AuthorKind, string Body, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanLifecycle(Guid Id, Guid LoanId, Guid MemberId, string Kind, int WaitingMonths, DateTimeOffset OccurredAtUtc);
