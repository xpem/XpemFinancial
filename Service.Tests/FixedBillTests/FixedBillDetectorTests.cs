using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Model.DTO;
using Service.Transaction;
using Xunit;

namespace RecurringTests.FixedBillTests;

/// <summary>Detection of monthly bills paid by hand that were not recorded yet.</summary>
[Trait("Feature", "fixed-bills")]
public class FixedBillDetectorTests
{
    private static TransactionDTO Expense(string date, string description = "Condomínio", decimal amount = -450m) => new()
    {
        Description = description,
        Date = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture),
        Amount = amount,
        Type = TransactionType.Expense,
        UserId = 1,
    };

    private static List<TransactionDTO> Expenses(params string[] dates) => [.. dates.Select(d => Expense(d))];

    private static List<TransactionDTO> AugustToNovember() =>
        Expenses("2026-08-10", "2026-09-10", "2026-10-10", "2026-11-10");

    private static IReadOnlyList<FixedBillAlert> Detect(IEnumerable<TransactionDTO> transactions, string today) =>
        FixedBillDetector.Detect(transactions, DateTime.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void AfterUsualDate_WithoutRecord_IsMissing()
    {
        var alert = Assert.Single(Detect(AugustToNovember(), "2026-12-17"));

        Assert.Equal(FixedBillStatus.Missing, alert.Status);
        Assert.Equal(new DateTime(2026, 12, 10), alert.ExpectedDate);
        Assert.Equal(450m, alert.TypicalAmount);
        Assert.Equal("condominio", alert.Key);
    }

    [Theory]
    [InlineData("2026-12-05")]
    [InlineData("2026-12-13")]
    public void AroundUsualDate_IsDueSoon(string today) =>
        Assert.Equal(FixedBillStatus.DueSoon, Assert.Single(Detect(AugustToNovember(), today)).Status);

    [Fact]
    public void LongBeforeUsualDate_NoAlert() =>
        Assert.Empty(Detect(AugustToNovember(), "2026-12-01"));

    [Fact]
    public void RecordedThisMonth_EvenInTheFuture_NoAlert()
    {
        var transactions = AugustToNovember();
        transactions.Add(Expense("2026-12-12"));

        Assert.Empty(Detect(transactions, "2026-12-07"));
    }

    [Fact]
    public void DescriptionVariationsAndAmounts_AreOneBill()
    {
        TransactionDTO[] transactions =
        [
            Expense("2026-08-09", "Conta de Energia - agosto", -180m),
            Expense("2026-09-12", "conta energia 09/2026", -240m),
            Expense("2026-10-10", "CONTA DE ENERGIA", -200m),
            Expense("2026-11-11", "Conta de energia nov", -210m),
        ];

        var alert = Assert.Single(Detect(transactions, "2026-12-20"));

        Assert.Equal(205m, alert.TypicalAmount);
        Assert.Equal("Conta de energia nov", alert.Description);
    }

    [Fact]
    public void OnlyTwoMonthsOfHistory_NoAlert() =>
        Assert.Empty(Detect(Expenses("2026-10-10", "2026-11-10"), "2026-12-17"));

    [Fact]
    public void SeveralPurchasesPerMonth_NoAlert()
    {
        var groceries = Enumerable.Range(0, 16)
            .Select(week => Expense(new DateTime(2026, 8, 3).AddDays(week * 7).ToString("yyyy-MM-dd"), "Mercado"));

        Assert.Empty(Detect(groceries, "2026-12-17"));
    }

    [Fact]
    public void IrregularDays_NoAlert() =>
        Assert.Empty(Detect(Expenses("2026-08-02", "2026-09-19", "2026-10-09", "2026-11-27"), "2026-12-17"));

    [Theory]
    [InlineData("recurring")]
    [InlineData("installment")]
    [InlineData("income")]
    [InlineData("transfer")]
    [InlineData("inactive")]
    public void RecordsThatAreNotManualBills_AreLeftOut(string kind)
    {
        var transactions = AugustToNovember();

        foreach (var t in transactions)
        {
            switch (kind)
            {
                case "recurring": t.RecurringRuleId = Guid.NewGuid(); break;
                case "installment": t.Repetition = Repetition.Monthly; break;
                case "income": t.Type = TransactionType.Income; break;
                case "transfer": t.Type = TransactionType.Transfer; break;
                case "inactive": t.Inactive = true; break;
            }
        }

        Assert.Empty(Detect(transactions, "2026-12-17"));
    }

    [Fact]
    public void GapLastMonth_IsReported_EvenWithThisMonthRecorded()
    {
        var transactions = Expenses("2026-07-10", "2026-08-10", "2026-09-10", "2026-10-10", "2026-12-10");

        var alert = Assert.Single(Detect(transactions, "2026-12-17"));

        Assert.Equal(new DateTime(2026, 11, 10), alert.ExpectedDate);
        Assert.Equal(FixedBillStatus.Missing, alert.Status);
    }

    [Fact]
    public void LatePaymentOfLastMonth_DoesNotCoverThisMonth()
    {
        var transactions = Expenses("2026-08-10", "2026-09-10", "2026-10-10", "2026-12-01");

        var alert = Assert.Single(Detect(transactions, "2026-12-17"));

        Assert.Equal(new DateTime(2026, 12, 10), alert.ExpectedDate);
    }

    [Fact]
    public void PaidAroundTurnOfMonth_CountsForTheRightMonth()
    {
        // Due around day 1, sometimes paid at the end of the month before.
        var transactions = Expenses("2026-08-01", "2026-08-30", "2026-10-02", "2026-10-31");

        var alert = Assert.Single(Detect(transactions, "2026-12-09"));

        // One alert, around the turn from November to December.
        Assert.InRange(alert.ExpectedDate, new DateTime(2026, 11, 29), new DateTime(2026, 12, 2));
    }

    [Fact]
    public void BillDueEarlyNextMonth_IsDueSoonAtEndOfMonth()
    {
        var transactions = Expenses("2026-09-02", "2026-10-02", "2026-11-02", "2026-12-02");

        var alert = Assert.Single(Detect(transactions, "2026-12-29"));

        Assert.Equal(new DateTime(2027, 1, 2), alert.ExpectedDate);
        Assert.Equal(FixedBillStatus.DueSoon, alert.Status);
    }

    [Fact]
    public void HistoryAcrossYears_Works()
    {
        var transactions = Expenses("2026-10-15", "2026-11-15", "2026-12-15");

        var alert = Assert.Single(Detect(transactions, "2027-01-25"));

        Assert.Equal(new DateTime(2027, 1, 15), alert.ExpectedDate);
    }

    [Fact]
    public void Day31_InShortMonth_IsNotMissing()
    {
        var transactions = Expenses("2026-10-31", "2026-11-30", "2026-12-31", "2027-01-31", "2027-02-28");

        Assert.Empty(Detect(transactions, "2027-03-10"));
    }

    [Fact]
    public void IgnoredBill_NoAlert() =>
        Assert.Empty(FixedBillDetector.Detect(
            AugustToNovember(), new DateTime(2026, 12, 17), new HashSet<string> { "condominio" }));

    [Fact]
    public void HistoryRange_CoversSixMonthsBackAndTheNextMonth()
    {
        var (from, to) = FixedBillDetector.HistoryRange(new DateTime(2026, 12, 17));

        Assert.Equal(new DateTime(2026, 6, 1), from);
        Assert.Equal(new DateTime(2027, 1, 31), to.Date);
    }

    [Property(MaxTest = 200)]
    public Property PaidEveryMonthOnTheSameDay_NeverAlerts() =>
        Prop.ForAll(
            Gen.Choose(1, 31).ToArbitrary(),
            Gen.Choose(0, 800).ToArbitrary(),
            (day, todayOffset) =>
            {
                DateTime today = new DateTime(2026, 1, 1).AddDays(todayOffset);
                var month = new DateTime(today.Year, today.Month, 1);

                var transactions = Enumerable.Range(-6, 8)
                    .Select(i => month.AddMonths(i))
                    .Select(m => new DateTime(m.Year, m.Month, Math.Min(day, DateTime.DaysInMonth(m.Year, m.Month))))
                    .Select(d => Expense(d.ToString("yyyy-MM-dd")));

                return FixedBillDetector.Detect(transactions, today).Count == 0;
            });
}
