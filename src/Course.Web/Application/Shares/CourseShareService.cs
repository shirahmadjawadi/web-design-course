using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Application.Members;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Domain.Shares;

namespace UniversityLoanFund.Application.Shares;

public sealed class CourseShareService(CourseShareData data, CourseMemberData members, CourseAccountService accounts, TimeProvider time, UniversityLoanFund.Domain.Completion.CourseDemoData? demo = null)
{
    public event Action? Changed;
    public bool CanManageOptions => accounts.IsFundAdmin;
    public bool CanReview => accounts.IsFinancialAdmin;
    public bool CanAssign => accounts.CanManageMembers;
    public int PendingCount => CanReview ? data.Requests.Count(x => Status(x.Id) == "Pending") : 0;
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
    public DateOnly NextEffectiveDate => CourseShareCalendar.FirstDayOfNextPersianMonth(Today);
    public IReadOnlyList<ShareOptionView> Options => !accounts.IsReady ? [] : data.Options
        .Where(x => CanManageOptions || x.IsActive).OrderByDescending(x => x.IsDefault).ThenBy(x => x.DisplayOrder).ThenBy(x => x.AmountRials)
        .Select(x => new ShareOptionView(x.Id, x.AmountRials, x.IsActive, x.IsDefault, x.DisplayOrder, x.Version)).ToArray();
    public IReadOnlyList<ShareOptionView> ActiveOptions => Options.Where(x => x.Active).ToArray();
    public ShareMemberState? Own => accounts.HasLinkedEmployee ? State(accounts.Current!.EmployeeId!.Value) : null;
    public ShareMemberState? State(Guid id)
    {
        if (!Allowed(id) || members.Members.All(x => x.Id != id)) return null;
        return new(id, Current(id), Scheduled(id), data.Requests.Where(x => x.MemberId == id)
            .OrderByDescending(x => x.OccurredAtUtc).Select(View).ToArray(), data.Selections.Where(x => x.MemberId == id).OrderByDescending(x => x.EffectiveDate).ToArray());
    }
    private bool Allowed(Guid id) => CanAssign || accounts.HasLinkedEmployee && accounts.Current!.EmployeeId == id;
    private CourseShareSelection? Current(Guid id) => data.Selections.Where(x => x.MemberId == id && x.EffectiveDate <= Today).OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.OccurredAtUtc).FirstOrDefault();
    private CourseShareSelection? Scheduled(Guid id) => data.Selections.Where(x => x.MemberId == id && x.EffectiveDate > Today).OrderBy(x => x.EffectiveDate).FirstOrDefault();
    private bool Blocked(Guid id) => Scheduled(id) is not null || data.Requests.Any(x => x.MemberId == id && Status(x.Id) == "Pending");
    private string Status(Guid requestId) => data.Decisions.SingleOrDefault(x => x.RequestId == requestId)?.Kind ?? "Pending";
    internal bool HasSelection(Guid id) => data.Selections.Any(x => x.MemberId == id);
    internal long DefaultAmount => data.Options.Single(x => x.IsDefault && x.IsActive).AmountRials;
    internal bool IsActiveAmount(long amount) => data.Options.Any(x => x.IsActive && x.AmountRials == amount);
    internal void RecordRegistration(Guid id, long amount)
    {
        if (!CanAssign || HasSelection(id)) return;
        var option = data.Options.Single(x => x.IsActive && x.AmountRials == amount);
        AddSelection(id, option, Today, "انتخاب هنگام ثبت عضو", null);
    }

    public ShareResult SaveOption(Guid? id, long expectedVersion, string amountText, int order, bool active, bool makeDefault)
    {
        if (!CanManageOptions) return Failed("مدیریت مبالغ سهم فقط برای مدیر صندوق مجاز است.");
        var parsed = CourseMemberRules.ParseMonthlyShare(amountText);
        if (!parsed.IsValid || parsed.Value.Length == 0 || !long.TryParse(parsed.Value, out var amount) || order is < 0 or > 1000) return Failed("مبلغ صحیح و مثبت ریالی و ترتیب ۰ تا ۱۰۰۰ وارد کنید.");
        var option = id is { } key ? data.Options.SingleOrDefault(x => x.Id == key) : null;
        if (id.HasValue && (option is null || option.Version != expectedVersion)) return Failed("گزینه تغییر کرده است؛ فهرست را دوباره بررسی کنید.");
        if (data.Options.Any(x => x.Id != id && x.AmountRials == amount)) return Failed("این مبلغ قبلاً تعریف شده است.");
        if (option is null && data.Options.Count >= 20) return Failed("حداکثر ۲۰ مبلغ نمونه قابل تعریف است.");
        if (option is not null && amount != option.AmountRials && (data.Selections.Any(x => x.OptionId == id) || data.Requests.Any(x => x.OptionId == id))) return Failed("مبلغ استفاده‌شده تغییر نمی‌کند؛ یک گزینهٔ جدید بسازید.");
        if (makeDefault && !active) return Failed("گزینهٔ پیش‌فرض باید فعال باشد.");
        if (option is { IsDefault: true } && (!active || !makeDefault)) return Failed("ابتدا یک گزینهٔ فعال دیگر را پیش‌فرض کنید.");
        if (option is not null && option.AmountRials == amount && option.IsActive == active && option.IsDefault == makeDefault && option.DisplayOrder == order) return new(true, "تغییری وجود نداشت.");
        if (makeDefault)
        {
            foreach (var previous in data.Options.Where(x => x.IsDefault && x.Id != id)) { previous.IsDefault = false; previous.Version++; RecordOption(previous); }
        }
        if (option is null)
        {
            option = new() { Id = Guid.NewGuid(), AmountRials = amount, IsActive = active, IsDefault = makeDefault, DisplayOrder = order, Version = 1 };
            data.Options.Add(option);
        }
        else { option.AmountRials = amount; option.IsActive = active; option.IsDefault = makeDefault; option.DisplayOrder = order; option.Version++; }
        RecordOption(option); Changed?.Invoke();
        return new(true, "گزینهٔ سهم نمونه ذخیره شد؛ سهم‌های ثبت‌شدهٔ قبلی تغییر نکردند.");
    }
    public ShareResult SelectInitial(Guid optionId)
    {
        if (Own is not { } state) return Failed("پروندهٔ متصل به حساب لازم است.");
        var option = Active(optionId);
        if (HasSelection(state.MemberId) || option is null) return Failed("انتخاب اولیه فقط یک بار و از مبالغ فعال مجاز است.");
        AddSelection(state.MemberId, option, Today, "انتخاب اولیهٔ عضو", null);
        return new(true, "سهم اولیه انتخاب شد؛ پرداخت یا موجودی ایجاد نشد.");
    }
    public ShareResult RequestChange(Guid optionId, string explanation)
    {
        if (Own is not { Current: { } current } state) return Failed("ابتدا سهم اولیه را انتخاب کنید.");
        var option = Active(optionId);
        if (Blocked(state.MemberId)) return Failed("یک درخواست در انتظار یا تغییر تأییدشدهٔ آینده دارید.");
        if (option is null || option.AmountRials == current.AmountRials || explanation.Length > 500) return Failed("مبلغ فعال متفاوت و توضیح حداکثر ۵۰۰ نویسه انتخاب کنید.");
        data.Requests.Add(new(Guid.NewGuid(), state.MemberId, option.Id, option.AmountRials, explanation.Trim(), accounts.Current!.Id, time.GetUtcNow()));
        Changed?.Invoke();
        return new(true, "درخواست تغییر سهم برای مدیر مالی ثبت شد؛ سهم فعلی حفظ شده است.");
    }
    public ShareResult Cancel(Guid id)
    {
        var request = data.Requests.SingleOrDefault(x => x.Id == id);
        if (!accounts.HasLinkedEmployee || request?.MemberId != accounts.Current!.EmployeeId) return Failed("فقط صاحب درخواست می‌تواند آن را لغو کند.");
        if (Status(id) != "Pending") return Failed("این درخواست قبلاً تعیین تکلیف شده است.");
        data.Decisions.Add(new(Guid.NewGuid(), id, "Cancelled", accounts.Current!.Id, "لغو توسط عضو", null, time.GetUtcNow()));
        Changed?.Invoke(); return new(true, "درخواست لغو شد و سابقهٔ آن حفظ شد.");
    }
    public ShareRequestPage Requests(string? search, string? status, int page)
    {
        if (!CanReview) return new([], 1, 0);
        var query = (search ?? "").Trim();
        var all = data.Requests.Select(View).Where(x => string.IsNullOrEmpty(status) || x.Status == status)
            .Where(x => query.Length == 0 || $"{x.MemberName} {x.PersonnelCode}".Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Request.OccurredAtUtc).ThenBy(x => x.Request.Id).ToArray();
        var current = Math.Clamp(page, 1, Math.Max(1, (all.Length + 4) / 5));
        return new(all.Skip((current - 1) * 5).Take(5).ToArray(), current, all.Length);
    }
    public ShareRequestView? Request(Guid id) => CanReview && data.Requests.SingleOrDefault(x => x.Id == id) is { } value ? View(value) : null;
    public ShareResult Review(Guid id, bool approved, string note)
    {
        if (!CanReview) return Failed("بررسی درخواست فقط برای مدیر مالی مجاز است.");
        var request = data.Requests.SingleOrDefault(x => x.Id == id);
        if (request is null || Status(id) != "Pending") return Failed("درخواست پیدا نشد یا قبلاً تعیین تکلیف شده است.");
        if (note.Length > 1000 || !approved && string.IsNullOrWhiteSpace(note)) return Failed("دلیل رد الزامی است؛ حداکثر ۱۰۰۰ نویسه.");
        if (approved && (Active(request.OptionId) is null || Scheduled(request.MemberId) is not null)) return Failed("مبلغ غیرفعال است یا تغییر آینده قبلاً ثبت شده است.");
        DateOnly? date = approved ? NextEffectiveDate : null;
        data.Decisions.Add(new(Guid.NewGuid(), id, approved ? "Approved" : "Rejected", accounts.Current!.Id, note.Trim(), date, time.GetUtcNow()));
        if (approved) AddSelection(request.MemberId, Active(request.OptionId)!, date!.Value, "تأیید مدیر مالی", id);
        Notify(request.MemberId,"نتیجهٔ تغییر سهم",approved?"تغییر سهم تأیید شد.":note,"employee/monthly-share");
        Changed?.Invoke(); return new(true, approved ? "تأیید شد؛ سهم جدید از ابتدای ماه شمسی بعد اعمال می‌شود." : "درخواست با ثبت دلیل رد شد.");
    }
    public ShareResult Assign(Guid memberId, Guid optionId, Guid? expectedSelectionId, string reason)
    {
        if (!CanAssign || members.Members.All(x => x.Id != memberId)) return Failed("اجازهٔ تغییر سهم این عضو را ندارید.");
        var option = Active(optionId); var current = Current(memberId);
        if (reason.Trim().Length is < 1 or > 500) return Failed("دلیل تغییر با حداکثر ۵۰۰ نویسه الزامی است.");
        if (Blocked(memberId) || current?.Id != expectedSelectionId) return Failed("سهم تغییر کرده، درخواست در انتظار یا تغییر آینده وجود دارد.");
        if (option is null || option.AmountRials == current?.AmountRials) return Failed("یک مبلغ فعال متفاوت انتخاب کنید.");
        AddSelection(memberId, option, current is null ? Today : NextEffectiveDate, reason.Trim(), null);
        return new(true, current is null ? "سهم اولیه با ثبت دلیل تعیین شد." : "تغییر سهم با ثبت دلیل برای ماه شمسی بعد برنامه‌ریزی شد.");
    }
    private CourseShareOption? Active(Guid id) => data.Options.SingleOrDefault(x => x.Id == id && x.IsActive);
    private void AddSelection(Guid id, CourseShareOption option, DateOnly date, string reason, Guid? requestId)
    {
        data.Selections.Add(new(Guid.NewGuid(), id, option.Id, option.AmountRials, date, accounts.Current!.Id, time.GetUtcNow(), reason, requestId));
        Changed?.Invoke();
    }
    private void RecordOption(CourseShareOption option) => data.OptionEvents.Add(new(Guid.NewGuid(), option.Id, accounts.Current!.Id, option.AmountRials, option.IsActive, option.IsDefault, option.DisplayOrder, option.Version, time.GetUtcNow()));
    private ShareRequestView View(CourseShareRequest request)
    {
        var member = members.Members.Single(x => x.Id == request.MemberId);
        var decision = data.Decisions.SingleOrDefault(x => x.RequestId == request.Id);
        return new(request, $"{member.FirstName} {member.LastName}", member.PersonnelCode, Current(member.Id)?.AmountRials, decision?.Kind ?? "Pending", decision?.Reason ?? "", decision?.EffectiveDate);
    }
    public static string StatusText(string status) => status switch { "Pending" => "در انتظار", "Approved" => "تأییدشده", "Rejected" => "ردشده", "Cancelled" => "لغوشده", _ => "نامشخص" };
    private static ShareResult Failed(string message) => new(false, message);

    private void Notify(Guid member,string title,string body,string path)
    {
        demo?.Notices.Add(new(Guid.NewGuid(),member,title,body,path,time.GetUtcNow()));
        accounts.RefreshDisplay();
    }
}
