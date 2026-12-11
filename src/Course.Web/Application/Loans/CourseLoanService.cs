using System.Globalization;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Members;
using UniversityLoanFund.Application.Shares;
using UniversityLoanFund.Domain.Contributions;
using UniversityLoanFund.Domain.Loans;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Domain.Completion;
using UniversityLoanFund.Application.Completion;

namespace UniversityLoanFund.Application.Loans;

public sealed record LoanEligibility(bool CanRequest, long BalanceRials, long CeilingRials, string Message, DateOnly? EligibleOn);
public sealed record LoanPreview(long AmountRials, int Count, long RegularRials, long FinalRials);
public sealed record LoanRequestView(CourseLoanRequest Request, string MemberName, string Status, IReadOnlyList<CourseLoanRequestEvent> Events, IReadOnlyList<CourseLoanMessage> Messages);
public sealed record LoanRequestPage(IReadOnlyList<LoanRequestView> Items, int Page, int TotalCount);
public sealed record LoanSubmitResult(bool Saved, string Message, Guid? RequestId = null);
public sealed record LoanDisbursementCandidate(LoanRequestView Detail, int ProcessingDay, DateOnly FirstDueDate);
public sealed record LoanDisbursementPage(IReadOnlyList<LoanDisbursementCandidate> Items, int Page, int TotalCount);
public sealed record OperationalLoanView(CourseLoanDisbursement Loan, string MemberName, string Status, long BalanceRials,
    long FrozenRials, long AvailableRials, IReadOnlyList<CourseLoanInstallment> Installments);

public sealed partial class CourseLoanService(CourseLoanData data, CourseMemberData members, CourseContributionData contributions,
    CourseAccountService accounts, TimeProvider time, CourseDemoData? demo = null)
{
    public bool CanManage => accounts.IsFundAdmin;
    public bool HasMember => accounts.HasLinkedEmployee;
    public bool CanDisburse => accounts.IsFinancialAdmin;
    public CourseLoanPolicy? Policy => CanManage ? data.Policy : null;
    public DateOnly Today => LocalDate(time.GetUtcNow());
    public LoanEligibility Eligibility => accounts.HasLinkedEmployee ? EligibilityFor(accounts.Current!.EmployeeId!.Value) : new(false, 0, 0, "پروندهٔ متصل به حساب لازم است.", null);
    private LoanEligibility EligibilityFor(Guid memberId)
    {
        long balance;
        try
        {
            var received = contributions.Items.Where(x => x.MemberId == memberId && (contributions.Finalizations.Any(f => f.BatchId == x.BatchId && f.Decisions.Any(d => d.ItemId == x.Id && d.Paid)) || contributions.LatePayments.Any(p => p.ItemId == x.Id))).Sum(x => x.AmountRials);
            var opening = members.OpeningProposals.Where(x => x.MemberId == memberId && members.OpeningDecisions.Any(d => d.ProposalId == x.Id && d.Approved)).Sum(x => x.AmountRials);
            balance = demo is null ? checked(received + opening) : CourseFinance.Balance(members,contributions,memberId,demo);
        }
        catch (OverflowException) { return new(false, 0, 0, "جمع مبالغ از محدودهٔ مجاز ریالی خارج است.", null); }
        var multiplied = balance > long.MaxValue / data.Policy.BalanceMultiplier ? long.MaxValue : balance * data.Policy.BalanceMultiplier;
        var ceiling = Math.Min(multiplied, data.Policy.MaximumRials);
        var lifecycle = data.Lifecycle.Where(x => x.MemberId == memberId).ToArray();
        if (lifecycle.GroupBy(x => x.LoanId).Any(g => g.OrderBy(x => x.OccurredAtUtc).Last().Kind == "Disbursed")) return new(false, balance, 0, "وام فعال مانع درخواست جدید است.", null);
        if (data.Requests.Any(x => x.MemberId == memberId && Status(x.Id) is "PendingReview" or "Approved" or "CancellationRequested")) return new(false, balance, ceiling, "یک درخواست در جریان دارید.", null);
        var settled = lifecycle.Where(x => x.Kind == "Settled").OrderByDescending(x => x.OccurredAtUtc).FirstOrDefault();
        if (settled is not null)
        {
            var eligible = CourseLoanRules.AfterCompleteMonths(LocalDate(settled.OccurredAtUtc), settled.WaitingMonths);
            if (Today < eligible) return new(false, balance, ceiling, "دورهٔ انتظار پس از تسویه کامل نشده است.", eligible);
        }
        else if (!members.MembershipEvidence.Any(x => x.MemberId == memberId && x.Kind == "TenureExemptionGranted"))
        {
            var started = members.MembershipEvidence.Where(x => x.MemberId == memberId && x.StartedOn.HasValue).Select(x => x.StartedOn).Min();
            if (started is null) return new(false, balance, ceiling, "تاریخ معتبر عضویت یا معافیت ثبت نشده است.", null);
            var eligible = CourseLoanRules.AfterCompleteMonths(started.Value, data.Policy.MembershipMonths);
            if (Today < eligible) return new(false, balance, ceiling, "سابقهٔ لازم عضویت کامل نشده است.", eligible);
        }
        return ceiling < CourseLoanRules.MinimumAmountRials ? new(false, balance, ceiling, "سقف مجاز به حداقل درخواست وام نمی‌رسد.", null) : new(true, balance, ceiling, "شرایط ثبت درخواست برقرار است.", null);
    }
    public ShareResult SavePolicy(long expectedVersion, string maximum, int multiplier, int membershipMonths, int waitingMonths)
    {
        if (!CanManage) return Failed("تنظیمات وام فقط برای مدیر صندوق مجاز است.");
        if (data.Policy.Version != expectedVersion) return Failed("تنظیمات تغییر کرده است؛ صفحه را دوباره باز کنید.");
        var parsed = CourseMemberRules.ParseMonthlyShare(maximum);
        if (!parsed.IsValid || parsed.Value.Length == 0 || !long.TryParse(parsed.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || multiplier is < 1 or > 10 || membershipMonths is < 1 or > 120 || waitingMonths is < 1 or > 24) return Failed("سقف صحیح مثبت ریالی، ضریب ۱ تا ۱۰، سابقهٔ ۱ تا ۱۲۰ و انتظار ۱ تا ۲۴ ماه وارد کنید.");
        var next = new CourseLoanPolicy(amount, multiplier, membershipMonths, waitingMonths, data.Policy.Version);
        if (next == data.Policy) return new(true, "تغییری وجود نداشت.");
        next = next with { Version = next.Version + 1 };
        data.PolicyChanges.Add(new(Guid.NewGuid(), data.Policy, next, accounts.Current!.Id, time.GetUtcNow()));
        data.Policy = next;
        return new(true, "تنظیمات ذخیره شد؛ مقادیر ثبت‌شدهٔ درخواست‌های قبلی حفظ شدند.");
    }
    public LoanPreview? Preview(string? text)
    {
        var eligibility = Eligibility;
        if (!eligibility.CanRequest) return null;
        var parsed = CourseMemberRules.ParseMonthlyShare(text);
        if (!parsed.IsValid || parsed.Value.Length == 0 || !long.TryParse(parsed.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || !CourseLoanRules.IsAllowedAmount(amount, eligibility.CeilingRials)) return null;
        var count = CourseLoanRules.CalculateInstallmentCount(amount, eligibility.CeilingRials);
        var split = CourseLoanRules.SplitAmounts(amount, count);
        return new(amount, count, split.RegularAmountRials, split.FinalAmountRials);
    }
    public LoanSubmitResult Submit(string amountText, string explanation)
    {
        var preview = Preview(amountText);
        if (preview is null || explanation.Length > 1000) return new(false, "مبلغ، شرایط درخواست و توضیح حداکثر ۱۰۰۰ نویسه را بررسی کنید.");
        var request = new CourseLoanRequest(Guid.NewGuid(), accounts.Current!.EmployeeId!.Value, preview.AmountRials, Eligibility.CeilingRials, preview.Count, explanation.Trim(), time.GetUtcNow());
        data.Requests.Add(request);
        return new(true, "درخواست نمونه ثبت شد؛ ثبت درخواست یا تأیید آن پرداخت وام محسوب نمی‌شود.", request.Id);
    }
    public LoanRequestPage List(string? search, string? status, int page, bool ownOnly = false)
    {
        if (!CanManage && !HasMember) return new([], 1, 0);
        var query = (search ?? "").Trim();
        var all = data.Requests.Where(Allowed).Where(x => !ownOnly || HasMember && x.MemberId == accounts.Current!.EmployeeId).Select(View).Where(x => string.IsNullOrEmpty(status) || x.Status == status)
            .Where(x => query.Length == 0 || x.MemberName.Contains(query, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Request.OccurredAtUtc).ToArray();
        var current = Math.Clamp(page, 1, Math.Max(1, (all.Length + 4) / 5));
        return new(all.Skip((current - 1) * 5).Take(5).ToArray(), current, all.Length);
    }
    public LoanRequestView? Detail(Guid id, bool ownOnly = false) => data.Requests.SingleOrDefault(x => x.Id == id && Allowed(x) && (!ownOnly || HasMember && x.MemberId == accounts.Current!.EmployeeId)) is { } request ? View(request) : null;
    public ShareResult Cancel(Guid id, string reason)
    {
        var request = data.Requests.SingleOrDefault(x => x.Id == id);
        if (!HasMember || request?.MemberId != accounts.Current!.EmployeeId) return Failed("فقط صاحب درخواست می‌تواند آن را پس بگیرد یا تقاضای لغو کند.");
        var status = Status(id);
        if (status is not ("PendingReview" or "Approved")) return Failed("در این وضعیت امکان لغو وجود ندارد.");
        if (reason.Length > 1000 || status == "Approved" && string.IsNullOrWhiteSpace(reason)) return Failed("دلیل تقاضای لغو الزامی و حداکثر ۱۰۰۰ نویسه است.");
        data.Events.Add(new(Guid.NewGuid(), id, status == "PendingReview" ? "Withdrawn" : "CancellationRequested", reason.Trim(), accounts.Current!.Id, time.GetUtcNow()));
        return new(true, status == "PendingReview" ? "درخواست پس گرفته شد؛ سابقه باقی ماند." : "تقاضای لغو برای بررسی مدیر صندوق ثبت شد.");
    }
    public ShareResult PostMessage(Guid id, string body)
    {
        if (Detail(id) is not { } detail || detail.Status is not ("PendingReview" or "Approved" or "CancellationRequested")) return Failed("گفت‌وگو در این وضعیت یا برای این حساب مجاز نیست.");
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 1000) return Failed("پیام ۱ تا ۱۰۰۰ نویسه وارد کنید.");
        data.Messages.Add(new(Guid.NewGuid(), id, accounts.Current!.Id, HasMember && detail.Request.MemberId == accounts.Current.EmployeeId ? "Member" : "FundAdmin", body.Trim(), time.GetUtcNow()));
        if(CanManage) Notify(detail.Request.MemberId,"پیام درخواست وام",body.Trim(),$"employee/loans/{id}");
        return new(true, "پیام نمونه به گفت‌وگو افزوده شد.");
    }
    private bool Allowed(CourseLoanRequest request) => CanManage || HasMember && request.MemberId == accounts.Current!.EmployeeId;
    private string Status(Guid id) => (data.Events.Where(x => x.RequestId == id).LastOrDefault()?.Kind ?? "PendingReview") switch
    { "CancellationAccepted" => "Cancelled", "CancellationRejected" => "Approved", var kind => kind };
    private LoanRequestView View(CourseLoanRequest request)
    {
        var member = members.Members.Single(x => x.Id == request.MemberId);
        return new(request, $"{member.FirstName} {member.LastName}", Status(request.Id), data.Events.Where(x => x.RequestId == request.Id).ToArray(), data.Messages.Where(x => x.RequestId == request.Id).ToArray());
    }
    private static DateOnly LocalDate(DateTimeOffset value) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
    public static string StatusText(string value) => value switch { "PendingReview" => "در انتظار بررسی", "Approved" => "تأییدشده", "Withdrawn" => "پس‌گرفته‌شده", "CancellationRequested" => "در انتظار بررسی لغو", "Rejected" => "ردشده", "Cancelled" => "لغوشده", "Disbursed" => "پرداخت‌شده", "CancellationAccepted" => "لغو تأیید شد", "CancellationRejected" => "لغو رد شد", _ => value };
    public ShareResult Review(Guid id, string action, Guid? expectedEventId, string note, bool confirmed)
    {
        if (!CanManage) return Failed("تصمیم درخواست فقط برای مدیر صندوق مجاز است.");
        if (!confirmed) return Failed("تصمیم نهایی را تأیید کنید.");
        var request = data.Requests.SingleOrDefault(x => x.Id == id);
        if (request is null || LastEventId(id) != expectedEventId) return Failed("درخواست تغییر کرده یا پیدا نشد؛ جزئیات را دوباره بررسی کنید.");
        if (note.Length > 1000 || (action is "Reject" or "RejectCancellation") && string.IsNullOrWhiteSpace(note)) return Failed("برای رد، دلیل الزامی و حداکثر ۱۰۰۰ نویسه است.");
        var kind = (Status(id), action) switch
        {
            ("PendingReview", "Approve") => "Approved", ("PendingReview", "Reject") => "Rejected",
            ("CancellationRequested", "AcceptCancellation") => "CancellationAccepted", ("CancellationRequested", "RejectCancellation") => "CancellationRejected", _ => null
        };
        if (kind is null) return Failed("این اقدام در وضعیت فعلی مجاز نیست.");
        if (kind == "Approved" && (request.InstallmentCount is < 1 or > 120 || request.AmountRials < request.InstallmentCount)) return Failed("مبلغ و تعداد اقساط ثبت‌شده قابل زمان‌بندی نیستند.");
        data.Events.Add(new(Guid.NewGuid(), id, kind, note.Trim(), accounts.Current!.Id, time.GetUtcNow()));
        Notify(request.MemberId,"نتیجهٔ بررسی وام",StatusText(kind),$"employee/loans/{id}");
        return new(true, "تصمیم به سابقه افزوده شد؛ تأیید درخواست به معنی پرداخت وام نیست.");
    }
    public LoanDisbursementPage AwaitingDisbursement(string? search, int page)
    {
        if (!CanDisburse) return new([], 1, 0);
        var query = (search ?? "").Trim();
        var all = data.Requests.Where(x => Status(x.Id) == "Approved").Select(View)
            .Where(x => query.Length == 0 || x.MemberName.Contains(query, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Request.OccurredAtUtc).ToArray();
        var current = Math.Clamp(page, 1, Math.Max(1, (all.Length + 4) / 5));
        return new(all.Skip((current - 1) * 5).Take(5).Select(x => new LoanDisbursementCandidate(x, contributions.ProcessingDay, CourseLoanRules.FirstDueDate(Today, contributions.ProcessingDay))).ToArray(), current, all.Length);
    }
    public ShareResult Disburse(Guid id, Guid? expectedEventId, int expectedProcessingDay, DateOnly expectedFirstDue, string reference, bool confirmed)
    {
        if (!CanDisburse) return Failed("ثبت پرداخت فقط برای مدیر مالی مجاز است.");
        if (!confirmed) return Failed("ثبت نهایی پرداخت و برنامهٔ اقساط را تأیید کنید.");
        var request = data.Requests.SingleOrDefault(x => x.Id == id);
        if (request is null || Status(id) != "Approved" || LastEventId(id) != expectedEventId || data.Disbursements.Any(x => x.RequestId == id)) return Failed("درخواست تغییر کرده، پرداخت شده یا در انتظار بررسی لغو است.");
        if (HasActiveLoan(request.MemberId)) return Failed("این عضو وام فعال دارد.");
        if (reference.Length > 100) return Failed("مرجع نمونه حداکثر ۱۰۰ نویسه است.");
        var now = time.GetUtcNow(); var day = contributions.ProcessingDay; var date = LocalDate(now);
        if (day != expectedProcessingDay || CourseLoanRules.FirstDueDate(date, day) != expectedFirstDue) return Failed("روز پردازش یا اولین سررسید تغییر کرده است؛ فهرست را دوباره باز کنید.");
        if (request.InstallmentCount is < 1 or > 120 || request.AmountRials < request.InstallmentCount) return Failed("مبلغ و تعداد اقساط قابل زمان‌بندی نیستند.");
        var loanId = Guid.NewGuid(); var schedule = CourseLoanRules.GenerateSchedule(loanId, request.AmountRials, request.InstallmentCount, date, day);
        data.Disbursements.Add(new(loanId, id, request.MemberId, request.AmountRials, request.InstallmentCount, day, reference.Trim(), accounts.Current!.Id, now));
        data.Installments.AddRange(schedule);
        data.Lifecycle.Add(new(Guid.NewGuid(), loanId, request.MemberId, "Disbursed", data.Policy.WaitingMonths, now));
        data.Events.Add(new(Guid.NewGuid(), id, "Disbursed", reference.Trim(), accounts.Current.Id, now));
        Notify(request.MemberId,"پرداخت وام","برنامهٔ اقساط وام ثبت شد.",$"employee/operational-loans/{loanId}");
        return new(true, "پرداخت نمونه ثبت و وام فعال و برنامهٔ اقساط ساخته شد؛ هیچ انتقال وجه واقعی انجام نشد.");
    }
    public IReadOnlyList<OperationalLoanView> PaidLoans(bool ownOnly = false) => !CanDisburse && !HasMember ? [] : data.Disbursements
        .Where(x => CanDisburse && !ownOnly || HasMember && x.MemberId == accounts.Current!.EmployeeId).OrderByDescending(x => x.OccurredAtUtc).Select(OperationalView).ToArray();
    public OperationalLoanView? OperationalLoan(Guid id, bool ownOnly = false)
    {
        var loan = data.Disbursements.SingleOrDefault(x => x.Id == id);
        if (loan is null || !(CanDisburse && !ownOnly || HasMember && loan.MemberId == accounts.Current!.EmployeeId)) return null;
        return OperationalView(loan);
    }
    private OperationalLoanView OperationalView(CourseLoanDisbursement loan)
    {
        var member = members.Members.Single(x => x.Id == loan.MemberId); var balance = EligibilityFor(member.Id).BalanceRials;
        var active = data.Lifecycle.Where(x => x.LoanId == loan.Id).OrderBy(x => x.OccurredAtUtc).LastOrDefault()?.Kind == "Disbursed";
        var frozen = HasActiveLoan(member.Id) ? balance : 0;
        return new(loan, $"{member.FirstName} {member.LastName}", active ? "Active" : "Settled", balance, frozen, balance - frozen, EffectiveInstallments(loan.Id));
    }
    private bool HasActiveLoan(Guid id) => data.Lifecycle.Where(x => x.MemberId == id).GroupBy(x => x.LoanId).Any(g => g.OrderBy(x => x.OccurredAtUtc).Last().Kind == "Disbursed");
    private Guid? LastEventId(Guid id) => data.Events.LastOrDefault(x => x.RequestId == id)?.Id;
    private static ShareResult Failed(string message) => new(false, message);

    private void Notify(Guid member,string title,string body,string path)
    {
        demo?.Notices.Add(new(Guid.NewGuid(),member,title,body,path,time.GetUtcNow()));
        accounts.RefreshDisplay();
    }
}
