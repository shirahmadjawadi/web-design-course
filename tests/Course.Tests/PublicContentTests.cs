using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UniversityLoanFund.Application.Content;
using UniversityLoanFund.Domain.Content;
using UniversityLoanFund.Infrastructure.Content;
using UniversityLoanFund.Web.Localization;

namespace Course.Tests;

public sealed class PublicContentTests
{
    private static JsonPublicContentStore Seed() => JsonPublicContentStore.Load(
        Path.Combine(AppContext.BaseDirectory, "Data", "public-content.json"));

    [Fact]
    public async Task DraftCannotBeReadByListingOrDirectIdentifier()
    {
        var store = Seed();
        var service = new FundContentService(store);
        var draft = Assert.Single(store.News, x => x.Status == FundNewsStatus.Draft);
        Assert.Null(await service.PublishedNewsAsync(draft.Id));
        var page = await service.PublishedNewsAsync(1, 50);
        Assert.DoesNotContain(page.Items, x => x.Id == draft.Id);
        Assert.Equal(5, page.TotalCount);
    }

    [Theory]
    [InlineData(-5, 1, 3)]
    [InlineData(int.MaxValue, 2, 2)]
    public async Task PagingBoundsDoNotSkipOrExposeDrafts(int requested, int expected, int count)
    {
        var result = await new FundContentService(Seed()).PublishedNewsAsync(requested, 3);
        Assert.Equal(expected, result.Page);
        Assert.Equal(count, result.Items.Count);
        Assert.All(result.Items, x => Assert.Equal(FundNewsStatus.Published, x.Status));
    }

    [Fact]
    public async Task SearchFindsBodyTextAndKeepsTotalBeforePaging()
    {
        var service = new FundContentService(Seed());
        var result = await service.PublishedNewsAsync(1, 1, "  پیش‌نویس منتشرنشده  ");
        Assert.Empty(result.Items);
        var body = await service.PublishedNewsAsync(1, 3, "اصلاحیه");
        Assert.Single(body.Items);
        Assert.Contains("حفظ سابقه", body.Items[0].Title, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() => service.PublishedNewsAsync(1, 3, new string('a', 201)));
    }

    [Fact]
    public async Task CurrentDocumentDownloadDoesNotExposeHistoricalVersion()
    {
        var store = Seed();
        var service = new FundContentService(store);
        Assert.Equal(2, (await service.CurrentDocumentsAsync()).Count);
        var previous = Assert.Single(store.Documents, x => !x.IsCurrent);
        Assert.Null(store.Download(previous.Id));
        var current = await service.DownloadCurrentAsync(OfficialDocumentKind.FundCharter);
        Assert.NotNull(current);
        Assert.Equal("application/pdf", current.ContentType);
        Assert.True(current.Content.AsSpan(0, 5).SequenceEqual("%PDF-"u8));
        current.Content[0] = 0;
        Assert.Equal((byte)'%', (await service.DownloadCurrentAsync(OfficialDocumentKind.FundCharter))!.Content[0]);
    }

    [Theory]
    [InlineData("../../secrets")]
    [InlineData("sample-charter.pdf")]
    [InlineData("FundCharter/previous")]
    public async Task DownloadAcceptsDocumentKindsOnly(string kind) =>
        Assert.Null(await new FundContentService(Seed()).DownloadCurrentAsync(kind));

    [Fact]
    public void AmbiguousCurrentDocumentsAreRejectedBeforeHosting()
    {
        var doc = new DocumentSeed(Guid.NewGuid(), OfficialDocumentKind.FundCharter, "sample.pdf",
            Encoding.ASCII.GetBytes("%PDF-test"), DateTimeOffset.UtcNow, true);
        Assert.Throws<InvalidDataException>(() => new JsonPublicContentStore(new(1, [], [doc, doc with { Id = Guid.NewGuid() }])));
    }

    [Theory]
    [InlineData("../document.pdf")]
    [InlineData("folder\\document.pdf")]
    [InlineData("document.html")]
    public void UnsafeDocumentNamesAreRejected(string fileName)
    {
        var doc = new DocumentSeed(Guid.NewGuid(), OfficialDocumentKind.FundCharter, fileName,
            Encoding.ASCII.GetBytes("%PDF-test"), DateTimeOffset.UtcNow, true);
        Assert.Throws<InvalidDataException>(() => new JsonPublicContentStore(new(1, [], [doc])));
    }

    [Fact]
    public void SchemaVersionAndUnknownOrMissingFieldsAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => new JsonPublicContentStore(new(2, [], [])));
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"schemaVersion\":1,\"news\":[],\"documents\":[],\"unknown\":true}");
            Assert.Throws<System.Text.Json.JsonException>(() => JsonPublicContentStore.Load(path));
            File.WriteAllText(path, "{\"schemaVersion\":1,\"news\":[]}");
            Assert.Throws<System.Text.Json.JsonException>(() => JsonPublicContentStore.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DateStorageRemainsGregorianWhilePresentationIsSolarHijri() =>
        Assert.Equal("1405/01/01", PersianDateFormatter.Format(new DateOnly(2026, 3, 21)));

    [Fact]
    public async Task NewsMarkupIsEncodedByTheReusedRazorPage()
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var item = new NewsView(id, "Sample", "<script>alert(1)</script>", FundNewsStatus.Published,
            now, now, now, [], false);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(options => options.ResourcesPath = "Resources");
        services.AddSingleton<IPublicContentStore>(new JsonPublicContentStore(new(1, [item], [])));
        services.AddScoped<FundContentService>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<UniversityLoanFund.Web.Components.Pages.NewsDetail>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Id"] = id }));
            return result.ToHtmlString();
        });
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
    }
}
