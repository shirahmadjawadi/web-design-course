using System.Globalization;
using System.Text.Json;
using UniversityLoanFund.Application.Accounts;
using UniversityLoanFund.Domain.Accounts;
using UniversityLoanFund.Domain.Members;
using UniversityLoanFund.Application.Shares;

namespace UniversityLoanFund.Application.Members;

public sealed class CourseMemberService(CourseMemberData data, CourseAccountService accounts,
    ICourseAccountStore accountStore, TimeProvider time, CourseShareService shares)
{
    private List<MemberImportRow> preview = [];
    private Guid? previewActor;
    private DateTimeOffset previewAt;
    private bool previewPersonnelRequired;
    public bool CanManage => accounts.CanManageMembers;
    public bool CanRecordMembership => accounts.IsFundAdmin;
    public bool CanDecideOpening => accounts.IsFinancialAdmin;
    public bool PersonnelCodeRequired => accounts.RegistrationPersonnelCodeRequired;
    public IReadOnlyList<long> ShareOptions => shares.ActiveOptions.Select(x => x.AmountRials).ToArray();
    public IReadOnlyList<MemberImportRow> PreviewRows => CanManage && previewActor == accounts.Current?.Id ? preview : [];
    public string PreviewError { get; private set; } = "";
    public bool CanConfirmImport => PreviewRows.Count > 0 && PreviewRows.All(x => x.Error.Length == 0) && PreviewError.Length == 0;
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);

    public MemberPage List(string? search, int page, string? active = null)
    {
        if (!CanManage) return new([], 1, 0);
        var query = CourseMemberRules.NormalizeDigitsAndLetters((search ?? "").Trim());
        var items = data.Members.Select(View).Where(x => active switch { "Active" => x.Active, "Inactive" => !x.Active, _ => true })
            .Where(x => query.Length == 0 || $"{x.FirstName} {x.LastName} {x.PersonnelCode} {x.UserName}".Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.PersonnelCode, StringComparer.Ordinal).ThenBy(x => x.Id).ToArray();
        var current = Math.Clamp(page, 1, Math.Max(1, (items.Length + 4) / 5));
        return new(items.Skip((current - 1) * 5).Take(5).ToArray(), current, items.Length);
    }
    public MemberView? Find(Guid id) => Allowed(id) && data.Members.SingleOrDefault(x => x.Id == id) is { } member ? View(member) : null;
    public MemberView? Own => accounts.HasLinkedEmployee ? Find(accounts.Current!.EmployeeId!.Value) : null;
    private bool Allowed(Guid id) => CanManage || accounts.HasLinkedEmployee && accounts.Current!.EmployeeId == id;
    public IReadOnlyList<CourseProfileChange> History(Guid id) => Allowed(id) ? data.ProfileChanges.Where(x => x.MemberId == id).OrderByDescending(x => x.OccurredAtUtc).ToArray() : [];
    public IReadOnlyList<CourseMembershipEvidence> MembershipHistory(Guid id) => Allowed(id) ? data.MembershipEvidence.Where(x => x.MemberId == id).OrderByDescending(x => x.OccurredAtUtc).ToArray() : [];
    public DateOnly? MembershipDate(Guid id) => Allowed(id) ? data.MembershipEvidence.Where(x => x.MemberId == id && x.StartedOn.HasValue).Select(x => x.StartedOn).Min() : null;
    public bool HasExemption(Guid id) => Allowed(id) && data.MembershipEvidence.LastOrDefault(x => x.MemberId == id && x.Kind == "TenureExemptionGranted") is not null;
    public long ApprovedOpeningRials(Guid id) => Allowed(id) ? data.OpeningProposals.Where(x => x.MemberId == id && data.OpeningDecisions.Any(d => d.ProposalId == x.Id && d.Approved)).Sum(x => x.AmountRials) : 0;

    public MemberResult Create(MemberInput input)
    {
        if (!CanManage) return Failed("اجازهٔ ثبت عضو ندارید.");
        var error = Validate(input, null, false, out var item);
        if (error.Length > 0) return Failed(error);
        return SaveNew(item!);
    }
    public MemberResult Update(Guid id, long expectedVersion, MemberInput input)
    {
        if (!Allowed(id)) return Failed("اجازهٔ ویرایش این پرونده را ندارید.");
        var member = data.Members.SingleOrDefault(x => x.Id == id);
        if (member is null) return Failed("پرونده پیدا نشد.");
        if (member.Version != expectedVersion) return Failed("پرونده تغییر کرده است؛ صفحه را دوباره باز کنید.");
        if (!CanManage) input = new() { PersonnelCode = member.PersonnelCode, FirstName = member.FirstName,
            LastName = member.LastName, Email = member.Email, UserName = input.UserName };
        var error = Validate(input, id, false, out var item);
        if (error.Length > 0) return Failed(error);
        var account = accountStore.Data.Accounts.Single(x => x.Id == member.AccountId);
        var previousUserName = account.UserName;
        var identityResult = accounts.UpdateMemberIdentity(member.AccountId, $"{item!.Input.FirstName} {item.Input.LastName}", item.Input.UserName);
        if (identityResult != AccountResult.Saved) return Failed(identityResult == AccountResult.DuplicateUserName ? "نام کاربری تکراری است." : "تغییر نام کاربری پس از تغییر رمز اولیه مجاز است.");
        var changed = false;
        Change("PersonnelCode", member.PersonnelCode, item.Input.PersonnelCode, value => member.PersonnelCode = value);
        Change("FirstName", member.FirstName, item.Input.FirstName, value => member.FirstName = value);
        Change("LastName", member.LastName, item.Input.LastName, value => member.LastName = value);
        Change("Email", member.Email, item.Input.Email, value => member.Email = value);
        Change("UserName", previousUserName, item.Input.UserName, _ => { });
        if (changed) member.Version++;
        return new(true, changed ? "تغییرات پروندهٔ نمونه ثبت شد." : "تغییری وجود نداشت.", id);

        void Change(string field, string oldValue, string newValue, Action<string> assign)
        {
            if (oldValue == newValue) return;
            assign(newValue); changed = true;
            data.ProfileChanges.Add(new(Guid.NewGuid(), id, accounts.Current!.Id, field, oldValue, newValue, time.GetUtcNow()));
        }
    }

    public MemberResult RecordMembership(Guid id, string year, string month, string day, string reason, bool exemption)
    {
        if (!CanRecordMembership || data.Members.All(x => x.Id != id)) return Failed("اجازهٔ ثبت سابقهٔ عضویت ندارید.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000) return Failed("دلیل معتبر با حداکثر ۱۰۰۰ نویسه وارد کنید.");
        DateOnly? date = null;
        if (exemption)
        {
            if (MembershipDate(id) is not null || HasExemption(id)) return Failed("برای این عضو سابقه یا معافیت ثبت شده است.");
        }
        else
        {
            var result = CourseMemberRules.ParseSolarHijriMembershipDate(year, month, day, Today);
            if (!result.IsValid || result.Value.Length == 0) return Failed("تاریخ کامل و معتبر شمسی از سال ۱۳۰۰ تا امروز وارد کنید.");
            date = DateOnly.ParseExact(result.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (MembershipDate(id) is { } previous && date >= previous) return Failed("سابقهٔ ثبت‌شده حفظ می‌شود؛ فقط تاریخ مستند قدیمی‌تر قابل افزودن است.");
        }
        data.MembershipEvidence.Add(new(Guid.NewGuid(), id, accounts.Current!.Id, exemption ? "TenureExemptionGranted" : "MembershipDateRecorded", date, reason.Trim(), time.GetUtcNow()));
        return new(true, "شاهد عضویت به سابقه افزوده شد؛ رکورد قبلی تغییر نکرد.", id);
    }
    public IReadOnlyList<OpeningProposalView> Proposals(string? search = null) => !CanDecideOpening ? [] :
        data.OpeningProposals.Select(p =>
        {
            var member = data.Members.Single(x => x.Id == p.MemberId);
            var decision = data.OpeningDecisions.SingleOrDefault(x => x.ProposalId == p.Id);
            return new OpeningProposalView(p, $"{member.PersonnelCode} — {member.FirstName} {member.LastName}", decision is null ? "در انتظار" : decision.Approved ? "تأییدشده" : "ردشده", decision?.Reason ?? "");
        }).Where(x => string.IsNullOrWhiteSpace(search) || x.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
    public MemberResult DecideOpening(Guid proposalId, bool approved, string reason)
    {
        if (!CanDecideOpening) return Failed("این عملیات فقط برای مدیر مالی مجاز است.");
        var proposal = data.OpeningProposals.SingleOrDefault(x => x.Id == proposalId);
        if (proposal is null || data.OpeningDecisions.Any(x => x.ProposalId == proposalId)) return Failed("پیشنهاد پیدا نشد یا قبلاً بررسی شده است.");
        if (reason.Length > 1000 || !approved && string.IsNullOrWhiteSpace(reason)) return Failed("برای رد پیشنهاد، دلیل وارد کنید؛ حداکثر ۱۰۰۰ نویسه.");
        data.OpeningDecisions.Add(new(Guid.NewGuid(), proposalId, accounts.Current!.Id, approved, reason.Trim(), time.GetUtcNow()));
        return new(true, "تصمیم نمایشی ثبت شد. این نمونه هیچ تراکنش واقعی انجام نمی‌دهد.", proposal.MemberId);
    }

    public void StartPreview(IReadOnlyList<MemberInput> rows)
    {
        preview = []; PreviewError = ""; previewActor = null;
        if (!CanManage) { PreviewError = "اجازهٔ ورود گروهی ندارید."; return; }
        if (rows.Count is < 1 or > 25) { PreviewError = "فایل نمونه باید ۱ تا ۲۵ ردیف داشته باشد."; return; }
        preview = rows.Select((input, index) => new MemberImportRow { RowNumber = index + 2,
            Input = JsonSerializer.Deserialize<MemberInput>(JsonSerializer.Serialize(input))! }).ToList();
        previewActor = accounts.Current!.Id; previewAt = time.GetUtcNow(); previewPersonnelRequired = PersonnelCodeRequired;
        RevalidatePreview();
    }
    public void RevalidatePreview()
    {
        if (PreviewRows.Count == 0) return;
        PreviewError = "";
        var names = new HashSet<string>(StringComparer.Ordinal);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in preview)
        {
            row.Error = Validate(row.Input, null, true, out var item);
            if (item is null) continue;
            if (!names.Add(item.Input.UserName) || item.Input.PersonnelCode.Length > 0 && !codes.Add(item.Input.PersonnelCode) || item.Input.Email.Length > 0 && !emails.Add(item.Input.Email)) row.Error = "شناسهٔ تکراری در ردیف‌های فایل وجود دارد.";
        }
    }
    public MemberResult ConfirmImport()
    {
        if (!CanManage || previewActor != accounts.Current!.Id || time.GetUtcNow() - previewAt > TimeSpan.FromMinutes(15)) return Failed("پیش‌نمایش معتبر نیست؛ دوباره فایل را انتخاب کنید.");
        if (previewPersonnelRequired != PersonnelCodeRequired) return Failed("الزام کد پرسنلی تغییر کرده است؛ پیش‌نمایش تازه بسازید.");
        RevalidatePreview();
        if (!CanConfirmImport) return Failed("خطاهای همهٔ ردیف‌ها را پیش از تأیید اصلاح کنید.");
        var items = preview.Select(row => { _ = Validate(row.Input, null, true, out var value); return value!; }).ToArray();
        if (accountStore.Data.Accounts.Count + items.Count(x => x.ExistingId is null) > 100) return Failed("حداکثر ۱۰۰ حساب نمونه در هر نشست قابل ثبت است.");
        foreach (var item in items)
        {
            if (item.ExistingId is { } id) EnrichExisting(id, item);
            else SaveNew(item);
        }
        var count = items.Length; preview = []; previewActor = null;
        return new(true, $"{count} ردیف تأیید و در داده‌های همان نشست ثبت شد.");
    }

    private string Validate(MemberInput input, Guid? excluding, bool allowExisting, out ValidatedMember? item)
    {
        item = null;
        if (new[] { input.PersonnelCode, input.FirstName, input.LastName, input.UserName, input.Email, input.MembershipYear, input.MembershipMonth, input.MembershipDay, input.InitialShareRials, input.OpeningBalanceRials }.Any(x => x is null || x.Length > 1000)) return "طول اطلاعات واردشده مجاز نیست.";
        var code = CourseMemberRules.NormalizePersonnelCode(input.PersonnelCode, PersonnelCodeRequired);
        var first = CourseMemberRules.NormalizePersianName(input.FirstName, "FirstName");
        var last = CourseMemberRules.NormalizePersianName(input.LastName, "LastName");
        var email = CourseMemberRules.NormalizeEmail(input.Email);
        var userName = CourseAccountRules.NormalizeUserName(input.UserName);
        if (!code.IsValid) return "کد پرسنلی باید حداکثر ۳۲ رقم باشد؛ در صورت الزام، خالی مجاز نیست.";
        if (!first.IsValid || !last.IsValid || first.Value.Length + last.Value.Length > 99) return "نام و نام خانوادگی فارسی معتبر وارد کنید؛ مجموع آن‌ها حداکثر ۹۹ نویسه.";
        if (!email.IsValid) return "ایمیل اختیاری را درست وارد کنید.";
        if (userName is null) return "نام کاربری ۳ تا ۳۲ نویسه است؛ با حرف انگلیسی آغاز می‌شود و شامل حروف انگلیسی، رقم، نقطه، خط تیره یا زیرخط است.";
        var existing = data.Members.SingleOrDefault(x => x.Id == excluding);
        Guid? existingId = null;
        if (allowExisting)
        {
            var matches = data.Members.Where(x => code.Value.Length > 0 && x.PersonnelCode == code.Value || email.Value.Length > 0 && x.Email.Equals(email.Value, StringComparison.OrdinalIgnoreCase) || accountStore.Data.Accounts.Single(a => a.Id == x.AccountId).UserName == userName).ToArray();
            if (matches.Length > 1) return "شناسه‌های این ردیف به پرونده‌های متفاوت اشاره دارند.";
            existing = matches.SingleOrDefault(); existingId = existing?.Id;
        }
        var except = existing?.Id;
        if (accountStore.Data.Accounts.Any(x => x.UserName == userName && (existing is null || x.Id != existing.AccountId))) return "نام کاربری تکراری است.";
        if (data.Members.Any(x => x.Id != except && (code.Value.Length > 0 && x.PersonnelCode == code.Value || email.Value.Length > 0 && x.Email.Equals(email.Value, StringComparison.OrdinalIgnoreCase)))) return "کد پرسنلی یا ایمیل تکراری است.";
        var dateResult = CourseMemberRules.ParseSolarHijriMembershipDate(input.MembershipYear, input.MembershipMonth, input.MembershipDay, Today);
        if (!dateResult.IsValid) return "تاریخ عضویت باید کامل، معتبر، از سال ۱۳۰۰ و حداکثر امروز باشد.";
        DateOnly? date = dateResult.Value.Length == 0 ? null : DateOnly.ParseExact(dateResult.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var shareResult = CourseMemberRules.ParseMonthlyShare(input.InitialShareRials);
        if (!shareResult.IsValid) return "سهم اولیه باید مبلغ صحیح و مثبت ریالی باشد.";
        var share = shareResult.Value.Length == 0 ? existing?.InitialShareRials ?? shares.DefaultAmount : long.Parse(shareResult.Value, CultureInfo.InvariantCulture);
        if ((existing is null || !shares.HasSelection(existing.Id)) && !shares.IsActiveAmount(share)) return "یکی از مبالغ مجاز سهم را انتخاب کنید.";
        var balanceResult = CourseMemberRules.ParseOpeningBalance(input.OpeningBalanceRials);
        if (!balanceResult.IsValid) return "موجودی اولیه باید خالی، صفر یا مبلغ صحیح مثبت ریالی باشد.";
        long? opening = balanceResult.Value.Length == 0 ? null : long.Parse(balanceResult.Value, CultureInfo.InvariantCulture);
        if (allowExisting && existing is not null)
        {
            var account = accountStore.Data.Accounts.Single(x => x.Id == existing.AccountId);
            if (account.UserName != userName || existing.FirstName != first.Value || existing.LastName != last.Value || existing.PersonnelCode.Length > 0 && existing.PersonnelCode != code.Value || existing.Email.Length > 0 && email.Value.Length > 0 && !existing.Email.Equals(email.Value, StringComparison.OrdinalIgnoreCase) || existing.InitialShareRials.HasValue && existing.InitialShareRials != share) return "ورود گروهی فقط اطلاعات خالی پروندهٔ موجود را تکمیل می‌کند؛ برای تغییر اطلاعات از ویرایش پرونده استفاده کنید.";
            var recordedDate = data.MembershipEvidence.Where(x => x.MemberId == existing.Id && x.StartedOn.HasValue).Select(x => x.StartedOn).Min();
            if (recordedDate is not null && date is not null && recordedDate != date) return "تاریخ عضویت پروندهٔ موجود حفظ می‌شود.";
            if (opening is not null && data.OpeningProposals.Any(x => x.MemberId == existing.Id)) return "برای این عضو قبلاً پیشنهاد موجودی اولیه ثبت شده است.";
        }
        var normalized = new MemberInput { PersonnelCode = code.Value, FirstName = first.Value, LastName = last.Value,
            UserName = userName, Email = email.Value, InitialShareRials = share.ToString(CultureInfo.InvariantCulture) };
        item = new(normalized, date, share, opening, existingId);
        return "";
    }
    private MemberResult SaveNew(ValidatedMember item)
    {
        var id = Guid.NewGuid();
        var result = accounts.RegisterMember(id, $"{item.Input.FirstName} {item.Input.LastName}", item.Input.UserName, item.Share, out var accountId);
        if (result != AccountResult.Saved) return Failed("ثبت حساب ممکن نشد؛ یکتایی نام کاربری و سقف ۱۰۰ حساب نمونه را بررسی کنید.");
        data.Members.Add(new() { Id = id, AccountId = accountId, PersonnelCode = item.Input.PersonnelCode,
            FirstName = item.Input.FirstName, LastName = item.Input.LastName, Email = item.Input.Email,
            InitialShareRials = item.Share, Version = 1, CreatedAtUtc = time.GetUtcNow() });
        AddInitialEvidence(id, item);
        return new(true, "عضو و حساب متصل ثبت شدند. سهم اولیه پرداخت محسوب نمی‌شود و موجودی پیشنهادی تا تأیید مدیر مالی اثری ندارد.", id);
    }
    private void EnrichExisting(Guid id, ValidatedMember item)
    {
        var member = data.Members.Single(x => x.Id == id);
        foreach (var field in new[] { "PersonnelCode", "Email" })
        {
            var old = field == "PersonnelCode" ? member.PersonnelCode : member.Email;
            var next = field == "PersonnelCode" ? item.Input.PersonnelCode : item.Input.Email;
            if (old.Length > 0 || next.Length == 0) continue;
            if (field == "PersonnelCode") member.PersonnelCode = next; else member.Email = next;
            data.ProfileChanges.Add(new(Guid.NewGuid(), id, accounts.Current!.Id, field, old, next, time.GetUtcNow()));
        }
        member.Version++;
        AddInitialEvidence(id, item);
    }
    private void AddInitialEvidence(Guid id, ValidatedMember item)
    {
        shares.RecordRegistration(id, item.Share);
        if (item.Membership is not null && !data.MembershipEvidence.Any(x => x.MemberId == id && x.StartedOn.HasValue))
            data.MembershipEvidence.Add(new(Guid.NewGuid(), id, accounts.Current!.Id, "MembershipDateRecorded", item.Membership, "ثبت از فرم یا فایل نمونه", time.GetUtcNow()));
        if (item.Opening is { } amount) data.OpeningProposals.Add(new(Guid.NewGuid(), id, amount, accounts.Current!.Id, time.GetUtcNow()));
    }
    private MemberView View(CourseMember member)
    {
        var account = accountStore.Data.Accounts.Single(x => x.Id == member.AccountId);
        return new(member.Id, member.AccountId, member.PersonnelCode, member.FirstName, member.LastName,
            account.UserName, member.Email, account.IsActive, account.RequiresPasswordChange, member.InitialShareRials, member.Version, member.CreatedAtUtc);
    }
    public static string FieldTitle(string field) => field switch { "PersonnelCode" => "کد پرسنلی", "FirstName" => "نام", "LastName" => "نام خانوادگی", "Email" => "ایمیل", "UserName" => "نام کاربری", _ => "اطلاعات پرونده" };
    private static MemberResult Failed(string message) => new(false, message);
    private sealed record ValidatedMember(MemberInput Input, DateOnly? Membership, long Share, long? Opening, Guid? ExistingId);
}
