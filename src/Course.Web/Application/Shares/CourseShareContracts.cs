using UniversityLoanFund.Domain.Shares;

namespace UniversityLoanFund.Application.Shares;

public sealed record ShareOptionView(Guid Id, long AmountRials, bool Active, bool Default, int DisplayOrder, long Version);
public sealed record ShareResult(bool Saved, string Message);
public sealed record ShareRequestView(CourseShareRequest Request, string MemberName, string PersonnelCode,
    long? CurrentAmountRials, string Status, string ReviewNote, DateOnly? EffectiveDate);
public sealed record ShareRequestPage(IReadOnlyList<ShareRequestView> Items, int Page, int TotalCount);
public sealed record ShareMemberState(Guid MemberId, CourseShareSelection? Current, CourseShareSelection? Scheduled,
    IReadOnlyList<ShareRequestView> Requests, IReadOnlyList<CourseShareSelection> Selections);
