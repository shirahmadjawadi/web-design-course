using System.Globalization;

namespace UniversityLoanFund.Web.Localization;

public static class PersianDateConverter
{
    public static bool TryConvert(PersianDateInputValue value, out DateOnly date)
    {
        date = default;
        if (value.Year is null || value.Month is null || value.Day is null)
        {
            return false;
        }

        try
        {
            var converted = new PersianCalendar().ToDateTime(
                value.Year.Value, value.Month.Value, value.Day.Value, 0, 0, 0, 0);
            date = DateOnly.FromDateTime(converted);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    public static PersianDateInputValue FromDateOnly(DateOnly date)
    {
        var calendar = new PersianCalendar();
        var value = date.ToDateTime(TimeOnly.MinValue);
        return new()
        {
            Year = calendar.GetYear(value),
            Month = calendar.GetMonth(value),
            Day = calendar.GetDayOfMonth(value)
        };
    }
}
