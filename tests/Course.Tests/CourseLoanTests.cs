using System.Globalization;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Loans;
using UniversityLoanFund.Domain.Loans;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Infrastructure.Contributions;
using UniversityLoanFund.Infrastructure.Loans;
using UniversityLoanFund.Infrastructure.Members;

namespace Course.Tests;

public sealed class CourseLoanTests
{
    private static (CourseAccountService Accounts, CourseLoanService Service, CourseLoanData Data, CourseMemberData Members, Clock Time) World()
    {
        var seed=JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/accounts.json"));
        var members=JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/members.json"),seed);
        var contributions=JsonCourseContributionData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/contributions.json"));
        var data=JsonCourseLoanData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/loans.json"));
        var clock=new Clock();var accounts=new CourseAccountService(new JsonCourseAccountStore(seed),clock);
        var id=members.Members[0].Id;var actor=Guid.Parse("30000000-0000-0000-0000-000000000002");var proposal=Guid.NewGuid();
        members.MembershipEvidence.Add(new(Guid.NewGuid(),id,actor,"MembershipDateRecorded",new DateOnly(2020,1,1),"سند نمونه",clock.Now));
        members.OpeningProposals.Add(new(proposal,id,40_000_000,actor,clock.Now));
        members.OpeningDecisions.Add(new(Guid.NewGuid(),proposal,actor,true,"",clock.Now));
        return(accounts,new(data,members,contributions,accounts,clock),data,members,clock);
    }
    private static void Ready(CourseAccountService accounts,string name)
    {
        Assert.Equal(AccountResult.Saved,accounts.Login(name,name));Assert.Equal(AccountResult.Saved,accounts.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved,accounts.ChangePassword(name,"loan-test-only","loan-test-only"));
    }
    [Theory]
    [InlineData(20_000_000L,100_000_000L,22)]
    [InlineData(50_000_000L,100_000_000L,18)]
    [InlineData(100_000_000L,100_000_000L,12)]
    public void FormulaAndSplitPreserveExactRials(long amount,long ceiling,int expected)
    {
        var count=CourseLoanRules.CalculateInstallmentCount(amount,ceiling);Assert.Equal(expected,count);
        var split=CourseLoanRules.SplitAmounts(amount+1,count);
        Assert.Equal(amount+1,split.RegularAmountRials*(count-1)+split.FinalAmountRials);
    }
    [Fact]
    public void PreviewClearsInvalidInputAndSubmissionRechecksLimitsAndBlocksDuplicates()
    {
        var(accounts,loans,data,_,_)=World();Assert.False(loans.Submit("10000000","").Saved);Ready(accounts,"member.one");
        Assert.Equal(120_000_000L,loans.Eligibility.CeilingRials);Assert.NotNull(loans.Preview("20000001"));
        foreach(var value in new[]{"","text","1.5","9999999","120000001"})Assert.Null(loans.Preview(value));
        data.Policy=data.Policy with {MaximumRials=15_000_000};Assert.False(loans.Submit("20000001","").Saved);
        var result=loans.Submit("10000000","درخواست نمونه");Assert.True(result.Saved);
        Assert.Equal(15_000_000L,Assert.Single(data.Requests).CeilingRials);
        Assert.False(loans.Submit("10000000","").Saved);Assert.Null(loans.Preview("10000000"));
    }
    [Fact]
    public void OwnershipWithdrawalAndConversationPreserveEvidence()
    {
        var(accounts,loans,data,_,_)=World();Ready(accounts,"member.one");var request=loans.Submit("20000000","");var id=request.RequestId!.Value;
        Assert.True(loans.PostMessage(id,"پیام نمونه").Saved);
        accounts.Logout();Ready(accounts,"member.two");Assert.Null(loans.Detail(id));Assert.Empty(loans.List(null,null,1).Items);
        Assert.False(loans.Cancel(id,"").Saved);Assert.False(loans.PostMessage(id,"پیام").Saved);
        accounts.Logout();Ready(accounts,"fund.demo");Assert.True(loans.PostMessage(id,"پاسخ نمونه").Saved);Assert.False(loans.Cancel(id,"").Saved);
        accounts.Logout();Assert.Equal(AccountResult.Saved,accounts.Login("member.one","loan-test-only"));
        Assert.True(loans.Cancel(id,"").Saved);Assert.False(loans.Cancel(id,"").Saved);Assert.False(loans.PostMessage(id,"بسته").Saved);
        Assert.Single(data.Requests);Assert.Single(data.Events);Assert.Equal(2,data.Messages.Count);Assert.True(loans.Eligibility.CanRequest);
    }
    [Fact]
    public void MembershipExemptionDoesNotBypassActiveLoanOrSettlementWait()
    {
        var(accounts,loans,data,members,time)=World();Ready(accounts,"member.one");var id=members.Members[0].Id;
        members.MembershipEvidence.Clear();Assert.False(loans.Eligibility.CanRequest);
        members.MembershipEvidence.Add(new(Guid.NewGuid(),id,accounts.Current!.Id,"MembershipDateRecorded",loans.Today,"نمونه",time.Now));
        Assert.False(loans.Eligibility.CanRequest);Assert.NotNull(loans.Eligibility.EligibleOn);
        members.MembershipEvidence.Add(new(Guid.NewGuid(),id,accounts.Current.Id,"TenureExemptionGranted",null,"نمونه",time.Now));
        Assert.True(loans.Eligibility.CanRequest);var loanId=Guid.NewGuid();
        data.Lifecycle.Add(new(Guid.NewGuid(),loanId,id,"Disbursed",1,time.Now));Assert.False(loans.Eligibility.CanRequest);
        data.Lifecycle.Add(new(Guid.NewGuid(),loanId,id,"Settled",1,time.Now));Assert.False(loans.Eligibility.CanRequest);
        var eligible=loans.Eligibility.EligibleOn!.Value;time.Now=new(eligible.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);time.Now=time.Now.AddHours(12);
        Assert.True(loans.Eligibility.CanRequest);
    }
    [Fact]
    public void PolicyUsesRolesVersionsAndKeepsSubmittedSnapshots()
    {
        var(accounts,loans,data,_,_)=World();Ready(accounts,"member.one");var result=loans.Submit("20000000","");var snapshot=Assert.Single(data.Requests);
        Assert.False(loans.SavePolicy(1,"700000000",3,6,1).Saved);
        accounts.Logout();Ready(accounts,"fund.demo");Assert.False(loans.SavePolicy(1,"700000000",11,6,1).Saved);
        Assert.True(loans.SavePolicy(1,"500000000",2,3,2).Saved);Assert.False(loans.SavePolicy(1,"600000000",2,3,2).Saved);
        Assert.Single(data.PolicyChanges);Assert.Equal(snapshot,Assert.Single(data.Requests));Assert.NotNull(loans.Detail(result.RequestId!.Value));
        var calendar=new PersianCalendar();var eventDate=DateOnly.FromDateTime(calendar.ToDateTime(1404,12,20,0,0,0,0));
        Assert.Equal(DateOnly.FromDateTime(calendar.ToDateTime(1405,2,1,0,0,0,0)),CourseLoanRules.AfterCompleteMonths(eventDate,1));
    }
    private sealed class Clock:TimeProvider{public DateTimeOffset Now{get;set;}=new(2026,12,11,12,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>Now;}
}
