using System.Text.Json;
using System.Text.Json.Serialization;
using UniversityLoanFund.Domain.Completion;

namespace UniversityLoanFund.Infrastructure.Completion;
public static class JsonCourseDemoData
{
    private static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    public static CourseDemoData LoadSeed(string path)
    {
        var data=JsonSerializer.Deserialize<CourseDemoData>(File.ReadAllText(path),Options)??throw new InvalidDataException("Completion seed required.");
        if(data.SchemaVersion!=1||data.Adjustments is null||data.Reversals is null||data.CashOpenings is null||data.Notices is null||data.NoticeReads is null||data.Adjustments.Count+data.Reversals.Count+data.CashOpenings.Count+data.Notices.Count+data.NoticeReads.Count!=0)throw new InvalidDataException("Invalid initial completion seed.");return data;
    }
    public static CourseDemoData Clone(CourseDemoData data)=>JsonSerializer.Deserialize<CourseDemoData>(JsonSerializer.Serialize(data,Options),Options)!;
}
