using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using UniversityLoanFund.Application.Content;
using UniversityLoanFund.Infrastructure.Content;
using UniversityLoanFund.Web.Components;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Application.Members;
using UniversityLoanFund.Infrastructure.Members;
using UniversityLoanFund.Application.Shares;
using UniversityLoanFund.Infrastructure.Shares;
using UniversityLoanFund.Application.Contributions;
using UniversityLoanFund.Infrastructure.Contributions;
using UniversityLoanFund.Application.Loans;
using UniversityLoanFund.Infrastructure.Loans;
using UniversityLoanFund.Application.Completion;
using UniversityLoanFund.Infrastructure.Completion;

var builder = WebApplication.CreateBuilder(args);
// This course composition deliberately ignores machine/deployment configuration.
builder.Configuration.Sources.Clear();
builder.WebHost.UseStaticWebAssets();
builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(5296));
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Services.AddDataProtection().SetApplicationName("LoanFund.Course.PublicDemo");
builder.Services.Configure<KeyManagementOptions>(options => options.XmlRepository = new CourseKeyRepository());
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddSingleton<IPublicContentStore>(_ => JsonPublicContentStore.Load(
    Path.Combine(AppContext.BaseDirectory, "Data", "public-content.json")));
builder.Services.AddScoped<FundContentService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data", "accounts.json")));
builder.Services.AddScoped<ICourseAccountStore, JsonCourseAccountStore>();
builder.Services.AddScoped<CourseAccountService>();
builder.Services.AddSingleton(provider => new MemberSeed(JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data", "members.json"), provider.GetRequiredService<UniversityLoanFund.Domain.Accounts.CourseAccountData>())));
builder.Services.AddScoped(provider => JsonCourseMemberData.Clone(provider.GetRequiredService<MemberSeed>().Data));
builder.Services.AddScoped<CourseMemberService>();
builder.Services.AddSingleton(provider => new ShareSeed(JsonCourseShareData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data", "shares.json"), provider.GetRequiredService<MemberSeed>().Data)));
builder.Services.AddScoped(provider => JsonCourseShareData.Clone(provider.GetRequiredService<ShareSeed>().Data));
builder.Services.AddScoped<CourseShareService>();
builder.Services.AddSingleton(provider => new ContributionSeed(JsonCourseContributionData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data", "contributions.json"))));
builder.Services.AddScoped(provider => JsonCourseContributionData.Clone(provider.GetRequiredService<ContributionSeed>().Data));
builder.Services.AddScoped<CourseContributionService>();
builder.Services.AddSingleton(provider => new LoanSeed(JsonCourseLoanData.LoadSeed(Path.Combine(AppContext.BaseDirectory, "Data", "loans.json"))));
builder.Services.AddScoped(provider => JsonCourseLoanData.Clone(provider.GetRequiredService<LoanSeed>().Data));
builder.Services.AddScoped<CourseLoanService>();
builder.Services.AddSingleton(provider=>new CompletionSeed(JsonCourseDemoData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data","completion.json"))));
builder.Services.AddScoped(provider=>JsonCourseDemoData.Clone(provider.GetRequiredService<CompletionSeed>().Data));
builder.Services.AddScoped<CourseCompletionService>();
builder.Services.AddSingleton<ICourseWorkbookExport,CourseWorkbookExport>();
builder.Services.AddScoped<CourseContentAdministration>();
builder.Services.AddSingleton<ICourseManagedContent>(provider=>(ICourseManagedContent)provider.GetRequiredService<IPublicContentStore>());
builder.Services.AddSingleton<ICourseMemberWorkbook, CourseMemberWorkbook>();
builder.Services.AddAntiforgery(options => options.Cookie.Name = ".LoanFund.Course.Antiforgery");

var app = builder.Build();
_ = app.Services.GetRequiredService<IPublicContentStore>();
_ = app.Services.GetRequiredService<UniversityLoanFund.Domain.Accounts.CourseAccountData>();
_ = app.Services.GetRequiredService<MemberSeed>();
_ = app.Services.GetRequiredService<ShareSeed>();
_ = app.Services.GetRequiredService<ContributionSeed>();
_ = app.Services.GetRequiredService<LoanSeed>();
_ = app.Services.GetRequiredService<CompletionSeed>();
app.UseExceptionHandler("/Error");
app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address) ||
        context.Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:; connect-src 'self' ws://localhost:5296 ws://127.0.0.1:5296; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
    await next(context);
});
var culture = CultureInfo.GetCultureInfo("fa");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new(culture), SupportedCultures = [culture], SupportedUICultures = [culture]
});
app.UseStatusCodePagesWithReExecute("/not-found");
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/documents/{kind}", async (string kind, FundContentService service, CancellationToken ct) =>
{
    var file = await service.DownloadCurrentAsync(kind, ct);
    return file is null ? Results.NotFound() : Results.File(file.Content, file.ContentType, file.FileName);
});
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapGet("/news/{id:guid}/cover",(Guid id,IPublicContentStore store)=>((JsonPublicContentStore)store).PublishedImage(id) is {} image?Results.File(image.Content,image.Mime):Results.NotFound());
app.Run();

public partial class Program;
internal sealed record MemberSeed(UniversityLoanFund.Domain.Members.CourseMemberData Data);
internal sealed record ShareSeed(UniversityLoanFund.Domain.Shares.CourseShareData Data);
internal sealed record ContributionSeed(UniversityLoanFund.Domain.Contributions.CourseContributionData Data);
internal sealed record LoanSeed(UniversityLoanFund.Domain.Loans.CourseLoanData Data);
internal sealed record CompletionSeed(UniversityLoanFund.Domain.Completion.CourseDemoData Data);
