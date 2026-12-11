using System.Text.Json;
using System.Text.Json.Serialization;
using UniversityLoanFund.Domain.Contributions;

namespace UniversityLoanFund.Infrastructure.Contributions;

public static class JsonCourseContributionData
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static CourseContributionData LoadSeed(string path)
    {
        var data = JsonSerializer.Deserialize<CourseContributionData>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Contribution seed required.");
        if (data.SchemaVersion != 1 || data.ProcessingDay is < 1 or > 29 || data.SettingChanges is null || data.Batches is null || data.Items is null || data.Finalizations is null || data.LatePayments is null ||
            data.SettingChanges.Count + data.Batches.Count + data.Items.Count + data.Finalizations.Count + data.LatePayments.Count != 0) throw new InvalidDataException("Invalid initial contribution contract.");
        return data;
    }
    public static CourseContributionData Clone(CourseContributionData template) => JsonSerializer.Deserialize<CourseContributionData>(JsonSerializer.Serialize(template, Options), Options)!;
}
