using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniversityLoanFund.Application.Content;
using UniversityLoanFund.Domain.Content;

namespace UniversityLoanFund.Infrastructure.Content;

public sealed record PublicContentSeed(int SchemaVersion, IReadOnlyList<NewsView> News, IReadOnlyList<DocumentSeed> Documents, IReadOnlyList<CourseNewsImage>? Images = null);
public sealed record CourseNewsImage(Guid NewsId,byte[] Content,string Mime);

public sealed class JsonPublicContentStore : ICourseManagedContent
{
    private static readonly JsonSerializerOptions LoadOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };
    private PublicContentSeed seed;
    private readonly Dictionary<Guid,(byte[] Content,string Mime)> images=[];
    public IReadOnlyList<NewsView> News => seed.News.ToArray();
    public IReadOnlyList<DocumentVersionView> Documents => seed.Documents.Select(x => new DocumentVersionView(x.Id, x.Kind, x.FileName,
        x.Content.LongLength, Convert.ToHexString(SHA256.HashData(x.Content)), "نمونه", x.UploadedAtUtc, x.IsCurrent)).ToArray();

    public JsonPublicContentStore(PublicContentSeed data)
    {
        Validate(data);
        // Isolate the loaded data from callers retaining the seed's mutable arrays.
        seed = JsonSerializer.Deserialize<PublicContentSeed>(JsonSerializer.Serialize(data))!;
    }

    public static JsonPublicContentStore Load(string fileName)
    {
        var data = JsonSerializer.Deserialize<PublicContentSeed>(File.ReadAllText(fileName), LoadOptions)
            ?? throw new InvalidDataException("Public content seed is missing.");
        return new(data);
    }

    public DocumentDownload? Download(Guid versionId)
    {
        var doc = seed.Documents.SingleOrDefault(x => x.Id == versionId && x.IsCurrent);
        return doc is null ? null : new(doc.Content.ToArray(), "application/pdf", doc.FileName);
    }
    public void ReplaceNews(NewsView item)
    {
        var news=seed.News.ToList();var index=news.FindIndex(x=>x.Id==item.Id);if(index<0)news.Add(item);else news[index]=item;
        seed=new PublicContentSeed(seed.SchemaVersion,news,seed.Documents);
    }
    public void PublishDocument(DocumentSeed item)
    {
        var documents=seed.Documents.Select(x=>x.Kind==item.Kind?x with{IsCurrent=false}:x).Append(item).ToArray();
        seed=new PublicContentSeed(seed.SchemaVersion,seed.News,documents);
    }
    public DocumentSeed? DocumentSeed(Guid id)=>seed.Documents.SingleOrDefault(x=>x.Id==id);
    public void PromoteDocument(Guid id){var old=DocumentSeed(id);if(old is not null)seed=new(seed.SchemaVersion,seed.News,seed.Documents.Select(x=>x with{IsCurrent=x.Kind==old.Kind?x.Id==id:x.IsCurrent}).ToArray());}
    public void SetImage(Guid id,byte[]? content,string mime){if(content is null)images.Remove(id);else images[id]=(content.ToArray(),mime);}
    public (byte[] Content,string Mime)? PublishedImage(Guid id)=>News.Any(x=>x.Id==id&&x.Status==FundNewsStatus.Published)&&images.TryGetValue(id,out var value)?(value.Content.ToArray(),value.Mime):null;

    private static void Validate(PublicContentSeed data)
    {
        if (data.SchemaVersion != 1 || data.Images is { Count: > 0 } || data.News is null || data.Documents is null ||
            data.News.Count > 1000 || data.Documents.Count > 1000)
            throw new InvalidDataException("Unsupported public content seed.");
        var ids = data.News.Select(x => x.Id).Concat(data.Documents.Select(x => x.Id)).ToArray();
        if (ids.Any(x => x == Guid.Empty) || ids.Distinct().Count() != ids.Length)
            throw new InvalidDataException("Seed identifiers must be unique.");
        foreach (var item in data.News)
        {
            if (string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 200 ||
                string.IsNullOrWhiteSpace(item.Body) || item.Body.Length > 10000 || item.HasCoverImage ||
                item.Status is not FundNewsStatus.Draft and not FundNewsStatus.Published ||
                item.CreatedAtUtc.Offset != TimeSpan.Zero || item.LastModifiedAtUtc.Offset != TimeSpan.Zero ||
                item.LastModifiedAtUtc < item.CreatedAtUtc || item.RowVersion is null ||
                (item.Status == FundNewsStatus.Published && (item.PublishedAtUtc is null ||
                    item.PublishedAtUtc.Value.Offset != TimeSpan.Zero || item.PublishedAtUtc < item.CreatedAtUtc)) ||
                (item.Status == FundNewsStatus.Draft && item.PublishedAtUtc is not null))
                throw new InvalidDataException("Invalid news seed.");
        }
        foreach (var item in data.Documents)
        {
            if (item.Kind is not OfficialDocumentKind.FundCharter and not OfficialDocumentKind.FundRegulations ||
                string.IsNullOrWhiteSpace(item.FileName) || item.FileName.Length > 255 ||
                item.FileName.IndexOfAny(['/', '\\']) >= 0 || item.FileName.Any(char.IsControl) ||
                !item.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
                item.Content is null || item.Content.Length < 5 || item.Content.Length > 10 * 1024 * 1024 ||
                !item.Content.AsSpan(0, 5).SequenceEqual("%PDF-"u8) || item.UploadedAtUtc.Offset != TimeSpan.Zero)
                throw new InvalidDataException("Invalid document seed.");
        }
        if (data.Documents.Where(x => x.IsCurrent).GroupBy(x => x.Kind).Any(x => x.Count() > 1))
            throw new InvalidDataException("Only one current document per kind is allowed.");
    }
}
