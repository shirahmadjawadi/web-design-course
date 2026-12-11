using UniversityLoanFund.Domain.Accounts;

namespace UniversityLoanFund.Application.Accounts;

public interface ICourseAccountStore
{
    CourseAccountData Data { get; }
    bool VerifyPassword(Guid accountId, string password);
    void SetPassword(Guid accountId, string password);
}
public enum AccountResult { Saved, InvalidLogin, Forbidden, InvalidPassword, AcceptanceRequired, Invalid, Conflict, RoleOccupied, DuplicateUserName }
public sealed record AccountView(Guid Id, Guid? EmployeeId, string DisplayName, string UserName, string Role,
    bool IsActive, bool RequiresPasswordChange, DateTimeOffset? DocumentsAcceptedAtUtc, long? InitialShareRials, long Version);
public sealed record AccountPage(IReadOnlyList<AccountView> Items, int Page, int TotalCount);
public sealed record CourseRouteAccess(bool Allowed, string? Destination = null);
