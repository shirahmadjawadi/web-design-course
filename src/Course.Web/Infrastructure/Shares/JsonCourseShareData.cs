using System.Text.Json;
using System.Text.Json.Serialization;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Domain.Shares;

namespace UniversityLoanFund.Infrastructure.Shares;

public static class JsonCourseShareData
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static CourseShareData LoadSeed(string path, CourseMemberData members)
    {
        var data = JsonSerializer.Deserialize<CourseShareData>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("Share seed required.");
        if (data.SchemaVersion != 1 || data.Options is null || data.Selections is null || data.Requests is null || data.Decisions is null || data.OptionEvents is null ||
            data.Options.Count is < 1 or > 20 || data.Options.Count(x => x.IsDefault && x.IsActive) != 1 || data.Options.Any(x => x.Id == Guid.Empty || x.AmountRials <= 0 || x.Version != 1 || x.IsDefault && !x.IsActive) ||
            data.Options.Select(x => x.Id).Distinct().Count() != data.Options.Count || data.Options.Select(x => x.AmountRials).Distinct().Count() != data.Options.Count ||
            data.Requests.Count + data.Decisions.Count + data.OptionEvents.Count != 0 || data.Selections.GroupBy(x => x.MemberId).Any(x => x.Count() > 1)) throw new InvalidDataException("Invalid initial share contract.");
        foreach (var selection in data.Selections)
        {
            var member = members.Members.SingleOrDefault(x => x.Id == selection.MemberId);
            if (member is null || member.InitialShareRials != selection.AmountRials || selection.Id == Guid.Empty || selection.OccurredAtUtc.Offset != TimeSpan.Zero ||
                !data.Options.Any(x => x.Id == selection.OptionId && x.AmountRials == selection.AmountRials)) throw new InvalidDataException("Invalid initial share selection.");
        }
        if (members.Members.Any(x => x.InitialShareRials.HasValue && data.Selections.All(s => s.MemberId != x.Id))) throw new InvalidDataException("Missing initial selection.");
        return data;
    }
    public static CourseShareData Clone(CourseShareData template) => JsonSerializer.Deserialize<CourseShareData>(JsonSerializer.Serialize(template, Options), Options)!;
}
