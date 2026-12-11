namespace UniversityLoanFund.Domain.Accounts;

public static class CourseRoles
{
    public const string Member = "Member";
    public const string FundAdmin = "FundAdmin";
    public const string FinancialAdmin = "FinancialAdmin";
    public const string SuperAdmin = "SuperAdmin";
    public static bool IsAssignable(string role) => role is Member or FundAdmin or FinancialAdmin;
}

public sealed class CourseAccount
{
    public required Guid Id { get; init; }
    public required Guid? EmployeeId { get; init; }
    public required string DisplayName { get; init; }
    public required string UserName { get; init; }
    public required string Role { get; set; }
    public required bool IsActive { get; set; }
    public required bool RequiresPasswordChange { get; set; }
    public required DateTimeOffset? DocumentsAcceptedAtUtc { get; set; }
    public required long? InitialShareRials { get; init; }
    public required long Version { get; set; }
    public required int FailedAttempts { get; set; }
    public required DateTimeOffset? LockedUntilUtc { get; set; }
}

public sealed class CourseAccountData
{
    public required int SchemaVersion { get; init; }
    public required bool PersonnelCodeRequired { get; set; }
    public required List<CourseAccount> Accounts { get; init; }
    public required List<CourseAccountEvent> Events { get; init; }
}

public sealed record CourseAccountEvent(Guid Id, Guid? ActorId, Guid TargetId, string Kind,
    DateTimeOffset OccurredAtUtc, string? PreviousRole = null, string? NextRole = null,
    bool? PreviousActive = null, bool? NextActive = null);

public static class CourseAccountRules
{
    // A single canonical spelling keeps seed validation, lookup and uniqueness consistent.
    public static string? NormalizeUserName(string? input)
    {
        if (input is null || input.Length > 100) return null;
        var value = input.Trim().ToLowerInvariant();
        return value.Length is >= 3 and <= 32 && value[0] is >= 'a' and <= 'z' &&
            value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-') ? value : null;
    }
    public static bool ValidPassword(string? value, string? confirmation, string userName) =>
        !string.IsNullOrWhiteSpace(value) && value.Length is >= 6 and <= 100 && value == confirmation && value != userName;
}
