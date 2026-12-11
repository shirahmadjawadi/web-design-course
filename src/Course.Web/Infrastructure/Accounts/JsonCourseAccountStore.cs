using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Domain.Accounts;

namespace UniversityLoanFund.Infrastructure.Accounts;

public sealed class JsonCourseAccountStore : ICourseAccountStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly PasswordHasher<CourseAccount> hasher = new();
    private readonly Dictionary<Guid, string> passwordHashes = [];
    public CourseAccountData Data { get; }
    public JsonCourseAccountStore(CourseAccountData template)
    {
        Validate(template);
        Data = JsonSerializer.Deserialize<CourseAccountData>(JsonSerializer.Serialize(template, Options), Options)!;
        // Public fixtures contain no credentials; initial demonstration hashes live only in this scope.
        foreach (var account in Data.Accounts) SetPassword(account.Id, account.UserName);
    }
    public static CourseAccountData LoadSeed(string path)
    {
        var data = JsonSerializer.Deserialize<CourseAccountData>(File.ReadAllText(path), Options)
            ?? throw new InvalidDataException("Account seed is required.");
        Validate(data);
        return data;
    }
    public bool VerifyPassword(Guid accountId, string password)
    {
        var account = Data.Accounts.SingleOrDefault(x => x.Id == accountId);
        return account is not null && password.Length <= 100 && passwordHashes.TryGetValue(accountId, out var hash) &&
            hasher.VerifyHashedPassword(account, hash, password) != PasswordVerificationResult.Failed;
    }
    public void SetPassword(Guid accountId, string password)
    {
        var account = Data.Accounts.Single(x => x.Id == accountId);
        passwordHashes[accountId] = hasher.HashPassword(account, password);
    }
    private static void Validate(CourseAccountData data)
    {
        if (data.SchemaVersion != 1 || data.Accounts is null || data.Events is null || data.Events.Count != 0 ||
            data.Accounts.Count is < 1 or > 100 || data.Accounts.Any(x => x is null))
            throw new InvalidDataException("Unsupported account seed.");
        if (data.Accounts.Select(x => x.Id).Distinct().Count() != data.Accounts.Count ||
            data.Accounts.Select(x => x.UserName).Distinct(StringComparer.Ordinal).Count() != data.Accounts.Count ||
            data.Accounts.Where(x => x.EmployeeId.HasValue).Select(x => x.EmployeeId).Distinct().Count() != data.Accounts.Count(x => x.EmployeeId.HasValue) ||
            data.Accounts.Count(x => x.Role == CourseRoles.SuperAdmin) != 1 ||
            data.Accounts.Where(x => x.Role is CourseRoles.FundAdmin or CourseRoles.FinancialAdmin).GroupBy(x => x.Role).Any(x => x.Count() > 1))
            throw new InvalidDataException("Account seed identifiers or roles conflict.");
        foreach (var account in data.Accounts)
        {
            if (account.Id == Guid.Empty || account.EmployeeId == Guid.Empty ||
                string.IsNullOrWhiteSpace(account.DisplayName) || account.DisplayName.Length > 100 ||
                CourseAccountRules.NormalizeUserName(account.UserName) != account.UserName ||
                !CourseRoles.IsAssignable(account.Role) && account.Role != CourseRoles.SuperAdmin ||
                !account.RequiresPasswordChange || account.DocumentsAcceptedAtUtc is not null ||
                account.Version != 1 || account.FailedAttempts != 0 || account.LockedUntilUtc is not null ||
                account.InitialShareRials is <= 0 || account.EmployeeId is null && account.InitialShareRials is not null)
                throw new InvalidDataException("Invalid initial account seed.");
        }
    }
}
