using System.Globalization;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Completion;
using UniversityLoanFund.Application.Content;
using UniversityLoanFund.Application.Loans;
using UniversityLoanFund.Domain.Completion;
using UniversityLoanFund.Domain.Contributions;
using UniversityLoanFund.Domain.Loans;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Infrastructure.Completion;
using UniversityLoanFund.Infrastructure.Content;
using UniversityLoanFund.Infrastructure.Contributions;
using UniversityLoanFund.Infrastructure.Loans;
using UniversityLoanFund.Infrastructure.Members;

namespace Course.Tests;

public sealed class CourseCompletionTests
{
    private sealed record World(CourseAccountService Accounts,CourseLoanService Loans,CourseCompletionService Finance,CourseLoanData LoanData,CourseMemberData Members,CourseDemoData Demo,CourseContributionData Contributions);
    private static string FileName(string name)=>Path.Combine(AppContext.BaseDirectory,"Data",name+".json");
    private static World Create()
    {
        var seed=JsonCourseAccountStore.LoadSeed(FileName("accounts"));
        var members=JsonCourseMemberData.LoadSeed(FileName("members"),seed);
        var contributions=JsonCourseContributionData.LoadSeed(FileName("contributions"));
        var data=JsonCourseLoanData.LoadSeed(FileName("loans"));var demo=JsonCourseDemoData.LoadSeed(FileName("completion"));
        var accounts=new CourseAccountService(new JsonCourseAccountStore(seed),TimeProvider.System,demo,data);
        var loans=new CourseLoanService(data,members,contributions,accounts,TimeProvider.System,demo);
        return new(accounts,loans,new(demo,members,contributions,data,accounts,loans,TimeProvider.System,new CourseWorkbookExport()),data,members,demo,contributions);
    }
    private static void Login(CourseAccountService accounts,string name)
    {
        accounts.Logout();var result=accounts.Login(name,name);
        if(result!=AccountResult.Saved){Assert.Equal(AccountResult.Saved,accounts.Login(name,"completion-test"));return;}
        Assert.Equal(AccountResult.Saved,accounts.AcceptDocuments(true));Assert.Equal(AccountResult.Saved,accounts.ChangePassword(name,"completion-test","completion-test"));
    }
    [Fact]
    public void LegacySettlementCorrectionAndReplacementPreserveEvidenceAndCash()
    {
        var w=Create();Login(w.Accounts,"fund.demo");var member=w.Members.Members[0].Id;
        Assert.True(w.Finance.SetCashOpening(null,200,"مبنای نمونه").Saved);
        var calendar=new PersianCalendar();var date=w.Loans.Today.ToDateTime(TimeOnly.MinValue);var due=DateOnly.FromDateTime(calendar.ToDateTime(calendar.GetYear(date),calendar.GetMonth(date),1,0,0,0,0));
        Assert.True(w.Loans.ImportLegacy(member,200,2,100,due.AddDays(-40),due,[100],"سابقهٔ نمونه",null,true).Saved);
        var loan=Assert.Single(w.LoanData.Disbursements);var installment=Assert.Single(w.LoanData.Installments);
        Assert.False(w.Loans.ReviseLegacy(loan.Id,0,new Dictionary<Guid,long>{{installment.Id,99}},"اصلاح نمونه").Saved);
        Assert.True(w.Loans.ReviseLegacy(loan.Id,0,new Dictionary<Guid,long>{{installment.Id,100}},"تأیید مانده").Saved);
        Login(w.Accounts,"finance.demo");Assert.Equal(200L,w.Finance.Cash()!.CashRials);
        w.LoanData.Reviews.Add(new(Guid.NewGuid(),calendar.GetYear(date),calendar.GetMonth(date),[new(installment.Id,100,false)],w.Accounts.Current!.Id,DateTimeOffset.UtcNow));
        Assert.True(w.Loans.ReceiveInstallment(installment.Id,100,true).Saved);var original=Assert.Single(w.LoanData.Receipts);
        Assert.Equal("Settled",w.LoanData.Lifecycle.Last().Kind);Assert.Equal(0,w.Loans.RemainingPrincipal(loan.Id));Assert.Equal(300L,w.Finance.Cash()!.CashRials);
        Assert.True(w.Finance.Reverse("Installment",original.Id,"اصلاح وصول نمونه",true).Saved);
        Assert.False(w.Finance.Reverse("Installment",original.Id,"تکراری",true).Saved);Assert.Equal("Disbursed",w.LoanData.Lifecycle.Last().Kind);
        Assert.Equal(100,w.Loans.RemainingPrincipal(loan.Id));Assert.Equal(200L,w.Finance.Cash()!.CashRials);
        Assert.True(w.Loans.ReceiveInstallment(installment.Id,100,true).Saved);Assert.Equal(2,w.LoanData.Receipts.Count);Assert.Contains(original,w.LoanData.Receipts);Assert.Equal("Settled",w.LoanData.Lifecycle.Last().Kind);
        Assert.Single(w.LoanData.Installments);Assert.Single(w.LoanData.Revisions);Assert.Equal(300L,w.Finance.Cash()!.CashRials);
        Login(w.Accounts,"member.one");Assert.NotEmpty(w.Finance.OwnNotices);var notice=w.Finance.OwnNotices[0];w.Finance.MarkRead(notice.Id);w.Finance.MarkRead(notice.Id);Assert.Single(w.Demo.NoticeReads);Assert.False(w.Finance.Reverse("Installment",original.Id,"نامجاز",true).Saved);
    }
    [Fact]
    public void AdjustmentsRequireFinanceAndNeverCreateCashReceipts()
    {
        var w=Create();var member=w.Members.Members[0].Id;Login(w.Accounts,"fund.demo");Assert.True(w.Finance.SetCashOpening(null,500,"مبنای نمونه").Saved);
        Assert.False(w.Finance.Adjust(member,"Credit","100","دلیل",true).Saved);Login(w.Accounts,"finance.demo");
        var before=w.Finance.Employees(null,1).Items.Single(x=>x.EmployeeId==member).TotalBalanceRials;
        Assert.True(w.Finance.Adjust(member,"Credit","100","افزایش نمونه",true).Saved);Assert.False(w.Finance.Adjust(member,"Debit",(before+101).ToString(CultureInfo.InvariantCulture),"بیش از مانده",true).Saved);
        Assert.True(w.Finance.Adjust(member,"Debit","100","رکورد جبرانی",true).Saved);Assert.Equal(2,w.Demo.Adjustments.Count);Assert.Equal(500L,w.Finance.Cash()!.CashRials);
        Assert.Equal(before,w.Finance.Employees(null,1).Items.Single(x=>x.EmployeeId==member).TotalBalanceRials);
        Assert.True(w.Finance.ExportReport(1405,1).AsSpan(0,2).SequenceEqual("PK"u8));Assert.False(w.Accounts.Access("/admin/documents").Allowed);Assert.True(w.Accounts.Access("/financial-admin/installments").Allowed);
    }
    [Fact]
    public async Task PublishedDocumentVersionsAreAccessibleOnlyThroughCurrentPublicPointer()
    {
        var w=Create();var store=JsonPublicContentStore.Load(FileName("public-content"));var service=new CourseContentAdministration(store,w.Accounts,TimeProvider.System);var actor=new ContentActor("synthetic",true);var bytes=store.Download(store.Documents.First(x=>x.IsCurrent).Id)!.Content;
        Assert.Equal(ContentCommandResult.Forbidden,(await service.UploadDocumentAsync(actor,Guid.NewGuid(),"FundCharter","sample.pdf","application/pdf",bytes)).Result);
        Login(w.Accounts,"fund.demo");var old=store.Documents.Single(x=>x.Kind=="FundCharter"&&x.IsCurrent).Id;
        var result=await service.UploadDocumentAsync(actor,Guid.NewGuid(),"FundCharter","sample.pdf","application/pdf",bytes);Assert.Equal(ContentCommandResult.Saved,result.Result);Assert.Null(store.Download(old));Assert.NotNull(store.Download(result.Id!.Value));
        Assert.Equal(ContentCommandResult.Saved,await service.PromoteDocumentAsync(actor,old,Guid.NewGuid()));Assert.NotNull(store.Download(old));Assert.Null(store.Download(result.Id.Value));Assert.NotNull(store.DocumentSeed(result.Id.Value));
    }
}
