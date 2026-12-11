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
    public required List<CourseLoanDisbursement> Disbursements { get; init; }
    public required List<CourseLoanInstallment> Installments { get; init; }
    public List<CourseInstallmentReceipt> Receipts { get; init; } = [];
    public List<CourseInstallmentReview> Reviews { get; init; } = [];
    public List<CourseLegacyOpening> LegacyOpenings { get; init; } = [];
    public List<CourseLegacyRevision> Revisions { get; init; } = [];
}
public sealed record CourseLoanPolicy(long MaximumRials, int BalanceMultiplier, int MembershipMonths, int WaitingMonths, long Version);
public sealed record CourseLoanPolicyChange(Guid Id, CourseLoanPolicy Previous, CourseLoanPolicy Next, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanRequest(Guid Id, Guid MemberId, long AmountRials, long CeilingRials, int InstallmentCount, string Explanation, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanRequestEvent(Guid Id, Guid RequestId, string Kind, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanMessage(Guid Id, Guid RequestId, Guid ActorId, string AuthorKind, string Body, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanLifecycle(Guid Id, Guid LoanId, Guid MemberId, string Kind, int WaitingMonths, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanDisbursement(Guid Id, Guid? RequestId, Guid MemberId, long PrincipalRials,
    int InstallmentCount, int ProcessingDay, string Reference, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLoanInstallment(Guid Id, Guid LoanId, int Sequence, long AmountRials, DateOnly DueDate);
public sealed record CourseInstallmentReceipt(Guid Id, Guid InstallmentId, long AmountRials, string Kind, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseInstallmentDecision(Guid InstallmentId, long AmountRials, bool Paid);
public sealed record CourseInstallmentReview(Guid Id, int Year, int Month, IReadOnlyList<CourseInstallmentDecision> Decisions, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLegacyOpening(Guid LoanId, long OriginalPaidRials, int OriginalPaidCount, long OpeningRemainingRials, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseLegacyRevision(Guid Id, Guid LoanId, int Number, IReadOnlyList<CourseRevisedAmount> Amounts, string Reason, Guid ActorId, DateTimeOffset OccurredAtUtc);
public sealed record CourseRevisedAmount(Guid InstallmentId, long AmountRials);
