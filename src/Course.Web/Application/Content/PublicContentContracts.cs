namespace UniversityLoanFund.Application.Content;

public sealed record NewsView(Guid Id, string Title, string Body, string Status, DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastModifiedAtUtc, DateTimeOffset? PublishedAtUtc, byte[] RowVersion, bool HasCoverImage);
public sealed record DocumentVersionView(Guid Id, string Kind, string FileName, long ByteLength, string Sha256,
    string UploaderLabel, DateTimeOffset UploadedAtUtc, bool IsCurrent);
public sealed record DocumentDownload(byte[] Content, string ContentType, string FileName);
public sealed record BoundedPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
public interface IPublicContentStore
{
    IReadOnlyList<NewsView> News { get; }
    IReadOnlyList<DocumentVersionView> Documents { get; }
    DocumentDownload? Download(Guid versionId);
}
public sealed record DocumentSeed(Guid Id,string Kind,string FileName,byte[] Content,DateTimeOffset UploadedAtUtc,bool IsCurrent);
public interface ICourseManagedContent : IPublicContentStore
{
    void ReplaceNews(NewsView item);
    void PublishDocument(DocumentSeed item);
    DocumentSeed? DocumentSeed(Guid id);
    void PromoteDocument(Guid id);
    void SetImage(Guid id,byte[]? content,string mime);
}
