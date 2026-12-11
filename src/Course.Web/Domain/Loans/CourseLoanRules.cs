using System.Globalization;

namespace UniversityLoanFund.Domain.Loans;

public static class CourseLoanRules
{
    public static DateOnly FirstDueDate(DateOnly disbursementDate, int processingDay)
    {
        if (processingDay is < 1 or > 29) throw new ArgumentOutOfRangeException(nameof(processingDay));
        var calendar = new PersianCalendar(); var date = disbursementDate.ToDateTime(TimeOnly.MinValue);
        var year = calendar.GetYear(date); var month = calendar.GetMonth(date);
        var due = DateOnly.FromDateTime(calendar.ToDateTime(year, month, processingDay, 0, 0, 0, 0));
        if (disbursementDate <= due) return due;
        if (month == 12) { year++; month = 1; } else month++;
        return DateOnly.FromDateTime(calendar.ToDateTime(year, month, processingDay, 0, 0, 0, 0));
    }
    public static IReadOnlyList<CourseLoanInstallment> GenerateSchedule(Guid loanId, long principal, int count, DateOnly disbursementDate, int processingDay)
    {
        var split = SplitAmounts(principal, count); var first = FirstDueDate(disbursementDate, processingDay);
        var calendar = new PersianCalendar(); var value = first.ToDateTime(TimeOnly.MinValue);
        var result = new List<CourseLoanInstallment>(count);
        for (var index = 0; index < count; index++) result.Add(new(Guid.NewGuid(), loanId, index + 1,
            index == count - 1 ? split.FinalAmountRials : split.RegularAmountRials,
            DateOnly.FromDateTime(calendar.AddMonths(value, index))));
        if (result.Sum(x => x.AmountRials) != principal) throw new InvalidOperationException("Schedule sum mismatch.");
        return result;
    }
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
