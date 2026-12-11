using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Domain.Content;

namespace UniversityLoanFund.Application.Content;

public sealed record ContentActor(string Id,bool CanManage);
public enum ContentCommandResult{Saved,Replay,Conflict,Invalid,Forbidden}
public sealed record ContentCommandOutcome(ContentCommandResult Result,Guid? Id=null);
public static class FundContentRules{public const int TitleMaxLength=200;public const int BodyMaxLength=10000;public const int MaximumNewsImageBytes=2*1024*1024;public const int MaximumFileBytes=10*1024*1024;}

public sealed class CourseContentAdministration(ICourseManagedContent content,CourseAccountService accounts,TimeProvider time)
{
    private ICourseManagedContent Store=>content;
    private readonly Dictionary<Guid,ContentCommandOutcome> commands=[];
    public Task<BoundedPage<NewsView>> ManageNewsAsync(ContentActor actor,string? search,string? status,int page,int size)
    {
        var all=accounts.IsFundAdmin?Store.News.Where(x=>(string.IsNullOrEmpty(status)||x.Status==status)&&(string.IsNullOrWhiteSpace(search)||x.Title.Contains(search,StringComparison.OrdinalIgnoreCase))).OrderByDescending(x=>x.CreatedAtUtc).ToArray():[];
        return Task.FromResult(new BoundedPage<NewsView>(all.Skip((Math.Max(1,page)-1)*size).Take(size).ToArray(),page,size,all.Length));
    }
    public Task<NewsView?> ManageNewsAsync(ContentActor actor,Guid id)=>Task.FromResult(accounts.IsFundAdmin?Store.News.SingleOrDefault(x=>x.Id==id):null);
    public Task<ContentCommandOutcome> CreateNewsAsync(ContentActor actor,string title,string body,Guid? commandId,string? name,string? mime,byte[]? image)
    {
        if(!accounts.IsFundAdmin)return Task.FromResult(new ContentCommandOutcome(ContentCommandResult.Forbidden));
        if(!ValidText(title,body)||!ValidImage(image,mime)||Store.News.Count>=1000)return Task.FromResult(new ContentCommandOutcome(ContentCommandResult.Invalid));
        var id=Guid.NewGuid();var now=time.GetUtcNow();Store.ReplaceNews(new(id,title.Trim(),body.Trim(),FundNewsStatus.Draft,now,now,null,Guid.NewGuid().ToByteArray(),image is not null));
        if(image is not null)Store.SetImage(id,image,mime!);return Task.FromResult(new ContentCommandOutcome(ContentCommandResult.Saved,id));
    }
    public Task<ContentCommandResult> UpdateNewsAsync(ContentActor actor,Guid id,string title,string body,byte[] version,Guid? commandId,string? name,string? mime,byte[]? image)
    {
        var old=Store.News.SingleOrDefault(x=>x.Id==id);
        if(!accounts.IsFundAdmin)return Task.FromResult(ContentCommandResult.Forbidden);
        if(old is null||!old.RowVersion.SequenceEqual(version))return Task.FromResult(ContentCommandResult.Conflict);
        if(!ValidText(title,body)||!ValidImage(image,mime))return Task.FromResult(ContentCommandResult.Invalid);
        Store.ReplaceNews(old with{Title=title.Trim(),Body=body.Trim(),LastModifiedAtUtc=time.GetUtcNow(),RowVersion=Guid.NewGuid().ToByteArray(),HasCoverImage=image is not null||old.HasCoverImage});
        if(image is not null)Store.SetImage(id,image,mime!);return Task.FromResult(ContentCommandResult.Saved);
    }
    public Task<ContentCommandResult> SetPublishedAsync(ContentActor actor,Guid id,bool published,byte[] version)
    {
        var old=Store.News.SingleOrDefault(x=>x.Id==id);if(!accounts.IsFundAdmin)return Task.FromResult(ContentCommandResult.Forbidden);
        if(old is null||!old.RowVersion.SequenceEqual(version))return Task.FromResult(ContentCommandResult.Conflict);
        var now=time.GetUtcNow();Store.ReplaceNews(old with{Status=published?FundNewsStatus.Published:FundNewsStatus.Draft,PublishedAtUtc=published?now:null,LastModifiedAtUtc=now,RowVersion=Guid.NewGuid().ToByteArray()});return Task.FromResult(ContentCommandResult.Saved);
    }
    public Task<ContentCommandResult> RemoveNewsImageAsync(ContentActor actor,Guid id,byte[] version)
    {
        var old=Store.News.SingleOrDefault(x=>x.Id==id);if(!accounts.IsFundAdmin)return Task.FromResult(ContentCommandResult.Forbidden);
        if(old is null||!old.RowVersion.SequenceEqual(version))return Task.FromResult(ContentCommandResult.Conflict);
        Store.SetImage(id,null,"");Store.ReplaceNews(old with{HasCoverImage=false,LastModifiedAtUtc=time.GetUtcNow(),RowVersion=Guid.NewGuid().ToByteArray()});return Task.FromResult(ContentCommandResult.Saved);
    }
    public Task<BoundedPage<DocumentVersionView>> DocumentHistoryAsync(ContentActor actor,string kind,int page,int size)
    {
        var all=accounts.IsFundAdmin?Store.Documents.Where(x=>x.Kind==kind).OrderByDescending(x=>x.UploadedAtUtc).ToArray():[];
        return Task.FromResult(new BoundedPage<DocumentVersionView>(all.Skip((Math.Max(1,page)-1)*size).Take(size).ToArray(),page,size,all.Length));
    }
    public Task<ContentCommandOutcome> UploadDocumentAsync(ContentActor actor,Guid commandId,string kind,string name,string mime,byte[] bytes)
    {
        if(!accounts.IsFundAdmin)return Task.FromResult(new ContentCommandOutcome(ContentCommandResult.Forbidden));
        if(commands.TryGetValue(commandId,out var previous))return Task.FromResult(previous with{Result=ContentCommandResult.Replay});
        if(kind is not (OfficialDocumentKind.FundCharter or OfficialDocumentKind.FundRegulations)||!name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)||name.Length>255||bytes.Length is <5 or >FundContentRules.MaximumFileBytes||!bytes.AsSpan().StartsWith("%PDF-"u8))return Task.FromResult(new ContentCommandOutcome(ContentCommandResult.Invalid));
        var id=Guid.NewGuid();Store.PublishDocument(new(id,kind,Path.GetFileName(name),bytes.ToArray(),time.GetUtcNow(),true));var result=new ContentCommandOutcome(ContentCommandResult.Saved,id);commands[commandId]=result;return Task.FromResult(result);
    }
    public Task<ContentCommandResult> PromoteDocumentAsync(ContentActor actor,Guid id,Guid commandId)
    {
        if(!accounts.IsFundAdmin)return Task.FromResult(ContentCommandResult.Forbidden);
        var old=Store.DocumentSeed(id);if(old is null)return Task.FromResult(ContentCommandResult.Invalid);
        Store.PromoteDocument(id);return Task.FromResult(ContentCommandResult.Saved);
    }
    public string DocumentUrl(Guid id)=>accounts.IsFundAdmin&&Store.DocumentSeed(id) is {} document?"data:application/pdf;base64,"+Convert.ToBase64String(document.Content):"";
    private static bool ValidText(string title,string body)=>!string.IsNullOrWhiteSpace(title)&&title.Trim().Length<=200&&!string.IsNullOrWhiteSpace(body)&&body.Trim().Length<=10000;
    private static bool ValidImage(byte[]? bytes,string? mime)=>bytes is null||bytes.Length is >12 and <=FundContentRules.MaximumNewsImageBytes&&(mime=="image/png"&&bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})||mime=="image/jpeg"&&bytes[0]==255&&bytes[1]==216&&bytes[2]==255||mime=="image/webp"&&bytes.AsSpan(0,4).SequenceEqual("RIFF"u8)&&bytes.AsSpan(8,4).SequenceEqual("WEBP"u8));
}
