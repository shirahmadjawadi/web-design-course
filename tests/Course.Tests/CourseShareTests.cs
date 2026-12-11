using System.Globalization;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Shares;
using UniversityLoanFund.Domain.Accounts;
using UniversityLoanFund.Domain.Shares;
using UniversityLoanFund.Infrastructure.Accounts;
using UniversityLoanFund.Infrastructure.Members;
using UniversityLoanFund.Infrastructure.Shares;

namespace Course.Tests;

public sealed class CourseShareTests
{
    private static (CourseAccountService Accounts, CourseShareService Shares, CourseShareData Data, Clock Time) World()
    {
        var seed=JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/accounts.json"));
        var members=JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/members.json"),seed);
        var data=JsonCourseShareData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/shares.json"),members);
        var time=new Clock(); var accounts=new CourseAccountService(new JsonCourseAccountStore(seed),time);
        return (accounts,new(data,members,accounts,time),data,time);
    }
    private static void Ready(CourseAccountService accounts,string userName)
    {
        Assert.Equal(AccountResult.Saved,accounts.Login(userName,userName));
        Assert.Equal(AccountResult.Saved,accounts.AcceptDocuments(true));
        Assert.Equal(AccountResult.Saved,accounts.ChangePassword(userName,"share-test-only","share-test-only"));
    }
    [Fact]
    public void ApprovalPreservesCurrentSelectionUntilNextPersianMonthAndKeepsEvidence()
    {
        var (accounts,shares,data,time)=World(); Ready(accounts,"member.one");
        var old=shares.Own!.Current!; var option=data.Options[1];
        Assert.True(shares.RequestChange(option.Id,"نمونه").Saved);
        var request=Assert.Single(data.Requests);
        Assert.False(shares.RequestChange(data.Options[2].Id,"").Saved);
        Assert.False(shares.Review(request.Id,true,"").Saved);
        accounts.Logout(); Ready(accounts,"finance.demo");
        Assert.False(shares.Review(request.Id,false,"").Saved);
        Assert.True(shares.Review(request.Id,true,"").Saved);
        Assert.False(shares.Review(request.Id,true,"").Saved);
        Assert.Single(data.Decisions); Assert.Contains(old,data.Selections);
        accounts.Logout(); Assert.Equal(AccountResult.Saved,accounts.Login("member.one","share-test-only"));
        Assert.Equal(old,shares.Own!.Current); Assert.Equal(option.AmountRials,shares.Own.Scheduled!.AmountRials);
        Assert.False(shares.RequestChange(data.Options[2].Id,"").Saved);
        time.Now=new DateTimeOffset(shares.Own.Scheduled.EffectiveDate.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero).AddHours(12);
        Assert.Equal(option.AmountRials,shares.Own.Current!.AmountRials); Assert.Null(shares.Own.Scheduled);
    }
    [Fact]
    public void InitialChoiceAndCancellationAreOwnedAndOneTime()
    {
        var (accounts,shares,data,_)=World(); Ready(accounts,"member.two");
        Assert.Null(shares.Own!.Current);
        Assert.True(shares.SelectInitial(data.Options[0].Id).Saved);
        Assert.False(shares.SelectInitial(data.Options[1].Id).Saved);
        Assert.True(shares.RequestChange(data.Options[1].Id,"").Saved);
        var request=Assert.Single(data.Requests);
        accounts.Logout(); Ready(accounts,"member.one");
        Assert.Null(shares.State(request.MemberId)); Assert.False(shares.Cancel(request.Id).Saved);
        accounts.Logout(); Assert.Equal(AccountResult.Saved,accounts.Login("member.two","share-test-only"));
        Assert.True(shares.Cancel(request.Id).Saved); Assert.False(shares.Cancel(request.Id).Saved);
        Assert.Equal("Cancelled",Assert.Single(shares.Own!.Requests).Status);
    }
    [Fact]
    public void OptionsAndAdministratorAssignmentEnforceDefaultReferencesReasonAndStaleSelection()
    {
        var (accounts,shares,data,_)=World(); Ready(accounts,"admin.demo");
        var option=data.Options[0];
        Assert.False(shares.SaveOption(option.Id,option.Version,"1",1,true,true).Saved);
        accounts.Logout(); Ready(accounts,"fund.demo");
        Assert.False(shares.SaveOption(option.Id,option.Version,"21000000",1,true,true).Saved);
        Assert.False(shares.SaveOption(option.Id,option.Version,"20000000",1,false,false).Saved);
        var next=data.Options[1]; Assert.True(shares.SaveOption(next.Id,next.Version,"40000000",2,true,true).Saved);
        Assert.Single(data.Options,x=>x.IsDefault&&x.IsActive);
        var state=shares.State(data.Selections[0].MemberId)!;
        Assert.False(shares.Assign(state.MemberId,next.Id,state.Current!.Id,"").Saved);
        Assert.False(shares.Assign(state.MemberId,next.Id,Guid.NewGuid(),"دلیل").Saved);
        Assert.True(shares.Assign(state.MemberId,next.Id,state.Current.Id,"دلیل").Saved);
        Assert.False(shares.Assign(state.MemberId,data.Options[2].Id,state.Current.Id,"دلیل").Saved);
    }
    [Fact]
    public void CalendarHandlesSolarYearRollover()
    {
        var calendar=new PersianCalendar();
        var date=DateOnly.FromDateTime(calendar.ToDateTime(1404,12,20,0,0,0,0));
        var expected=DateOnly.FromDateTime(calendar.ToDateTime(1405,1,1,0,0,0,0));
        Assert.Equal(expected,CourseShareCalendar.FirstDayOfNextPersianMonth(date));
    }
    private sealed class Clock:TimeProvider
    {
        public DateTimeOffset Now {get;set;}=new(2026,12,11,12,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }
}
