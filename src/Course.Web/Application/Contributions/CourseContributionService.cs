using System.Globalization;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Shares;
using UniversityLoanFund.Domain.Contributions;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Domain.Shares;
using UniversityLoanFund.Domain.Completion;
using UniversityLoanFund.Application.Completion;

namespace UniversityLoanFund.Application.Contributions;

public sealed record ContributionRow(Guid Id, Guid BatchId, Guid MemberId, string MemberName, string PersonnelCode,
    long AmountRials, string Period, string Status, DateTimeOffset? ReceivedAtUtc);
public sealed record ContributionReview(Guid? BatchId, string Period, IReadOnlyList<ContributionRow> Items);
public sealed record ContributionBatchView(string Period, int TotalCount, int PaidCount, long PaidRials, DateTimeOffset OccurredAtUtc);
public sealed record ContributionPage(IReadOnlyList<ContributionRow> Items, int Page, int TotalCount);

public sealed class CourseContributionService(CourseContributionData data, CourseShareData shares,
    CourseMemberData members, CourseAccountService accounts, TimeProvider time, CourseDemoData? demo = null)
{
    public bool CanProcess => accounts.IsFinancialAdmin;
    public int ProcessingDay => CanProcess ? data.ProcessingDay : 0;
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
    public ShareResult SetProcessingDay(int day)
    {
        if (!CanProcess) return Failed("این تنظیم فقط برای مدیر مالی مجاز است.");
        if (day is < 1 or > 29) return Failed("روز پردازش باید بین ۱ تا ۲۹ باشد.");
        if (day != data.ProcessingDay)
        {
            data.SettingChanges.Add(new(Guid.NewGuid(), data.ProcessingDay, day, accounts.Current!.Id, time.GetUtcNow()));
            data.ProcessingDay = day;
        }
        return new(true, "روز پردازش دوره‌های بعد ذخیره شد؛ دورهٔ باز و سوابق قبلی حفظ شدند.");
    }
    public ContributionReview Prepare()
    {
        if (!CanProcess) return new(null, "", []);
        var draft = data.Batches.FirstOrDefault(b => data.Finalizations.All(f => f.BatchId != b.Id));
        if (draft is null)
        {
            var first = shares.Selections.Select(x => (DateOnly?)x.EffectiveDate).Min();
            if (first is null) return new(null, "", []);
            var period = PeriodOf(first.Value);
            while (Date(period.Year, period.Month, data.ProcessingDay) <= Today)
            {
                if (data.Batches.All(b => b.PersianYear != period.Year || b.PersianMonth != period.Month))
                {
                    draft = new(Guid.NewGuid(), period.Year, period.Month, time.GetUtcNow());
                    data.Batches.Add(draft); break;
                }
                period = Next(period.Year, period.Month);
            }
        }
        if (draft is null) return new(null, "", []);
        RefreshDraft(draft);
        return new(draft.Id, Period(draft), data.Items.Where(x => x.BatchId == draft.Id).Select(Row).ToArray());
    }
    public ShareResult FinalizeBatch(Guid batchId, IReadOnlyDictionary<Guid, bool> decisions, bool confirmed)
    {
        if (!CanProcess) return Failed("ثبت پرداخت فقط برای مدیر مالی مجاز است.");
        if (!confirmed) return Failed("تأیید نهایی دوره را علامت بزنید.");
        var batch = data.Batches.SingleOrDefault(x => x.Id == batchId);
        if (batch is null || data.Finalizations.Any(x => x.BatchId == batchId)) return Failed("این دوره پیدا نشد یا قبلاً نهایی شده است.");
        RefreshDraft(batch);
        var items = data.Items.Where(x => x.BatchId == batchId).ToArray();
        if (decisions.Count != items.Length || items.Any(x => !decisions.ContainsKey(x.Id))) return Failed("وضعیت همهٔ اعضای دوره را مشخص کنید؛ ممکن است ردیف تازه‌ای اضافه شده باشد.");
        try { _ = checked(ReceivedTotal() + items.Where(x => decisions[x.Id]).Sum(x => x.AmountRials)); }
        catch (OverflowException) { return Failed("جمع مبالغ از محدودهٔ مجاز ریالی خارج است."); }
        data.Finalizations.Add(new(Guid.NewGuid(), batchId, accounts.Current!.Id, time.GetUtcNow(),
            items.Select(x => new CourseContributionDecision(x.Id, decisions[x.Id])).ToArray()));
        foreach(var item in data.Items.Where(x=>x.BatchId==batchId))Notify(item.MemberId,"ثبت سهم ماهانه",decisions[item.Id]?"سهم ماه وصول شد.":"سهم ماه پرداخت نشده است.","employee/contributions");
        return new(true, "دورهٔ نمونه نهایی شد؛ وضعیت‌های پرداخت و عدم پرداخت به سابقه افزوده شدند.");
    }
    public ShareResult ReceiveLate(Guid itemId, long expectedAmountRials)
    {
        if (!CanProcess) return Failed("وصول دیرهنگام فقط برای مدیر مالی مجاز است.");
        var item = data.Items.SingleOrDefault(x => x.Id == itemId);
        if (item is null || item.AmountRials != expectedAmountRials || State(item) != "Unpaid") return Failed("ردیف قابل وصول نیست؛ وضعیت یا مبلغ را دوباره بررسی کنید.");
        try { _ = checked(ReceivedTotal() + item.AmountRials); }
        catch (OverflowException) { return Failed("جمع مبالغ از محدودهٔ مجاز ریالی خارج است."); }
        data.LatePayments.Add(new(Guid.NewGuid(), itemId, accounts.Current!.Id, time.GetUtcNow()));
        Notify(item.MemberId,"وصول سهم معوق","وصول دیرهنگام سهم ثبت شد.","employee/contributions");
        return new(true, "وصول دیرهنگام ثبت شد؛ تصمیم پرداخت‌نشدهٔ اصلی حفظ شد.");
    }
    public IReadOnlyList<ContributionBatchView> History() => !CanProcess ? [] : data.Finalizations.OrderByDescending(x => x.OccurredAtUtc).Select(f =>
    {
        var batch = data.Batches.Single(x => x.Id == f.BatchId);
        var paid = f.Decisions.Where(x => x.Paid).Select(x => data.Items.Single(i => i.Id == x.ItemId)).ToArray();
        return new ContributionBatchView(Period(batch), f.Decisions.Count, paid.Length, paid.Sum(x => x.AmountRials), f.OccurredAtUtc);
    }).ToArray();
    public ContributionPage Unpaid(string? search, int page) => !CanProcess ? new([], 1, 0) : Page(data.Items.Where(x => State(x) is "Unpaid" or "LatePaid").Select(Row), search, page);
    public ContributionPage OwnHistory(int page) => !accounts.HasLinkedEmployee ? new([], 1, 0) : Page(data.Items.Where(x => x.MemberId == accounts.Current!.EmployeeId && State(x) != "Draft").Select(Row), null, page);
    public long OwnReceivedRials => !accounts.HasLinkedEmployee ? 0 : CourseFinance.Contributions(data,accounts.Current!.EmployeeId!.Value,demo);
    private long ReceivedTotal() => data.Items.Where(x => State(x) is "Paid" or "LatePaid").Sum(x => x.AmountRials);
    private string State(CourseContributionItem item)
    {
        var finalization = data.Finalizations.SingleOrDefault(x => x.BatchId == item.BatchId);
        if (finalization is null) return "Draft";
        if (finalization.Decisions.Single(x => x.ItemId == item.Id).Paid&&!CourseFinance.Reversed(demo,"Contribution",item.Id)) return "Paid";
        return data.LatePayments.Any(x => x.ItemId == item.Id&&!CourseFinance.Reversed(demo,"LateContribution",x.Id)) ? "LatePaid" : "Unpaid";
    }
    private void RefreshDraft(CourseContributionBatch batch)
    {
        var start = Date(batch.PersianYear, batch.PersianMonth, 1);
        var next = Next(batch.PersianYear, batch.PersianMonth); var end = Date(next.Year, next.Month, 1).AddDays(-1);
        foreach (var group in shares.Selections.Where(x => x.EffectiveDate <= end).GroupBy(x => x.MemberId))
        {
            if (data.Items.Any(x => x.BatchId == batch.Id && x.MemberId == group.Key)) continue;
            var selection = group.Where(x => x.EffectiveDate <= start).OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.OccurredAtUtc).FirstOrDefault()
                ?? group.OrderBy(x => x.EffectiveDate).First();
            data.Items.Add(new(Guid.NewGuid(), batch.Id, selection.MemberId, selection.OptionId, selection.AmountRials));
        }
    }
    private ContributionRow Row(CourseContributionItem item)
    {
        var member = members.Members.Single(x => x.Id == item.MemberId); var batch = data.Batches.Single(x => x.Id == item.BatchId);
        var late = data.LatePayments.LastOrDefault(x => x.ItemId == item.Id&&!CourseFinance.Reversed(demo,"LateContribution",x.Id));
        var status = State(item);
        return new(item.Id, item.BatchId, item.MemberId, $"{member.FirstName} {member.LastName}", member.PersonnelCode, item.AmountRials, Period(batch), status,
            late?.OccurredAtUtc ?? (status == "Paid" ? data.Finalizations.Single(x => x.BatchId == item.BatchId).OccurredAtUtc : null));
    }
    private static ContributionPage Page(IEnumerable<ContributionRow> rows, string? search, int page)
    {
        var query = (search ?? "").Trim();
        var all = rows.Where(x => query.Length == 0 || $"{x.MemberName} {x.PersonnelCode}".Contains(query, StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.Period, StringComparer.Ordinal).ThenBy(x => x.PersonnelCode, StringComparer.Ordinal).ToArray();
        var current = Math.Clamp(page, 1, Math.Max(1, (all.Length + 4) / 5));
        return new(all.Skip((current - 1) * 5).Take(5).ToArray(), current, all.Length);
    }
    private static (int Year, int Month) PeriodOf(DateOnly date) { var calendar = new PersianCalendar(); var value = date.ToDateTime(TimeOnly.MinValue); return (calendar.GetYear(value), calendar.GetMonth(value)); }
    private static DateOnly Date(int year, int month, int day) => DateOnly.FromDateTime(new PersianCalendar().ToDateTime(year, month, day, 0, 0, 0, 0));
    private static (int Year, int Month) Next(int year, int month) => month == 12 ? (year + 1, 1) : (year, month + 1);
    private static string Period(CourseContributionBatch batch) => $"{batch.PersianYear}/{batch.PersianMonth:00}";
    public static string StatusText(string status) => status switch { "Paid" => "پرداخت‌شده", "Unpaid" => "پرداخت‌نشده", "LatePaid" => "وصول دیرهنگام", _ => "پیش‌نویس" };
    private static ShareResult Failed(string message) => new(false, message);

    private void Notify(Guid member,string title,string body,string path)
    {
        demo?.Notices.Add(new(Guid.NewGuid(),member,title,body,path,time.GetUtcNow()));
        accounts.RefreshDisplay();
    }
}
