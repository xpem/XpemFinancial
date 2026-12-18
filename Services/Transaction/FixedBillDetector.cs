using Model.DTO;
using System.Globalization;
using System.Text;

namespace Service.Transaction;

public enum FixedBillStatus
{
    /// <summary>The usual date is close (or just passed, still within the grace period).</summary>
    DueSoon,

    /// <summary>The usual date passed and nothing was recorded.</summary>
    Missing,
}

/// <summary>
/// A bill that usually shows up every month and has no record for the month of <paramref name="ExpectedDate"/>.
/// </summary>
/// <param name="Key">Normalized description, stable across months. Used to ignore the bill.</param>
/// <param name="Description">Description of the latest record, as typed by the user.</param>
/// <param name="TypicalAmount">Median of the past amounts, as a positive value.</param>
public sealed record FixedBillAlert(
    string Key,
    string Description,
    DateTime ExpectedDate,
    decimal TypicalAmount,
    FixedBillStatus Status);

/// <summary>
/// Finds bills paid by hand every month (energy, condo fee...) that were not recorded yet.
/// Recurring rules and installments are left out: they are created in advance, so they are never missing.
/// Pure computation over the local history; nothing is stored.
/// </summary>
public static class FixedBillDetector
{
    private const int HistoryMonths = 4;
    private const int MinMonthsPresent = 3;
    private const int DueSoonDays = 5;
    private const int GraceDays = 3;
    private const int DayTolerance = 6;

    private static readonly HashSet<string> IgnoredWords =
    [
        "de", "da", "do", "ref",
        "janeiro", "fevereiro", "marco", "abril", "maio", "junho",
        "julho", "agosto", "setembro", "outubro", "novembro", "dezembro",
        "jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez",
    ];

    /// <summary>Period of transactions <see cref="Detect"/> needs for a given day.</summary>
    public static (DateTime From, DateTime To) HistoryRange(DateTime today)
    {
        var firstDayOfMonth = new DateTime(today.Year, today.Month, 1);

        return (firstDayOfMonth.AddMonths(-(HistoryMonths + 2)), firstDayOfMonth.AddMonths(2).AddTicks(-1));
    }

    public static IReadOnlyList<FixedBillAlert> Detect(
        IEnumerable<TransactionDTO> transactions,
        DateTime today,
        IReadOnlySet<string>? ignoredKeys = null)
    {
        today = today.Date;

        return transactions
            .Where(t => t.Type == TransactionType.Expense
                        && !t.Inactive
                        && t.Repetition == Repetition.None
                        && t.RecurringRuleId is null)
            .GroupBy(t => NormalizeDescription(t.Description))
            .Where(g => g.Key.Length > 0 && ignoredKeys?.Contains(g.Key) != true)
            .SelectMany(g => DetectForBill(g.Key, g.OrderBy(t => t.Date).ToList(), today))
            .OrderBy(a => a.ExpectedDate)
            .ThenBy(a => a.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>"Condomínio - março/2026" and "condominio" are the same bill.</summary>
    public static string NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        var letters = new StringBuilder();

        foreach (char c in description.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;

            letters.Append(char.IsLetter(c) ? c : ' ');
        }

        return string.Join(' ', letters.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !IgnoredWords.Contains(word)));
    }

    private record Payment(DateTime Date, decimal Amount, int Month, int Offset);

    private static IEnumerable<FixedBillAlert> DetectForBill(string key, List<TransactionDTO> records, DateTime today)
    {
        if (records.Count < MinMonthsPresent)
            yield break;

        int anchorDay = CircularMeanDay(records.Select(t => t.Date.Day));
        var payments = AssignToMonths(records, anchorDay);
        int currentMonth = MonthIndex(today);

        // Previous month: what was left behind. Next month: bills due right after the turn of the month.
        for (int month = currentMonth - 1; month <= currentMonth + 1; month++)
        {
            if (payments.Any(p => p.Month == month))
                continue;

            var history = payments.Where(p => p.Month >= month - HistoryMonths && p.Month < month).ToList();

            // More than one payment a month (groceries, fuel) is not a bill.
            // One extra is accepted: a late payment next to the regular one.
            if (history.Count == 0 || history.Count > HistoryMonths + 1)
                continue;

            int typicalOffset = Median(history.Select(p => p.Offset));

            int regularMonths = history
                .Where(p => Math.Abs(p.Offset - typicalOffset) <= DayTolerance)
                .Select(p => p.Month)
                .Distinct()
                .Count();

            if (regularMonths < MinMonthsPresent)
                continue;

            DateTime expected = AnchorDate(month, anchorDay).AddDays(typicalOffset);

            if (expected > today.AddDays(DueSoonDays))
                continue;

            yield return new FixedBillAlert(
                key,
                records[^1].Description.Trim(),
                expected,
                Median(history.Select(p => Math.Abs(p.Amount))),
                today > expected.AddDays(GraceDays) ? FixedBillStatus.Missing : FixedBillStatus.DueSoon);
        }
    }

    /// <summary>
    /// Each payment belongs to the month whose usual date is closest, so a bill due around day 1
    /// and paid on the 30th counts for the following month.
    /// </summary>
    private static List<Payment> AssignToMonths(List<TransactionDTO> records, int anchorDay)
    {
        var payments = records.Select(t =>
        {
            DateTime date = t.Date.Date;
            int month = Enumerable.Range(MonthIndex(date) - 1, 3)
                .MinBy(m => Math.Abs((date - AnchorDate(m, anchorDay)).Days));

            return new Payment(date, t.Amount, month, (date - AnchorDate(month, anchorDay)).Days);
        }).ToList();

        int usualOffset = Median(payments.Select(p => p.Offset));

        // A payment far too early for its month, right after a month with none, is a late payment.
        for (int i = 0; i < payments.Count; i++)
        {
            Payment payment = payments[i];
            int previousMonth = payment.Month - 1;

            if (payment.Offset < usualOffset - DayTolerance
                && payments.Any(p => p.Month < previousMonth)
                && !payments.Any(p => p.Month == previousMonth))
            {
                payments[i] = payment with
                {
                    Month = previousMonth,
                    Offset = (payment.Date - AnchorDate(previousMonth, anchorDay)).Days,
                };
            }
        }

        return payments;
    }

    /// <summary>Average day of month treating the calendar as a circle, so 31 and 1 average to 1, not 16.</summary>
    private static int CircularMeanDay(IEnumerable<int> days)
    {
        const double Cycle = 31;
        var angles = days.Select(d => (d - 1) / Cycle * Math.Tau).ToList();
        double mean = Math.Atan2(angles.Sum(Math.Sin), angles.Sum(Math.Cos));

        if (mean < 0)
            mean += Math.Tau;

        return (int)Math.Round(mean / Math.Tau * Cycle) % (int)Cycle + 1;
    }

    private static int MonthIndex(DateTime date) => date.Year * 12 + date.Month - 1;

    private static DateTime AnchorDate(int monthIndex, int day)
    {
        int year = monthIndex / 12;
        int month = monthIndex % 12 + 1;

        return new DateTime(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
    }

    private static int Median(IEnumerable<int> values) => (int)Math.Round(Median(values.Select(v => (decimal)v)));

    private static decimal Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToList();
        int middle = sorted.Count / 2;

        return sorted.Count % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2m : sorted[middle];
    }
}
