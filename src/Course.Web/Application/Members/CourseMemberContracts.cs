using UniversityLoanFund.Domain.Members;

namespace UniversityLoanFund.Application.Members;

public sealed class MemberInput
{
    public string PersonnelCode { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string UserName { get; set; } = "";
    public string Email { get; set; } = "";
    public string MembershipYear { get; set; } = "";
    public string MembershipMonth { get; set; } = "";
    public string MembershipDay { get; set; } = "";
    public string InitialShareRials { get; set; } = "";
    public string OpeningBalanceRials { get; set; } = "";
}
public sealed record MemberResult(bool Saved, string Message, Guid? MemberId = null);
public sealed record MemberView(Guid Id, Guid AccountId, string PersonnelCode, string FirstName, string LastName,
    string UserName, string Email, bool Active, bool InitialPassword, long? InitialShareRials, long Version, DateTimeOffset CreatedAtUtc);
public sealed record MemberPage(IReadOnlyList<MemberView> Items, int Page, int TotalCount);
public sealed record OpeningProposalView(CourseOpeningProposal Proposal, string DisplayName, string Status, string Reason);
public sealed class MemberImportRow
{
    public required int RowNumber { get; init; }
    public required MemberInput Input { get; init; }
    public string Error { get; set; } = "";
}
public interface ICourseMemberWorkbook
{
    byte[] Template();
    IReadOnlyList<MemberInput> Read(byte[] content);
}
