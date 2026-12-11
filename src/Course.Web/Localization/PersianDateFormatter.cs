using System.Globalization;

namespace UniversityLoanFund.Web.Localization;

public static class PersianDateFormatter
{
    private static readonly TimeZoneInfo Tehran = ResolveTehran();

    public static string Format(DateOnly date)
    {
        var value = PersianDateConverter.FromDateOnly(date);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{value.Year:0000}/{value.Month:00}/{value.Day:00}");
    }

    public static string FormatTehran(DateTimeOffset instant) =>
        Format(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Tehran).DateTime));

    private static TimeZoneInfo ResolveTehran()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Iran Standard Time"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran"); }
    }
}
