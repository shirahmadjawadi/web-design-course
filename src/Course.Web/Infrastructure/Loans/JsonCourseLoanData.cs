using System.Text.Json;
using System.Text.Json.Serialization;
using UniversityLoanFund.Domain.Loans;

namespace UniversityLoanFund.Infrastructure.Loans;

public static class JsonCourseLoanData
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static CourseLoanData LoadSeed(string path)
    {
        var data = JsonSerializer.Deserialize<CourseLoanData>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Loan seed required.");
        if (data.SchemaVersion != 1 || data.Receipts is null || data.Reviews is null || data.LegacyOpenings is null || data.Revisions is null || data.Policy is null || data.Requests is null || data.PolicyChanges is null || data.Events is null || data.Messages is null || data.Lifecycle is null || data.Disbursements is null || data.Installments is null ||
            data.Policy.MaximumRials <= 0 || data.Policy.BalanceMultiplier is < 1 or > 10 || data.Policy.MembershipMonths is < 1 or > 120 || data.Policy.WaitingMonths is < 1 or > 24 || data.Policy.Version != 1 ||
            data.Receipts.Count + data.Reviews.Count + data.LegacyOpenings.Count + data.Revisions.Count + data.Requests.Count + data.PolicyChanges.Count + data.Events.Count + data.Messages.Count + data.Lifecycle.Count + data.Disbursements.Count + data.Installments.Count != 0) throw new InvalidDataException("Invalid initial loan contract.");
        return data;
    }
    public static CourseLoanData Clone(CourseLoanData template) => JsonSerializer.Deserialize<CourseLoanData>(JsonSerializer.Serialize(template, Options), Options)!;
}
