using System.Globalization;

namespace UniversityLoanFund.Domain.Loans;

public static class CourseLoanRules
{
    public const long MinimumAmountRials = 10_000_000;
    public static bool IsAllowedAmount(long amountRials, long ceilingRials) => amountRials >= MinimumAmountRials && amountRials <= ceilingRials;
    public static int CalculateInstallmentCount(long requestedAmountRials, long applicableLoanCeilingRials)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(applicableLoanCeilingRials);
        if (!IsAllowedAmount(requestedAmountRials, applicableLoanCeilingRials)) throw new ArgumentOutOfRangeException(nameof(requestedAmountRials));
        return (int)decimal.Ceiling(12m + 12m * (1m - requestedAmountRials / (decimal)applicableLoanCeilingRials));
    }
    public static DateOnly AfterCompleteMonths(DateOnly eventDate, int completeMonths)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(completeMonths);
        var calendar = new PersianCalendar(); var value = eventDate.ToDateTime(TimeOnly.MinValue);
        var first = calendar.ToDateTime(calendar.GetYear(value), calendar.GetMonth(value), 1, 0, 0, 0, 0);
        return DateOnly.FromDateTime(calendar.AddMonths(first, checked(completeMonths + 1)));
    }
    public static (long RegularAmountRials, long FinalAmountRials) SplitAmounts(long principalRials, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(principalRials);
        if (count is < 1 or > 120 || principalRials < count) throw new ArgumentOutOfRangeException(nameof(count));
        var regular = principalRials / count;
        return (regular, checked(principalRials - regular * (count - 1)));
    }
}
