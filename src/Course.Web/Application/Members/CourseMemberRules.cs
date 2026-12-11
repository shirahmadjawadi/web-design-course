using System.Globalization;
using System.Net.Mail;
using System.Text;

namespace UniversityLoanFund.Application.Members;

public static class CourseMemberRules
{
    public const int PersonnelCodeMaxLength = 32;
    public const int EmailMaxLength = 254;
    public const int NameMaxLength = 100;
    public const int MinimumMembershipYear = 1300;
    public static string NormalizeDigitsAndLetters(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(character switch
            {
                >= '\u06F0' and <= '\u06F9' => (char)('0' + character - '\u06F0'),
                >= '\u0660' and <= '\u0669' => (char)('0' + character - '\u0660'),
                '\u064A' => '\u06CC',
                '\u0643' => '\u06A9',
                _ => character
            });
        }
        return builder.ToString();
    }

    public static string NormalizeSpaces(string value) =>
        string.Join(' ', value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static MemberValidationValue NormalizePersonnelCode(string? value, bool required = true)
    {
        var normalized = NormalizeDigitsAndLetters(value?.Trim() ?? string.Empty);
        if (normalized.Length == 0) return required ? MemberValidationValue.Error("Employee.PersonnelCode.Required") : MemberValidationValue.Success(string.Empty);
        if (normalized.Length > PersonnelCodeMaxLength) return MemberValidationValue.Error("Employee.PersonnelCode.TooLong");
        if (normalized.Any(character => character is < '0' or > '9')) return MemberValidationValue.Error("Employee.PersonnelCode.Invalid");
        return MemberValidationValue.Success(normalized);
    }

    public static MemberValidationValue NormalizeEmail(string? value)
    {
        var display = value?.Trim() ?? string.Empty;
        if (display.Length == 0) return MemberValidationValue.Success(string.Empty, string.Empty);
        if (display.Length > EmailMaxLength || display.Any(char.IsControl)) return MemberValidationValue.Error("Employee.Email.Invalid");
        try
        {
            var address = new MailAddress(display);
            if (!string.Equals(address.Address, display, StringComparison.OrdinalIgnoreCase)) return MemberValidationValue.Error("Employee.Email.Invalid");
        }
        catch (FormatException) { return MemberValidationValue.Error("Employee.Email.Invalid"); }
        return MemberValidationValue.Success(display, display.ToUpperInvariant());
    }

    public static MemberValidationValue NormalizePersianName(string? value, string field)
    {
        var normalized = NormalizeSpaces(NormalizeDigitsAndLetters(value ?? string.Empty));
        if (normalized.Length == 0) return MemberValidationValue.Error($"Employee.{field}.Required");
        if (normalized.Length > NameMaxLength) return MemberValidationValue.Error($"Employee.{field}.TooLong");
        foreach (var character in normalized)
        {
            if (character is ' ' or '\u200C') continue;
            var category = char.GetUnicodeCategory(character);
            var isPersian = (character >= '\u0600' && character <= '\u06FF') ||
                            (character >= '\u0750' && character <= '\u077F');
            if (!isPersian || category is not (UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
                    or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter))
                return MemberValidationValue.Error($"Employee.{field}.Invalid");
        }
        return MemberValidationValue.Success(normalized);
    }

    public static MemberValidationValue ParseSolarHijriMembershipDate(string? yearText, string? monthText, string? dayText, DateOnly today)
    {
        var values = new[] { yearText, monthText, dayText }.Select(x => NormalizeDigitsAndLetters(x?.Trim() ?? "")).ToArray();
        if (values.All(string.IsNullOrEmpty)) return MemberValidationValue.Success(string.Empty);
        if (values.Any(string.IsNullOrEmpty)) return MemberValidationValue.Error("EmployeeImport.MembershipDate.Partial");
        if (!int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
            !int.TryParse(values[1], NumberStyles.None, CultureInfo.InvariantCulture, out var month) ||
            !int.TryParse(values[2], NumberStyles.None, CultureInfo.InvariantCulture, out var day) ||
            year < MinimumMembershipYear || month is < 1 or > 12)
            return MemberValidationValue.Error("EmployeeImport.MembershipDate.Invalid");
        try
        {
            var calendar = new PersianCalendar();
            if (day < 1 || day > calendar.GetDaysInMonth(year, month)) return MemberValidationValue.Error("EmployeeImport.MembershipDate.Invalid");
            var date = DateOnly.FromDateTime(calendar.ToDateTime(year, month, day, 0, 0, 0, 0));
            return date > today ? MemberValidationValue.Error("EmployeeImport.MembershipDate.Future") : MemberValidationValue.Success(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        catch (ArgumentOutOfRangeException) { return MemberValidationValue.Error("EmployeeImport.MembershipDate.Invalid"); }
    }

    public static MemberValidationValue ParseMonthlyShare(string? input)
    {
        var normalized = NormalizeDigitsAndLetters(input?.Trim() ?? "").Replace(",", "").Replace("٬", "");
        if (normalized.Length == 0) return MemberValidationValue.Success(string.Empty);
        return long.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            ? MemberValidationValue.Success(amount.ToString(CultureInfo.InvariantCulture))
            : MemberValidationValue.Error("Employee.MonthlyShare.Invalid");
    }

    public static MemberValidationValue ParseOpeningBalance(string? input)
    {
        var normalized = NormalizeDigitsAndLetters(input?.Trim() ?? "");
        if (normalized.Length == 0 || normalized == "0") return MemberValidationValue.Success(string.Empty);
        return long.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0
            ? MemberValidationValue.Success(amount.ToString(CultureInfo.InvariantCulture))
            : MemberValidationValue.Error("EmployeeImport.OpeningBalance.Invalid");
    }
}
public sealed record MemberValidationValue(bool IsValid, string Value, string? NormalizedValue, string? ErrorCode)
{
    public static MemberValidationValue Success(string value, string? normalized = null) => new(true, value, normalized ?? value, null);
    public static MemberValidationValue Error(string code) => new(false, string.Empty, null, code);
}
