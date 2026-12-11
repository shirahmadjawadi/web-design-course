using System.Globalization;
using UniversityLoanFund.Domain.Loans;
using UniversityLoanFund.Application.Completion;
using UniversityLoanFund.Application.Shares;

namespace UniversityLoanFund.Application.Loans;

public sealed record InstallmentRow(Guid Id,Guid LoanId,string Employee,long AmountRials,DateOnly DueDate,int SequenceNumber,bool IsPaid);
public sealed record InstallmentDraft(int Year,int Month,IReadOnlyList<InstallmentRow> Items);
public sealed record LegacyLoanPage(string EmployeeName,IReadOnlyList<LegacyLoanRow> Loans,bool HasActiveLoan,bool HasPendingRequest);
public sealed record LegacyLoanRow(Guid Id,string Status,long PrincipalRials,long OpeningRemainingRials,long RemainingRials,int RemainingCount,int Revision,IReadOnlyList<InstallmentRow> Installments,IReadOnlyList<LegacyHistory> History);
public sealed record LegacyHistory(int Number,DateTimeOffset AtUtc,string Actor,string Reason,IReadOnlyList<long> Amounts);

public sealed partial class CourseLoanService
{
    private readonly HashSet<Guid> openedReviewLoans=[];
    public bool CanImportLegacy=>accounts.CanManageMembers;
    public bool IsPaid(Guid installmentId)=>data.Receipts.Any(x=>x.InstallmentId==installmentId&&!CourseFinance.Reversed(demo,"Installment",x.Id));
    public IReadOnlyList<CourseLoanInstallment> EffectiveInstallments(Guid loanId)
    {
        var revision=data.Revisions.LastOrDefault(x=>x.LoanId==loanId);
        return data.Installments.Where(x=>x.LoanId==loanId).OrderBy(x=>x.Sequence).Select(x=>revision?.Amounts.SingleOrDefault(a=>a.InstallmentId==x.Id) is {} amount?x with{AmountRials=amount.AmountRials}:x).ToArray();
    }
    public long PaidPrincipal(Guid loanId)=>checked((data.LegacyOpenings.SingleOrDefault(x=>x.LoanId==loanId)?.OriginalPaidRials??0)+data.Receipts.Where(x=>data.Installments.Any(i=>i.Id==x.InstallmentId&&i.LoanId==loanId)&&!CourseFinance.Reversed(demo,"Installment",x.Id)).Sum(x=>x.AmountRials));
    public long RemainingPrincipal(Guid loanId)=>checked(data.Disbursements.Single(x=>x.Id==loanId).PrincipalRials-PaidPrincipal(loanId));
    public InstallmentDraft? PrepareInstallments()
    {
        if(!CanDisburse)return null;
        foreach(var batch in contributions.Batches.Where(x=>contributions.Finalizations.Any(f=>f.BatchId==x.Id)).OrderBy(x=>x.PersianYear).ThenBy(x=>x.PersianMonth))
        {
            if(data.Reviews.Any(x=>x.Year==batch.PersianYear&&x.Month==batch.PersianMonth))continue;
            var calendar=new PersianCalendar();var monthEnd=DateOnly.FromDateTime(calendar.ToDateTime(batch.PersianYear,batch.PersianMonth,calendar.GetDaysInMonth(batch.PersianYear,batch.PersianMonth),0,0,0,0));
            var rows=data.Disbursements.Where(x=>HasActiveLoan(x.MemberId)).Select(loan=>EffectiveInstallments(loan.Id).FirstOrDefault(i=>!IsPaid(i.Id)&&i.DueDate<=monthEnd&&i.DueDate<=Today)).Where(x=>x is not null).Select(x=>InstallmentView(x!)).ToArray();
            if(rows.Length==0)continue;openedReviewLoans.UnionWith(rows.Select(x=>x.LoanId));return new(batch.PersianYear,batch.PersianMonth,rows);
        }
        return null;
    }
    public ShareResult FinalizeInstallments(int year,int month,IReadOnlyDictionary<Guid,bool> states,bool confirmed)
    {
        if(!CanDisburse||!confirmed)return Failed("نقش مدیر مالی و تأیید نهایی لازم است.");
        var draft=PrepareInstallments();
        if(draft is null||draft.Year!=year||draft.Month!=month||states.Count!=draft.Items.Count||draft.Items.Any(x=>!states.ContainsKey(x.Id)))return Failed("دوره یا ردیف‌ها تغییر کرده‌اند؛ همهٔ وضعیت‌ها را بررسی کنید.");
        var now=time.GetUtcNow();var decisions=draft.Items.Select(x=>new CourseInstallmentDecision(x.Id,x.AmountRials,states[x.Id])).ToArray();
        data.Reviews.Add(new(Guid.NewGuid(),year,month,decisions,accounts.Current!.Id,now));
        foreach(var row in draft.Items.Where(x=>states[x.Id]))data.Receipts.Add(new(Guid.NewGuid(),row.Id,row.AmountRials,"Batch",accounts.Current.Id,now));
        foreach(var loanId in draft.Items.Select(x=>x.LoanId).Distinct()){openedReviewLoans.Remove(loanId);SettleIfPaid(loanId);}
        return new(true,"دورهٔ اقساط در دادهٔ نمونه ثبت شد؛ تصمیم‌های قبلی حفظ شدند.");
    }
    public IReadOnlyList<InstallmentRow> UnpaidInstallments=>!CanDisburse?[]:data.Installments.Where(x=>!IsPaid(x.Id)&&x.DueDate<=Today&&data.Reviews.Any(r=>r.Decisions.Any(d=>d.InstallmentId==x.Id))).Select(x=>InstallmentView(EffectiveInstallments(x.LoanId).Single(i=>i.Id==x.Id))).ToArray();
    public ShareResult ReceiveInstallment(Guid id,long expectedAmount,bool confirmed)
    {
        if(!CanDisburse||!confirmed)return Failed("نقش مدیر مالی و تأیید وصول لازم است.");
        var row=UnpaidInstallments.SingleOrDefault(x=>x.Id==id);
        if(row is null||row.AmountRials!=expectedAmount)return Failed("وضعیت یا مبلغ تغییر کرده است؛ فهرست را تازه کنید.");
        data.Receipts.Add(new(Guid.NewGuid(),id,row.AmountRials,"Late",accounts.Current!.Id,time.GetUtcNow()));SettleIfPaid(row.LoanId);return new(true,"وصول قسط ثبت شد؛ رکورد پرداخت‌نشده حفظ شد.");
    }
    public IReadOnlyList<CourseInstallmentReview> InstallmentHistory=>CanDisburse?data.Reviews.AsReadOnly():[];
    private void SettleIfPaid(Guid loanId)
    {
        var loan=data.Disbursements.Single(x=>x.Id==loanId);
        if(EffectiveInstallments(loanId).All(x=>IsPaid(x.Id))&&data.Lifecycle.Where(x=>x.LoanId==loanId).Last().Kind!="Settled"){data.Lifecycle.Add(new(Guid.NewGuid(),loanId,loan.MemberId,"Settled",data.Policy.WaitingMonths,time.GetUtcNow()));Notify(loan.MemberId,"تسویهٔ وام","همهٔ اقساط وام وصول شد.","employee/operational-loans");}
    }
    private InstallmentRow InstallmentView(CourseLoanInstallment row){var loan=data.Disbursements.Single(x=>x.Id==row.LoanId);var member=members.Members.Single(x=>x.Id==loan.MemberId);return new(row.Id,row.LoanId,$"{member.PersonnelCode} — {member.FirstName} {member.LastName}",row.AmountRials,row.DueDate,row.Sequence,IsPaid(row.Id));}
    public static IReadOnlyList<long> EqualAmounts(long amount,int count){if(amount<=0||count<1||count>120||amount<count)return [];var split=CourseLoanRules.SplitAmounts(amount,count);return Enumerable.Range(1,count).Select(x=>x==count?split.FinalAmountRials:split.RegularAmountRials).ToArray();}
    public LegacyLoanPage? LegacyPage(Guid memberId)
    {
        if(!CanImportLegacy||members.Members.SingleOrDefault(x=>x.Id==memberId) is not {} member)return null;
        var loans=data.Disbursements.Where(x=>x.MemberId==memberId&&data.LegacyOpenings.Any(o=>o.LoanId==x.Id)).Select(x=>new LegacyLoanRow(x.Id,data.Lifecycle.Last(l=>l.LoanId==x.Id).Kind=="Disbursed"?"Active":"Settled",x.PrincipalRials,data.LegacyOpenings.Single(o=>o.LoanId==x.Id).OpeningRemainingRials,RemainingPrincipal(x.Id),EffectiveInstallments(x.Id).Count(i=>!IsPaid(i.Id)),data.Revisions.Count(r=>r.LoanId==x.Id),EffectiveInstallments(x.Id).Select(InstallmentView).ToArray(),data.Revisions.Where(r=>r.LoanId==x.Id).Select(r=>new LegacyHistory(r.Number,r.OccurredAtUtc,"مدیر نمونه",r.Reason,r.Amounts.Select(a=>a.AmountRials).ToArray())).ToArray())).ToArray();
        return new($"{member.FirstName} {member.LastName}",loans,HasActiveLoan(memberId),data.Requests.Any(x=>x.MemberId==memberId&&Status(x.Id) is "PendingReview" or "Approved" or "CancellationRequested"));
    }
    public ShareResult ImportLegacy(Guid memberId,long principal,int originalCount,long remaining,DateOnly disbursed,DateOnly firstDue,IReadOnlyList<long> amounts,string reason,string? reference,bool confirmed)
    {
        var state=LegacyPage(memberId);
        if(state is null||!confirmed)return Failed("نقش مجاز و تأیید لازم است.");
        if(state.HasActiveLoan||state.HasPendingRequest)return Failed("عضو وام فعال یا درخواست در جریان دارد.");
        if(principal<=0||originalCount is <1 or >120||remaining<=0||remaining>principal||amounts.Count<1||amounts.Count>originalCount||amounts.Any(x=>x<=0)||string.IsNullOrWhiteSpace(reason)||reason.Length>1000||reference?.Length>100||disbursed>Today||firstDue<disbursed||new PersianCalendar().GetDayOfMonth(firstDue.ToDateTime(TimeOnly.MinValue))>29)return Failed("مبالغ، تعداد، تاریخ و دلیل وام قدیمی را بررسی کنید.");
        try{if(amounts.Sum()!=remaining||(originalCount==amounts.Count)!=(principal==remaining))return Failed("جمع مانده و سابقهٔ پرداخت با تعداد اقساط سازگار نیست.");}catch(OverflowException){return Failed("جمع مبالغ مجاز نیست.");}
        var id=Guid.NewGuid();var calendar=new PersianCalendar();var day=calendar.GetDayOfMonth(firstDue.ToDateTime(TimeOnly.MinValue));var now=time.GetUtcNow();
        var dateUtc=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(disbursed.ToDateTime(new TimeOnly(12,0)),DateTimeKind.Unspecified),TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")));
        data.Disbursements.Add(new(id,null,memberId,principal,originalCount,day,reference??"",accounts.Current!.Id,dateUtc));
        for(var i=0;i<amounts.Count;i++)data.Installments.Add(new(Guid.NewGuid(),id,originalCount-amounts.Count+i+1,amounts[i],DateOnly.FromDateTime(calendar.AddMonths(firstDue.ToDateTime(TimeOnly.MinValue),i))));
        data.LegacyOpenings.Add(new(id,principal-remaining,originalCount-amounts.Count,remaining,reason.Trim(),accounts.Current.Id,now));data.Lifecycle.Add(new(Guid.NewGuid(),id,memberId,"Disbursed",data.Policy.WaitingMonths,now));
        return new(true,"وام قدیمی نمونه با مانده و سوابق افتتاحیه ثبت شد؛ دریافت یا پرداخت تاریخی جعل نشد.");
    }
    public ShareResult ReviseLegacy(Guid loanId,int expectedVersion,IReadOnlyDictionary<Guid,long> amounts,string reason)
    {
        if(!CanImportLegacy||!data.LegacyOpenings.Any(x=>x.LoanId==loanId))return Failed("وام قدیمی مجاز پیدا نشد.");
        if(openedReviewLoans.Contains(loanId))return Failed("ابتدا دورهٔ باز اقساط را نهایی کنید.");
        var rows=EffectiveInstallments(loanId).Where(x=>!IsPaid(x.Id)).ToArray();
        if(data.Revisions.Count(x=>x.LoanId==loanId)!=expectedVersion||rows.Length==0||rows.Length!=amounts.Count||rows.Any(x=>!amounts.ContainsKey(x.Id))||amounts.Values.Any(x=>x<=0)||string.IsNullOrWhiteSpace(reason)||reason.Length>1000)return Failed("نسخه، ردیف‌ها یا دلیل معتبر نیست.");
        try{if(amounts.Values.Sum()!=rows.Sum(x=>x.AmountRials))return Failed("جمع مانده باید ثابت بماند.");}catch(OverflowException){return Failed("جمع مبالغ مجاز نیست.");}
        data.Revisions.Add(new(Guid.NewGuid(),loanId,expectedVersion+1,rows.Select(x=>new CourseRevisedAmount(x.Id,amounts[x.Id])).ToArray(),reason.Trim(),accounts.Current!.Id,time.GetUtcNow()));return new(true,"اصلاح با حفظ نسخهٔ قبلی ثبت شد.");
    }
}
