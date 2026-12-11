using UniversityLoanFund.Domain.Accounts;
using UniversityLoanFund.Domain.Completion;
using UniversityLoanFund.Domain.Loans;

namespace UniversityLoanFund.Application.Accounts;

public sealed class CourseAccountService(ICourseAccountStore store, TimeProvider time, CourseDemoData? demo = null, CourseLoanData? loanData = null)
{
    private Guid? currentId;
    private long issuedVersion;
    public event Action? Changed;
    private CourseAccount? CurrentRecord
    {
        get
        {
            var value = store.Data.Accounts.SingleOrDefault(x => x.Id == currentId);
            return value is not null && value.IsActive && value.Version == issuedVersion &&
                (value.LockedUntilUtc is null || value.LockedUntilUtc <= time.GetUtcNow()) ? value : null;
        }
    }
    public AccountView? Current => CurrentRecord is { } account ? View(account) : null;
    public bool IsReady => CurrentRecord is { RequiresPasswordChange: false };
    public bool CanManageAccounts => IsReady && CurrentRecord!.Role is CourseRoles.SuperAdmin or CourseRoles.FundAdmin;
    public bool IsSuperAdmin => IsReady && CurrentRecord!.Role == CourseRoles.SuperAdmin;
    public bool HasLinkedEmployee => IsReady && CurrentRecord!.EmployeeId is not null;
    public int UnreadNotices => !HasLinkedEmployee||demo is null?0:demo.Notices.Count(x=>x.MemberId==CurrentRecord!.EmployeeId&&!demo.NoticeReads.Any(r=>r.NoticeId==x.Id&&r.ActorId==CurrentRecord.Id));
    public int PendingLoans => !IsFundAdmin||loanData is null?0:loanData.Requests.Count(x=>(loanData.Events.LastOrDefault(e=>e.RequestId==x.Id)?.Kind??"PendingReview") is "PendingReview" or "CancellationRequested");
    internal void RefreshDisplay()=>Changed?.Invoke();
    public bool CanManageMembers => CanManageAccounts;
    public bool IsFundAdmin => IsReady && CurrentRecord!.Role == CourseRoles.FundAdmin;
    public bool IsFinancialAdmin => IsReady && CurrentRecord!.Role == CourseRoles.FinancialAdmin;
    public bool RegistrationPersonnelCodeRequired => CanManageMembers && store.Data.PersonnelCodeRequired;
    public bool PersonnelCodeRequired => IsSuperAdmin && store.Data.PersonnelCodeRequired;
    public IReadOnlyList<AccountView> Samples => store.Data.Accounts.Select(View).ToArray();
    public string StartPath => CurrentRecord switch
    {
        null => "/Account/Login",
        { RequiresPasswordChange: true, DocumentsAcceptedAtUtc: null } => "/Account/Manage/AcceptFundDocuments",
        { RequiresPasswordChange: true } => "/Account/Manage/ChangePassword",
        { Role: CourseRoles.SuperAdmin } => "/super-admin",
        { Role: CourseRoles.FundAdmin } => "/admin",
        { Role: CourseRoles.FinancialAdmin } => "/financial-admin",
        { EmployeeId: not null } => "/employee",
        _ => "/Account/Manage"
    };

    public AccountResult Login(string? userName, string? password)
    {
        currentId = null;
        var normalized = CourseAccountRules.NormalizeUserName(userName);
        var account = store.Data.Accounts.SingleOrDefault(x => x.UserName == normalized);
        var now = time.GetUtcNow();
        if (account is null || !account.IsActive || account.LockedUntilUtc > now || string.IsNullOrEmpty(password) || password.Length > 100)
        {
            Changed?.Invoke();
            return AccountResult.InvalidLogin;
        }
        if (!store.VerifyPassword(account.Id, password))
        {
            account.FailedAttempts++;
            if (account.FailedAttempts >= 5)
            {
                account.LockedUntilUtc = now.AddMinutes(15);
                account.FailedAttempts = 0;
            }
            Changed?.Invoke();
            return AccountResult.InvalidLogin;
        }
        account.FailedAttempts = 0;
        account.LockedUntilUtc = null;
        currentId = account.Id;
        issuedVersion = account.Version;
        Append(account.Id, "SignedIn");
        Changed?.Invoke();
        return AccountResult.Saved;
    }
    public void Logout()
    {
        if (currentId is { } id && CurrentRecord is not null) Append(id, "SignedOut");
        currentId = null;
        Changed?.Invoke();
    }
    public AccountResult AcceptDocuments(bool accepted)
    {
        if (CurrentRecord is not { } account) return AccountResult.Forbidden;
        if (!accepted) return AccountResult.AcceptanceRequired;
        if (account.DocumentsAcceptedAtUtc is null)
        {
            account.DocumentsAcceptedAtUtc = time.GetUtcNow();
            Append(account.Id, "DocumentsAccepted");
            Changed?.Invoke();
        }
        return AccountResult.Saved;
    }
    public AccountResult ChangePassword(string oldPassword, string newPassword, string confirmation)
    {
        if (CurrentRecord is not { } account) return AccountResult.Forbidden;
        if (account.RequiresPasswordChange && account.DocumentsAcceptedAtUtc is null) return AccountResult.AcceptanceRequired;
        if (!CourseAccountRules.ValidPassword(newPassword, confirmation, account.UserName)) return AccountResult.InvalidPassword;
        if (string.IsNullOrEmpty(oldPassword) || oldPassword.Length > 100 || !store.VerifyPassword(account.Id, oldPassword)) return AccountResult.InvalidPassword;
        store.SetPassword(account.Id, newPassword);
        account.RequiresPasswordChange = false;
        account.Version++;
        issuedVersion = account.Version;
        Append(account.Id, "PasswordChanged");
        Changed?.Invoke();
        return AccountResult.Saved;
    }
    public CourseRouteAccess Access(string path)
    {
        path = "/" + path.Split('?', '#')[0].Trim('/');
        if (path is "/" or "/news" or "/Error" or "/not-found" or "/Account/Login" or "/Account/AccessDenied" ||
            path.StartsWith("/news/", StringComparison.Ordinal) || path.StartsWith("/fund-documents/", StringComparison.Ordinal)) return new(true);
        if (CurrentRecord is null) return new(false, "/Account/Login");
        if (!IsReady && path != StartPath) return new(false, StartPath);
        var allowed = path switch
        {
            "/super-admin/users" => CanManageAccounts,
            "/super-admin" => IsSuperAdmin,
            "/admin" => IsReady && CurrentRecord.Role == CourseRoles.FundAdmin,
            "/financial-admin" => IsReady && CurrentRecord.Role == CourseRoles.FinancialAdmin,
            "/employee" => HasLinkedEmployee,
            "/employee/profile" or "/employee/notifications" or "/employee/corrections" or "/employee/balance-adjustments" or "/employee/financial-history" => HasLinkedEmployee,
            "/admin/news" or "/admin/documents" or "/admin/fund-cash" => IsFundAdmin,
            "/admin/financial-activity" or "/admin/financial-activity/export" or "/financial-admin/payroll-summary" or "/financial-admin/payroll-export" or "/financial-admin/corrections/history" => IsFundAdmin || IsFinancialAdmin || IsSuperAdmin,
            "/financial-admin/installments" or "/financial-admin/balance-adjustments" or "/financial-admin/corrections" => IsFinancialAdmin,
            "/employee/monthly-share" => HasLinkedEmployee,
            "/employee/contributions" => HasLinkedEmployee,
            "/employee/loans" => HasLinkedEmployee,
            "/employee/operational-loans" => HasLinkedEmployee,
            "/financial-admin/loan-disbursements" => IsFinancialAdmin,
            "/admin/loan-policy" or "/admin/loan-requests" => IsFundAdmin,
            "/financial-admin/monthly-processing" or "/financial-admin/monthly-contributions" or "/financial-admin/late-contributions" => IsFinancialAdmin,
            "/admin/monthly-share-options" => IsFundAdmin,
            "/financial-admin/monthly-share-requests" => IsFinancialAdmin,
            "/admin/employees" or "/admin/employees/new" or "/admin/employees/import" => CanManageMembers,
            "/admin/membership-eligibility" => IsFundAdmin,
            "/financial-admin/opening-balance-proposals" => IsFinancialAdmin,
            "/Account/Manage" => IsReady,
            "/Account/Manage/ChangePassword" => CurrentRecord.DocumentsAcceptedAtUtc is not null || IsReady,
            "/Account/Manage/AcceptFundDocuments" => true,
            _ => path.StartsWith("/admin/news/", StringComparison.Ordinal) && IsFundAdmin || path.StartsWith("/financial-admin/corrections/", StringComparison.Ordinal) && IsFinancialAdmin || path.StartsWith("/admin/employees/", StringComparison.Ordinal) && CanManageMembers || path.StartsWith("/financial-admin/monthly-share-requests/", StringComparison.Ordinal) && IsFinancialAdmin || path.StartsWith("/employee/loans/", StringComparison.Ordinal) && HasLinkedEmployee || path.StartsWith("/admin/loan-requests/", StringComparison.Ordinal) && IsFundAdmin || path.StartsWith("/employee/operational-loans/", StringComparison.Ordinal) && HasLinkedEmployee || path.StartsWith("/financial-admin/loans/", StringComparison.Ordinal) && IsFinancialAdmin
        };
        return new(allowed, allowed ? null : "/Account/AccessDenied");
    }
    public AccountPage List(string? search, int page, int pageSize = 5, string? status = null)
    {
        if (!CanManageAccounts) return new([], 1, 0);
        var query = (search ?? "").Trim();
        query = CourseAccountRules.NormalizeUserName(query) ?? query;
        if (query.Length > 200) return new([], 1, 0);
        var all = store.Data.Accounts.Where(Visible).Where(x => status switch { "Active" => x.IsActive, "Inactive" => !x.IsActive, _ => true })
            .Where(x => query.Length == 0 || x.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) || x.UserName.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Role).ThenBy(x => x.Id).ToArray();
        var size = Math.Clamp(pageSize, 1, 50);
        var current = Math.Clamp(page, 1, Math.Max(1, (all.Length + size - 1) / size));
        return new(all.Skip((current - 1) * size).Take(size).Select(View).ToArray(), current, all.Length);
    }
    public bool CanManage(AccountView target) => CanManageAccounts && target.Role != CourseRoles.SuperAdmin &&
        target.Id != currentId && (IsSuperAdmin || target.Role == CourseRoles.Member && target.EmployeeId is not null);
    private bool Visible(CourseAccount target) => IsSuperAdmin || target.Role == CourseRoles.Member && target.EmployeeId is not null;
    private bool Manageable(CourseAccount target) => CanManage(View(target));

    public AccountResult UpdateAccount(Guid id, long expectedVersion, string role, bool active)
    {
        var target = store.Data.Accounts.SingleOrDefault(x => x.Id == id);
        if (target is null || !Manageable(target)) return AccountResult.Forbidden;
        if (target.Version != expectedVersion) return AccountResult.Conflict;
        if (!CourseRoles.IsAssignable(role) || !IsSuperAdmin && role != target.Role) return AccountResult.Forbidden;
        if (role != CourseRoles.Member && store.Data.Accounts.Any(x => x.Id != id && x.Role == role)) return AccountResult.RoleOccupied;
        if (target.Role == role && target.IsActive == active && (!active || target.FailedAttempts == 0 && target.LockedUntilUtc is null)) return AccountResult.Saved;
        var previousRole = target.Role;
        var previousActive = target.IsActive;
        target.Role = role; target.IsActive = active; target.Version++;
        if (active) { target.FailedAttempts = 0; target.LockedUntilUtc = null; }
        Append(id, "AccountUpdated", previousRole, role, previousActive, active);
        Changed?.Invoke();
        return AccountResult.Saved;
    }
    public AccountResult SetActive(IReadOnlyDictionary<Guid, long> selected, bool active)
    {
        if (!CanManageAccounts || selected.Count is 0 or > 100) return AccountResult.Forbidden;
        var targets = selected.Keys.Select(id => store.Data.Accounts.SingleOrDefault(x => x.Id == id)).ToArray();
        if (targets.Any(x => x is null || !Manageable(x))) return AccountResult.Forbidden;
        if (targets.Any(x => x!.Version != selected[x.Id])) return AccountResult.Conflict;
        foreach (var target in targets.Cast<CourseAccount>())
        {
            if (target.IsActive == active && (!active || target.FailedAttempts == 0 && target.LockedUntilUtc is null)) continue;
            var previous = target.IsActive;
            target.IsActive = active; target.Version++;
            if (active) { target.FailedAttempts = 0; target.LockedUntilUtc = null; }
            Append(target.Id, "AccountUpdated", target.Role, target.Role, previous, active);
        }
        Changed?.Invoke();
        return AccountResult.Saved;
    }
    public AccountResult CreateAdministrator(string displayName, string userName, string role)
    {
        if (!IsSuperAdmin || role is not CourseRoles.FundAdmin and not CourseRoles.FinancialAdmin) return AccountResult.Forbidden;
        var normalized = CourseAccountRules.NormalizeUserName(userName);
        if (normalized is null || string.IsNullOrWhiteSpace(displayName) || displayName.Length > 100) return AccountResult.Invalid;
        if (store.Data.Accounts.Count >= 100) return AccountResult.Invalid;
        if (store.Data.Accounts.Any(x => x.UserName == normalized)) return AccountResult.DuplicateUserName;
        if (store.Data.Accounts.Any(x => x.Role == role)) return AccountResult.RoleOccupied;
        var account = new CourseAccount { Id = Guid.NewGuid(), EmployeeId = null, DisplayName = displayName.Trim(), UserName = normalized,
            Role = role, IsActive = true, RequiresPasswordChange = true, DocumentsAcceptedAtUtc = null, InitialShareRials = null,
            Version = 1, FailedAttempts = 0, LockedUntilUtc = null };
        store.Data.Accounts.Add(account);
        store.SetPassword(account.Id, normalized);
        Append(account.Id, "AccountCreated", nextRole: role, nextActive: true);
        Changed?.Invoke();
        return AccountResult.Saved;
    }
    public AccountResult ResetPassword(Guid id, long expectedVersion, string password, string confirmation)
    {
        var target = store.Data.Accounts.SingleOrDefault(x => x.Id == id);
        if (target is null || !Manageable(target)) return AccountResult.Forbidden;
        if (target.Version != expectedVersion) return AccountResult.Conflict;
        if (!CourseAccountRules.ValidPassword(password, confirmation, target.UserName)) return AccountResult.InvalidPassword;
        store.SetPassword(id, password);
        target.RequiresPasswordChange = false; target.Version++;
        Append(id, "PasswordReset");
        Changed?.Invoke();
        return AccountResult.Saved;
    }
    public AccountResult SetPersonnelCodeRequired(bool required)
    {
        if (!IsSuperAdmin) return AccountResult.Forbidden;
        if (store.Data.PersonnelCodeRequired != required)
        {
            store.Data.PersonnelCodeRequired = required;
            Append(currentId!.Value, "RegistrationSettingChanged");
            Changed?.Invoke();
        }
        return AccountResult.Saved;
    }
    public IReadOnlyList<CourseAccountEvent> RecentEvents() => !CanManageAccounts ? [] :
        store.Data.Events.Where(x => IsSuperAdmin || store.Data.Accounts.Any(a => a.Id == x.TargetId && Visible(a)))
            .OrderByDescending(x => x.OccurredAtUtc).Take(20).ToArray();
    private void Append(Guid targetId, string kind, string? previousRole = null, string? nextRole = null, bool? previousActive = null, bool? nextActive = null) =>
        store.Data.Events.Add(new(Guid.NewGuid(), currentId, targetId, kind, time.GetUtcNow(), previousRole, nextRole, previousActive, nextActive));
    private static AccountView View(CourseAccount value) => new(value.Id, value.EmployeeId, value.DisplayName, value.UserName,
        value.Role, value.IsActive, value.RequiresPasswordChange, value.DocumentsAcceptedAtUtc, value.InitialShareRials, value.Version);

    internal AccountResult RegisterMember(Guid memberId, string displayName, string userName, long initialShareRials, out Guid accountId)
    {
        accountId = Guid.Empty;
        if (!CanManageMembers) return AccountResult.Forbidden;
        if (store.Data.Accounts.Count >= 100 || CourseAccountRules.NormalizeUserName(userName) != userName) return AccountResult.Invalid;
        if (store.Data.Accounts.Any(x => x.UserName == userName)) return AccountResult.DuplicateUserName;
        var account = new CourseAccount { Id = Guid.NewGuid(), EmployeeId = memberId, DisplayName = displayName, UserName = userName,
            Role = CourseRoles.Member, IsActive = true, RequiresPasswordChange = true, DocumentsAcceptedAtUtc = null,
            InitialShareRials = initialShareRials, Version = 1, FailedAttempts = 0, LockedUntilUtc = null };
        store.Data.Accounts.Add(account);
        store.SetPassword(account.Id, userName);
        accountId = account.Id;
        Append(account.Id, "MemberAccountCreated");
        Changed?.Invoke();
        return AccountResult.Saved;
    }

    internal AccountResult UpdateMemberIdentity(Guid accountId, string displayName, string userName)
    {
        var account = store.Data.Accounts.SingleOrDefault(x => x.Id == accountId && x.EmployeeId is not null);
        if (account is null || !CanManageMembers && !(HasLinkedEmployee && CurrentRecord!.Id == accountId)) return AccountResult.Forbidden;
        if (CourseAccountRules.NormalizeUserName(userName) != userName) return AccountResult.Invalid;
        if (store.Data.Accounts.Any(x => x.Id != accountId && x.UserName == userName)) return AccountResult.DuplicateUserName;
        if (account.RequiresPasswordChange && account.UserName != userName) return AccountResult.Invalid;
        if (account.UserName != userName)
        {
            account.UserName = userName;
            account.Version++;
            if (account.Id == currentId) issuedVersion = account.Version;
            Append(account.Id, "UserNameChanged");
        }
        account.DisplayName = displayName;
        Changed?.Invoke();
        return AccountResult.Saved;
    }
}
