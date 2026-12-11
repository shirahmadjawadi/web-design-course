using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Contributions;
using UniversityLoanFund.Domain.Contributions;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Domain.Shares;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Infrastructure.Contributions;
using UniversityLoanFund.Infrastructure.Members;
using UniversityLoanFund.Infrastructure.Shares;

namespace Course.Tests;

public sealed class CourseContributionTests
{
    private static (CourseAccountService Accounts, CourseContributionService Service, CourseContributionData Data, CourseShareData Shares, Clock Time) World()
    {
        var seed=JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/accounts.json"));
        var members=JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/members.json"),seed);
        var shares=JsonCourseShareData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/shares.json"),members);
        var data=JsonCourseContributionData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/contributions.json"));
        var clock=new Clock();var accounts=new CourseAccountService(new JsonCourseAccountStore(seed),clock);
        return(accounts,new(data,shares,members,accounts,clock),data,shares,clock);
    }
    private static void Ready(CourseAccountService accounts,string name)
    {
        Assert.Equal(AccountResult.Saved,accounts.Login(name,name));
        Assert.Equal(AccountResult.Saved,accounts.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved,accounts.ChangePassword(name,"contribution-test","contribution-test"));
    }
    [Fact]
    public void ProcessingDayRequiresFinancialRoleAndDuePeriod()
    {
        var (accounts,service,data,_,time)=World();
        Assert.Null(service.Prepare().BatchId);Assert.False(service.SetProcessingDay(5).Saved);
        Ready(accounts,"admin.demo");Assert.False(service.SetProcessingDay(5).Saved);
        accounts.Logout();Ready(accounts,"finance.demo");
        Assert.False(service.SetProcessingDay(30).Saved);Assert.True(service.SetProcessingDay(10).Saved);
        Assert.Single(data.SettingChanges);
        time.Now=new(2025,12,20,12,0,0,TimeSpan.Zero);
        Assert.Null(service.Prepare().BatchId);Assert.Empty(data.Batches);
    }
    [Fact]
    public void FinalizationRequiresEveryDecisionAndConfirmationAndPreservesHistory()
    {
        var (accounts,service,data,_,_)=World();Ready(accounts,"finance.demo");
        var review=service.Prepare();Assert.NotNull(review.BatchId);Assert.Empty(data.Finalizations);
        var first=review.Items[0];var states=review.Items.ToDictionary(x=>x.Id,_=>true);
        Assert.False(service.FinalizeBatch(review.BatchId!.Value,states,false).Saved);
        Assert.False(service.FinalizeBatch(review.BatchId.Value,new Dictionary<Guid,bool>{{first.Id,true}},true).Saved);
        Assert.True(service.FinalizeBatch(review.BatchId.Value,states,true).Saved);
        var saved=Assert.Single(data.Finalizations);
        Assert.False(service.FinalizeBatch(review.BatchId.Value,states,true).Saved);
        var next=service.Prepare();Assert.NotEqual(review.Period,next.Period);
        Assert.Contains(saved,data.Finalizations);Assert.Equal(40_000_000L,Assert.Single(service.History()).PaidRials);
    }
    [Fact]
    public void LateReceiptIsSingleAppendAndOwnHistoryIsFiltered()
    {
        var (accounts,service,data,_,_)=World();Ready(accounts,"finance.demo");
        var review=service.Prepare();var unpaid=review.Items.Single(x=>x.MemberId.ToString().EndsWith("0004",StringComparison.Ordinal));
        Assert.True(service.FinalizeBatch(review.BatchId!.Value,review.Items.ToDictionary(x=>x.Id,x=>x.Id!=unpaid.Id),true).Saved);
        var original=Assert.Single(data.Finalizations);
        Assert.False(service.ReceiveLate(unpaid.Id,unpaid.AmountRials+1).Saved);
        Assert.True(service.ReceiveLate(unpaid.Id,unpaid.AmountRials).Saved);
        Assert.False(service.ReceiveLate(unpaid.Id,unpaid.AmountRials).Saved);
        Assert.Single(data.LatePayments);Assert.False(original.Decisions.Single(x=>x.ItemId==unpaid.Id).Paid);
        accounts.Logout();Ready(accounts,"member.one");
        Assert.Equal(20_000_000L,service.OwnReceivedRials);Assert.Single(service.OwnHistory(1).Items);
        Assert.Equal("LatePaid",service.OwnHistory(1).Items[0].Status);
        Assert.False(service.ReceiveLate(unpaid.Id,unpaid.AmountRials).Saved);Assert.Empty(service.Unpaid(null,1).Items);
    }
    [Fact]
    public void NewParticipantRefreshesDraftWithoutRewritingExistingSnapshot()
    {
        var (accounts,service,data,shares,_)=World();Ready(accounts,"finance.demo");
        var review=service.Prepare();var snapshot=data.Items[0];
        shares.Selections.Add(shares.Selections[0] with {Id=Guid.NewGuid(),MemberId=Guid.Parse("40000000-0000-0000-0000-000000000005")});
        Assert.False(service.FinalizeBatch(review.BatchId!.Value,review.Items.ToDictionary(x=>x.Id,_=>false),true).Saved);
        Assert.Empty(data.Finalizations);Assert.Contains(snapshot,data.Items);
        var refreshed=service.Prepare();Assert.Equal(3,refreshed.Items.Count);
        Assert.True(service.FinalizeBatch(refreshed.BatchId!.Value,refreshed.Items.ToDictionary(x=>x.Id,_=>false),true).Saved);
        Assert.Equal(0L,Assert.Single(service.History()).PaidRials);
    }
    private sealed class Clock:TimeProvider
    {
        public DateTimeOffset Now {get;set;}=new(2026,12,11,12,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }
}
