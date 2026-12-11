using System.Text.Json;
using System.Text.Json.Serialization;
using UniversityLoanFund.Application.Members;
using UniversityLoanFund.Domain.Accounts;
using UniversityLoanFund.Domain.Members;

namespace UniversityLoanFund.Infrastructure.Members;

public static class JsonCourseMemberData
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static CourseMemberData LoadSeed(string path, CourseAccountData accounts)
    {
        var data = JsonSerializer.Deserialize<CourseMemberData>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Member seed is required.");
        if (data.SchemaVersion != 1 || data.Members is null || data.InitialShareOptionsRials is null || data.ProfileChanges is null ||
            data.MembershipEvidence is null || data.OpeningProposals is null || data.OpeningDecisions is null ||
            data.InitialShareOptionsRials.Count is < 1 or > 20 || data.InitialShareOptionsRials.Any(x => x <= 0) ||
            data.InitialShareOptionsRials.Distinct().Count() != data.InitialShareOptionsRials.Count ||
            data.Members.Count > 100 || data.ProfileChanges.Count + data.MembershipEvidence.Count + data.OpeningProposals.Count + data.OpeningDecisions.Count != 0)
            throw new InvalidDataException("Invalid initial member contract.");
        if (data.Members.Any(x => x is null) || data.Members.Select(x => x.Id).Distinct().Count() != data.Members.Count ||
            data.Members.Select(x => x.AccountId).Distinct().Count() != data.Members.Count ||
            data.Members.Count != accounts.Accounts.Count(x => x.EmployeeId is not null) ||
            data.Members.Where(x => x.PersonnelCode.Length > 0).GroupBy(x => x.PersonnelCode).Any(x => x.Count() > 1) ||
            data.Members.Where(x => x.Email.Length > 0).GroupBy(x => x.Email, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
            throw new InvalidDataException("Member seed identifiers conflict.");
        foreach (var member in data.Members)
        {
            var account = accounts.Accounts.SingleOrDefault(x => x.Id == member.AccountId);
            if (member.Id == Guid.Empty || member.Version != 1 || member.CreatedAtUtc.Offset != TimeSpan.Zero ||
                !CourseMemberRules.NormalizePersianName(member.FirstName, "FirstName").IsValid || !CourseMemberRules.NormalizePersianName(member.LastName, "LastName").IsValid ||
                !CourseMemberRules.NormalizeEmail(member.Email).IsValid || !CourseMemberRules.NormalizePersonnelCode(member.PersonnelCode, accounts.PersonnelCodeRequired).IsValid ||
                !data.InitialShareOptionsRials.Contains(member.InitialShareRials) || account?.EmployeeId != member.Id || account.InitialShareRials != member.InitialShareRials)
                throw new InvalidDataException("Invalid linked member seed.");
        }
        return data;
    }
    public static CourseMemberData Clone(CourseMemberData template) => JsonSerializer.Deserialize<CourseMemberData>(JsonSerializer.Serialize(template, Options), Options)!;
}
