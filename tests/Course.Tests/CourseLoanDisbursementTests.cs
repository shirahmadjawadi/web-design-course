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

public sealed class CourseLoanDisbursementTests
{
    private static (CourseAccountService Accounts, CourseLoanService Service, CourseLoanData Data, CourseMemberData Members) World()
    {
        var seed=JsonCourseAccountStore.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/accounts.json"));
        var members=JsonCourseMemberData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/members.json"),seed);
        var contributions=JsonCourseContributionData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/contributions.json"));
        var data=JsonCourseLoanData.LoadSeed(Path.Combine(AppContext.BaseDirectory,"Data/loans.json"));
        var clock=TimeProvider.System;var accounts=new CourseAccountService(new JsonCourseAccountStore(seed),clock);
        var id=members.Members[0].Id;var actor=Guid.Parse("30000000-0000-0000-0000-000000000002");var proposal=Guid.NewGuid();
        members.MembershipEvidence.Add(new(Guid.NewGuid(),id,actor,"MembershipDateRecorded",new DateOnly(2020,1,1),"سند نمونه",clock.GetUtcNow()));
        members.OpeningProposals.Add(new(proposal,id,40_000_000,actor,clock.GetUtcNow()));members.OpeningDecisions.Add(new(Guid.NewGuid(),proposal,actor,true,"",clock.GetUtcNow()));
        return(accounts,new(data,members,contributions,accounts,clock),data,members);
    }
    private static void Login(CourseAccountService accounts,string name)
    {
        Assert.Equal(AccountResult.Saved,accounts.Login(name,name));Assert.Equal(AccountResult.Saved,accounts.AcceptDocuments(true));Assert.Equal(AccountResult.Saved,accounts.ChangePassword(name,"disbursement-test","disbursement-test"));
    }
    private static Guid Request(CourseAccountService accounts,CourseLoanService service)
    {
        Login(accounts,"member.one");var result=service.Submit("20000001","");Assert.True(result.Saved);accounts.Logout();return result.RequestId!.Value;
    }
    [Fact]
    public void ReviewRequiresRoleConfirmationReasonAndCurrentState()
    {
        var(accounts,loans,data,_)=World();var id=Request(accounts,loans);Login(accounts,"finance.demo");
        Assert.False(loans.Review(id,"Approve",null,"",true).Saved);
        accounts.Logout();Login(accounts,"fund.demo");
        Assert.False(loans.Review(id,"Approve",null,"",false).Saved);Assert.False(loans.Review(id,"Reject",null,"",true).Saved);
        Assert.True(loans.Review(id,"Reject",null,"دلیل نمونه",true).Saved);Assert.False(loans.Review(id,"Approve",null,"",true).Saved);
        Assert.Single(data.Events);Assert.Empty(data.Disbursements);Assert.Equal("Rejected",loans.Detail(id)!.Status);
    }
    [Fact]
    public void PendingCancellationBlocksPaymentAndAcceptingItPreservesEvidence()
    {
        var(accounts,loans,data,_)=World();var id=Request(accounts,loans);Login(accounts,"fund.demo");
        Assert.True(loans.Review(id,"Approve",null,"",true).Saved);var approvedEvent=Assert.Single(data.Events).Id;
        accounts.Logout();Assert.Equal(AccountResult.Saved,accounts.Login("member.one","disbursement-test"));
        Assert.False(loans.Cancel(id,"").Saved);Assert.True(loans.Cancel(id,"لغو نمونه").Saved);
        accounts.Logout();Login(accounts,"finance.demo");Assert.Empty(loans.AwaitingDisbursement(null,1).Items);
        Assert.False(loans.Disburse(id,approvedEvent,5,CourseLoanRules.FirstDueDate(loans.Today,5),"",true).Saved);
        accounts.Logout();Assert.Equal(AccountResult.Saved,accounts.Login("fund.demo","disbursement-test"));
        var cancellation=data.Events.Last().Id;
        Assert.False(loans.Review(id,"RejectCancellation",cancellation,"",true).Saved);
        Assert.True(loans.Review(id,"AcceptCancellation",cancellation,"",true).Saved);
        Assert.Equal("Cancelled",loans.Detail(id)!.Status);Assert.Equal(3,data.Events.Count);Assert.Empty(data.Disbursements);
    }
    [Fact]
    public void RejectedCancellationReturnsToApprovedAndDisbursementIsSingleImmutableAction()
    {
        var(accounts,loans,data,members)=World();var id=Request(accounts,loans);Login(accounts,"fund.demo");
        Assert.True(loans.Review(id,"Approve",null,"",true).Saved);Assert.Empty(data.Installments);
        accounts.Logout();Assert.Equal(AccountResult.Saved,accounts.Login("member.one","disbursement-test"));Assert.True(loans.Cancel(id,"تقاضای نمونه").Saved);
        accounts.Logout();Assert.Equal(AccountResult.Saved,accounts.Login("fund.demo","disbursement-test"));
        Assert.True(loans.Review(id,"RejectCancellation",data.Events.Last().Id,"دلیل نمونه",true).Saved);
        Assert.Equal("Approved",loans.Detail(id)!.Status);
        accounts.Logout();Login(accounts,"finance.demo");var candidate=Assert.Single(loans.AwaitingDisbursement(null,1).Items);
        var expected=candidate.Detail.Events[^1].Id;
        Assert.False(loans.Disburse(id,expected,candidate.ProcessingDay,candidate.FirstDueDate,"",false).Saved);
        Assert.False(loans.Disburse(id,expected,29,candidate.FirstDueDate,"",true).Saved);
        Assert.True(loans.Disburse(id,expected,candidate.ProcessingDay,candidate.FirstDueDate,"demo-reference",true).Saved);
        Assert.False(loans.Disburse(id,expected,candidate.ProcessingDay,candidate.FirstDueDate,"demo-reference",true).Saved);
        var loan=Assert.Single(data.Disbursements);Assert.Equal(20_000_001L,data.Installments.Sum(x=>x.AmountRials));
        Assert.Equal(loan.InstallmentCount,data.Installments.Count);Assert.Equal(candidate.FirstDueDate,data.Installments[0].DueDate);Assert.Single(data.Lifecycle);
        accounts.Logout();Assert.Equal(AccountResult.Saved,accounts.Login("member.one","disbursement-test"));
        Assert.Equal(40_000_000L,loans.OperationalLoan(loan.Id,true)!.FrozenRials);Assert.Equal(0L,loans.OperationalLoan(loan.Id,true)!.AvailableRials);Assert.False(loans.Eligibility.CanRequest);
        var proposal=Guid.NewGuid();members.OpeningProposals.Add(new(proposal,loan.MemberId,1,Guid.NewGuid(),DateTimeOffset.UtcNow));members.OpeningDecisions.Add(new(Guid.NewGuid(),proposal,Guid.NewGuid(),true,"",DateTimeOffset.UtcNow));
        Assert.Equal(40_000_001L,loans.OperationalLoan(loan.Id,true)!.FrozenRials);
        accounts.Logout();Login(accounts,"member.two");Assert.Null(loans.OperationalLoan(loan.Id,true));Assert.Empty(loans.PaidLoans(true));
    }
    [Fact]
    public void FirstDueDateAndMonthlyScheduleFollowSolarCalendarAtProcessingBoundary()
    {
        var calendar=new PersianCalendar();var before=DateOnly.FromDateTime(calendar.ToDateTime(1404,12,5,0,0,0,0));var after=before.AddDays(1);
        Assert.Equal(before,CourseLoanRules.FirstDueDate(before,5));
        var next=DateOnly.FromDateTime(calendar.ToDateTime(1405,1,5,0,0,0,0));Assert.Equal(next,CourseLoanRules.FirstDueDate(after,5));
        var rows=CourseLoanRules.GenerateSchedule(Guid.NewGuid(),10_000_001,12,after,5);
        Assert.Equal(12,rows.Count);Assert.Equal(10_000_001L,rows.Sum(x=>x.AmountRials));
        Assert.All(rows,x=>Assert.Equal(5,calendar.GetDayOfMonth(x.DueDate.ToDateTime(TimeOnly.MinValue))));
        for(var index=1;index<rows.Count;index++)Assert.Equal(DateOnly.FromDateTime(calendar.AddMonths(rows[index-1].DueDate.ToDateTime(TimeOnly.MinValue),1)),rows[index].DueDate);
    }
}
