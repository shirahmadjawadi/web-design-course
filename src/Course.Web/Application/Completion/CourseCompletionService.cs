using System.Globalization;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Loans;
using UniversityLoanFund.Application.Members;
using UniversityLoanFund.Application.Shares;
using UniversityLoanFund.Domain.Completion;
using UniversityLoanFund.Domain.Contributions;
using UniversityLoanFund.Domain.Loans;
using UniversityLoanFund.Domain.Members;

namespace UniversityLoanFund.Application.Completion;

public sealed record CashEntry(Guid Id,long AmountRials,string Reason,DateTimeOffset RecordedAtUtc);
public sealed record FundCashPosition(CashEntry? Opening,IReadOnlyList<CashEntry> OpeningHistory,long? CashRials);
public sealed record ManualBalanceEmployeeRow(Guid EmployeeId,string PersonnelCode,string FirstName,string LastName,long TotalBalanceRials,long AvailableBalanceRials,bool IsFrozen);
public sealed record ManualBalanceEmployeePage(IReadOnlyList<ManualBalanceEmployeeRow> Items,int TotalCount);
public sealed record FinancialActivityRow(Guid Id,string Kind,Guid MemberId,long AmountRials,string Employee,string Actor,string Details,DateTimeOffset AtUtc,bool CanReverse);
public sealed record FinancialActivityPage(IReadOnlyList<FinancialActivityRow> Items,int Page,bool HasNext);
public sealed record MonthlyReportRow(string Category,string Employee,string Reason,long PlannedRials,long CollectedRials){public string State=>CollectedRials>0?"Collected":"Scheduled";}
public sealed record MonthlyReport(int Year,int Month,long PlannedTotal,long CollectedTotal,long Contributions,long Loans,IReadOnlyList<MonthlyReportRow> Rows){public long Purchases=>0;}

public sealed class CourseCompletionService(CourseDemoData data,CourseMemberData members,CourseContributionData contributions,CourseLoanData loans,CourseAccountService accounts,CourseLoanService loanService,TimeProvider time,ICourseWorkbookExport exporter)
{
    public bool CanReadFinance=>accounts.IsFundAdmin||accounts.IsFinancialAdmin||accounts.IsSuperAdmin;
    public bool CanWriteFinance=>accounts.IsFinancialAdmin;
    public (int Year,int Month) CurrentPeriod{get{var calendar=new PersianCalendar();var date=loanService.Today.ToDateTime(TimeOnly.MinValue);return(calendar.GetYear(date),calendar.GetMonth(date));}}
    public byte[] ExportActivity()=>!CanReadFinance?[]:exporter.Create(["زمان UTC","نوع","عضو","مبلغ ریال","عامل","شرح"],AllActivity().Select(x=>new[]{x.AtUtc.ToString("O"),x.Kind,x.Employee,x.AmountRials.ToString(CultureInfo.InvariantCulture),x.Actor,x.Details}));
    public byte[] ExportReport(int year,int month)=>Report(year,month) is {} report?exporter.Create(["بخش","عضو","شرح","برنامه ریال","وصول ریال"],report.Rows.Select(x=>new[]{x.Category,x.Employee,x.Reason,x.PlannedRials.ToString(CultureInfo.InvariantCulture),x.CollectedRials.ToString(CultureInfo.InvariantCulture)})):[];
    public FundCashPosition? Cash()
    {
        if(!CanReadFinance)return null;var entries=data.CashOpenings.Select(x=>new CashEntry(x.Id,x.AmountRials,x.Reason,x.OccurredAtUtc)).Reverse().ToArray();
        long? amount=entries.Length==0?null:checked(entries[0].AmountRials+contributions.Items.Sum(x=>CashContribution(x))-loans.Disbursements.Where(x=>x.RequestId.HasValue).Sum(x=>x.PrincipalRials)+loans.Receipts.Where(x=>!CourseFinance.Reversed(data,"Installment",x.Id)).Sum(x=>x.AmountRials));
        return new(entries.FirstOrDefault(),entries,amount);
    }
    private long CashContribution(UniversityLoanFund.Domain.Contributions.CourseContributionItem item)=>contributions.Finalizations.Any(f=>f.Decisions.Any(d=>d.ItemId==item.Id&&d.Paid))&&!CourseFinance.Reversed(data,"Contribution",item.Id)?item.AmountRials:contributions.LatePayments.Any(p=>p.ItemId==item.Id&&!CourseFinance.Reversed(data,"LateContribution",p.Id))?item.AmountRials:0;
    public ShareResult SetCashOpening(Guid? expected,long amount,string reason)
    {
        if(!accounts.IsFundAdmin)return Failed("ثبت مبنای نقدی فقط برای مدیر صندوق مجاز است.");
        if(data.CashOpenings.LastOrDefault()?.Id!=expected||amount<0||!Reason(reason))return Failed("نسخه، مبلغ صحیح نامنفی یا دلیل معتبر نیست.");
        data.CashOpenings.Add(new(Guid.NewGuid(),amount,reason.Trim(),accounts.Current!.Id,time.GetUtcNow()));return new(true,"مبنای جدید با حفظ مبنای قبلی ثبت شد.");
    }
    public ManualBalanceEmployeePage Employees(string? search,int page)
    {
        if(!CanWriteFinance)return new([],0);var query=(search??"").Trim();var all=members.Members.Where(x=>query.Length==0||$"{x.FirstName} {x.LastName} {x.PersonnelCode}".Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
        return new(all.Skip((Math.Max(1,page)-1)*5).Take(5).Select(x=>{var balance=CourseFinance.Balance(members,contributions,x.Id,data);var frozen=ActiveLoan(x.Id);return new ManualBalanceEmployeeRow(x.Id,x.PersonnelCode,x.FirstName,x.LastName,balance,frozen?0:balance,frozen);}).ToArray(),all.Length);
    }
    public ShareResult Adjust(Guid memberId,string direction,string amountText,string reason,bool confirmed)
    {
        if(!CanWriteFinance||!confirmed||members.Members.All(x=>x.Id!=memberId))return Failed("نقش مدیر مالی، عضو معتبر و تأیید لازم است.");
        var parsed=CourseMemberRules.ParseMonthlyShare(amountText);if(!parsed.IsValid||!long.TryParse(parsed.Value,out var amount)||!Reason(reason)||direction is not ("Credit" or "Debit"))return Failed("مبلغ صحیح مثبت و دلیل معتبر لازم است.");
        var balance=CourseFinance.Balance(members,contributions,memberId,data);if(direction=="Debit"&&(ActiveLoan(memberId)||amount>balance))return Failed("کاهش مانده هنگام وام فعال یا بیش از موجودی مجاز نیست.");
        try{_=checked(balance+(direction=="Credit"?amount:-amount));}catch(OverflowException){return Failed("جمع مبلغ از محدوده خارج است.");}
        data.Adjustments.Add(new(Guid.NewGuid(),memberId,direction,amount,reason.Trim(),accounts.Current!.Id,time.GetUtcNow()));Notice(memberId,"تعدیل موجودی",reason,"employee/balance-adjustments");return new(true,"تعدیل با حفظ سابقه ثبت شد؛ رفع خطا با رکورد جبرانی انجام می‌شود.");
    }
    public ShareResult Reverse(string kind,Guid target,string reason,bool confirmed)
    {
        if(!CanWriteFinance||!confirmed||!Reason(reason)||CourseFinance.Reversed(data,kind,target))return Failed("نقش، تأیید، دلیل یا رکورد قابل اصلاح معتبر نیست.");
        Guid? member=null;Guid? loanId=null;
        if(kind=="Contribution")member=contributions.Items.SingleOrDefault(x=>x.Id==target&&contributions.Finalizations.Any(f=>f.Decisions.Any(d=>d.ItemId==x.Id&&d.Paid)))?.MemberId;
        if(kind=="LateContribution"){var late=contributions.LatePayments.SingleOrDefault(x=>x.Id==target);member=late is null?null:contributions.Items.Single(x=>x.Id==late.ItemId).MemberId;}
        if(kind=="Installment"){var receipt=loans.Receipts.SingleOrDefault(x=>x.Id==target);loanId=receipt is null?null:loans.Installments.Single(x=>x.Id==receipt.InstallmentId).LoanId;member=loanId is null?null:loans.Disbursements.Single(x=>x.Id==loanId).MemberId;}
        if(member is null)return Failed("رکورد اصلی قابل اصلاح پیدا نشد.");
        if(loanId.HasValue&&loans.Lifecycle.LastOrDefault(x=>x.LoanId==loanId)?.Kind=="Settled"&&(loans.Requests.Any(x=>x.MemberId==member&&!loans.Disbursements.Any(l=>l.RequestId==x.Id)&&!loans.Events.Any(e=>e.RequestId==x.Id&&e.Kind is "Rejected" or "Withdrawn" or "CancellationAccepted"))||loans.Disbursements.Any(x=>x.MemberId==member&&x.Id!=loanId&&x.OccurredAtUtc>loans.Disbursements.Single(l=>l.Id==loanId).OccurredAtUtc)))return Failed("وابستگی مالی بعدی مانع بازگشایی تسویه است.");
        data.Reversals.Add(new(Guid.NewGuid(),kind,target,reason.Trim(),accounts.Current!.Id,time.GetUtcNow()));
        if(loanId.HasValue&&loans.Lifecycle.Last(x=>x.LoanId==loanId).Kind=="Settled")loans.Lifecycle.Add(new(Guid.NewGuid(),loanId.Value,member.Value,"Disbursed",loans.Policy.WaitingMonths,time.GetUtcNow()));
        Notice(member.Value,"اصلاح پرداخت",reason,"employee/corrections");return new(true,"اصلاحیه افزوده شد؛ اصل پرداخت حذف نشد.");
    }
    public FinancialActivityPage Activity(int page,Guid? ownMember=null,bool correctionsOnly=false,bool adjustmentsOnly=false)
    {
        if(!CanReadFinance&&!(accounts.HasLinkedEmployee&&ownMember==accounts.Current!.EmployeeId))return new([],1,false);
        var rows=AllActivity().Where(x=>!ownMember.HasValue||x.MemberId==ownMember).Where(x=>!correctionsOnly||x.Kind=="Correction").Where(x=>!adjustmentsOnly||x.Kind is "Credit" or "Debit").OrderByDescending(x=>x.AtUtc).ToArray();var current=Math.Max(1,page);return new(rows.Skip((current-1)*10).Take(10).ToArray(),current,current*10<rows.Length);
    }
    private IEnumerable<FinancialActivityRow> AllActivity()
    {
        string Name(Guid id)=>members.Members.SingleOrDefault(x=>x.Id==id) is {} m?$"{m.PersonnelCode} — {m.FirstName} {m.LastName}":"صندوق";
        foreach(var item in contributions.Items.Where(x=>contributions.Finalizations.Any(f=>f.Decisions.Any(d=>d.ItemId==x.Id&&d.Paid))))yield return new(item.Id,"Contribution",item.MemberId,item.AmountRials,Name(item.MemberId),"مدیر مالی","سهم پرداخت‌شده",contributions.Finalizations.Single(f=>f.BatchId==item.BatchId).OccurredAtUtc,!CourseFinance.Reversed(data,"Contribution",item.Id));
        foreach(var late in contributions.LatePayments){var item=contributions.Items.Single(x=>x.Id==late.ItemId);yield return new(late.Id,"LateContribution",item.MemberId,item.AmountRials,Name(item.MemberId),"مدیر مالی","وصول دیرهنگام سهم",late.OccurredAtUtc,!CourseFinance.Reversed(data,"LateContribution",late.Id));}
        foreach(var receipt in loans.Receipts){var loan=loans.Disbursements.Single(x=>x.Id==loans.Installments.Single(i=>i.Id==receipt.InstallmentId).LoanId);yield return new(receipt.Id,"Installment",loan.MemberId,receipt.AmountRials,Name(loan.MemberId),"مدیر مالی","وصول قسط",receipt.OccurredAtUtc,!CourseFinance.Reversed(data,"Installment",receipt.Id));}
        foreach(var loan in loans.Disbursements)yield return new(loan.Id,loan.RequestId.HasValue?"Disbursement":"LegacyOpening",loan.MemberId,loan.PrincipalRials,Name(loan.MemberId),"مدیر نمونه",loan.Reference,loan.OccurredAtUtc,false);
        foreach(var adjustment in data.Adjustments)yield return new(adjustment.Id,adjustment.Direction,adjustment.MemberId,adjustment.AmountRials,Name(adjustment.MemberId),"مدیر مالی",adjustment.Reason,adjustment.OccurredAtUtc,false);
        foreach(var reversal in data.Reversals){var member=ResolveMember(reversal.Kind,reversal.TargetId);yield return new(reversal.Id,"Correction",member,0,Name(member),"مدیر مالی",reversal.Reason,reversal.OccurredAtUtc,false);}
    }
    private Guid ResolveMember(string kind,Guid id)=>kind switch{"Contribution"=>contributions.Items.Single(x=>x.Id==id).MemberId,"LateContribution"=>contributions.Items.Single(x=>x.Id==contributions.LatePayments.Single(p=>p.Id==id).ItemId).MemberId,"Installment"=>loans.Disbursements.Single(x=>x.Id==loans.Installments.Single(i=>i.Id==loans.Receipts.Single(p=>p.Id==id).InstallmentId).LoanId).MemberId,_=>Guid.Empty};
    public MonthlyReport? Report(int year,int month)
    {
        if(!CanReadFinance||year is <1300 or >9997||month is <1 or >12)return null;var calendar=new PersianCalendar();bool InMonth(DateOnly date)=>calendar.GetYear(date.ToDateTime(TimeOnly.MinValue))==year&&calendar.GetMonth(date.ToDateTime(TimeOnly.MinValue))==month;
        var rows=new List<MonthlyReportRow>();
        foreach(var item in contributions.Items.Where(x=>{var batch=contributions.Batches.Single(b=>b.Id==x.BatchId);return batch.PersianYear==year&&batch.PersianMonth==month;})){var m=members.Members.Single(x=>x.Id==item.MemberId);rows.Add(new("سهم",$"{m.FirstName} {m.LastName}","سهم ماه",item.AmountRials,CashContribution(item)));}
        foreach(var item in loans.Installments.Where(x=>InMonth(x.DueDate))){var effective=loanService.EffectiveInstallments(item.LoanId).Single(x=>x.Id==item.Id);var loan=loans.Disbursements.Single(x=>x.Id==item.LoanId);var m=members.Members.Single(x=>x.Id==loan.MemberId);rows.Add(new("وام",$"{m.FirstName} {m.LastName}",$"قسط {item.Sequence}",effective.AmountRials,loanService.IsPaid(item.Id)?effective.AmountRials:0));}
        return new(year,month,rows.Sum(x=>x.PlannedRials),rows.Sum(x=>x.CollectedRials),rows.Where(x=>x.Category=="سهم").Sum(x=>x.PlannedRials),rows.Where(x=>x.Category=="وام").Sum(x=>x.PlannedRials),rows);
    }
    public IReadOnlyList<CourseNotice> OwnNotices=>!accounts.HasLinkedEmployee?[]:data.Notices.Where(x=>x.MemberId==accounts.Current!.EmployeeId).OrderByDescending(x=>x.OccurredAtUtc).ToArray();
    public bool Read(Guid id)=>data.NoticeReads.Any(x=>x.NoticeId==id&&x.ActorId==accounts.Current?.Id);
    public void MarkRead(Guid id){if(OwnNotices.Any(x=>x.Id==id)&&!Read(id)){data.NoticeReads.Add(new(id,accounts.Current!.Id,time.GetUtcNow()));accounts.RefreshDisplay();}}
    public void Notice(Guid member,string title,string body,string path){data.Notices.Add(new(Guid.NewGuid(),member,title,body,path,time.GetUtcNow()));accounts.RefreshDisplay();}
    public long OwnBalance=>accounts.HasLinkedEmployee?CourseFinance.Balance(members,contributions,accounts.Current!.EmployeeId!.Value,data):0;
    public bool ActiveLoan(Guid id)=>loans.Lifecycle.Where(x=>x.MemberId==id).GroupBy(x=>x.LoanId).Any(g=>g.Last().Kind=="Disbursed");
    private static bool Reason(string reason)=>!string.IsNullOrWhiteSpace(reason)&&reason.Trim().Length<=1000;
    private static ShareResult Failed(string message)=>new(false,message);
}
