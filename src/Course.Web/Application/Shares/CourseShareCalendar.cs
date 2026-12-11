using System.Globalization;

namespace UniversityLoanFund.Application.Shares;

public static class CourseShareCalendar
{
    // Keep approval scheduling aligned with the existing monthly-share calendar rule.
    public static DateOnly FirstDayOfNextPersianMonth(DateOnly date)
    {
        var calendar = new PersianCalendar(); var value = date.ToDateTime(TimeOnly.MinValue);
        var year = calendar.GetYear(value); var month = calendar.GetMonth(value) + 1;
        if (month == 13) { year++; month = 1; }
        return DateOnly.FromDateTime(calendar.ToDateTime(year, month, 1, 0, 0, 0, 0));
    }
}
