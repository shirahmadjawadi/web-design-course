using UniversityLoanFund.Domain.Content;

namespace UniversityLoanFund.Application.Content;

// Retains the existing public content service boundary with a JSON-only read port.
public sealed class FundContentService(IPublicContentStore store)
{
    public Task<BoundedPage<NewsView>> PublishedNewsAsync(int page, int pageSize, string? search = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (search?.Length > 200) throw new ArgumentException("Search is too long.", nameof(search));
        var query = (search ?? "").Trim();
        var all = store.News.Where(x => x.Status == FundNewsStatus.Published)
            .Where(x => query.Length == 0 || x.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.Body.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.PublishedAtUtc).ThenBy(x => x.Id).ToArray();
        var size = Math.Clamp(pageSize, 1, 50);
        var current = Math.Clamp(page, 1, Math.Max(1, (all.Length + size - 1) / size));
        return Task.FromResult(new BoundedPage<NewsView>(all.Skip((current - 1) * size).Take(size).ToArray(), current, size, all.Length));
    }

    public Task<NewsView?> PublishedNewsAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(store.News.SingleOrDefault(x => x.Id == id && x.Status == FundNewsStatus.Published));
    }

    public Task<IReadOnlyList<DocumentVersionView>> CurrentDocumentsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<DocumentVersionView>>(store.Documents.Where(x => x.IsCurrent).ToArray());
    }

    public Task<DocumentDownload?> DownloadCurrentAsync(string kind, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (kind is not OfficialDocumentKind.FundCharter and not OfficialDocumentKind.FundRegulations)
            return Task.FromResult<DocumentDownload?>(null);
        var current = store.Documents.SingleOrDefault(x => x.Kind == kind && x.IsCurrent);
        return Task.FromResult(current is null ? null : store.Download(current.Id));
    }
}
