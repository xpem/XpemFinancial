using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Model.DTO;
using Service.Planning;
using Xunit;

namespace RecurringTests.PlanningTests;

[Trait("Feature", "distribution")]
public class MoneyDistributionTests
{
    [Fact]
    public void Calculate_TargetsAreOneMonthInCheckingAndNMonthsInReserve()
    {
        MoneyDistributionResult result = MoneyDistribution.Calculate(2_000m, 5_000m, 3_000m, 6);

        Assert.Equal(3_000m, result.CheckingTarget);
        Assert.Equal(18_000m, result.ReserveTarget);
    }

    [Fact]
    public void Calculate_ReserveBelowTarget_ReportsWhatIsMissing()
    {
        MoneyDistributionResult result = MoneyDistribution.Calculate(3_000m, 5_000m, 3_000m, 6);

        Assert.Equal(13_000m, result.ReserveMissing);
        Assert.Equal(0m, result.Surplus);
    }

    [Fact]
    public void Calculate_CheckingExcess_CanCompleteTheReserve()
    {
        // 10.000 na corrente, 3.000 bastam: sobram 7.000, e a reserva precisa de 13.000
        MoneyDistributionResult result = MoneyDistribution.Calculate(10_000m, 5_000m, 3_000m, 6);

        Assert.Equal(7_000m, result.CheckingExcess);
        Assert.Equal(7_000m, result.MovableToReserve);
        Assert.Equal(0m, result.Surplus);
    }

    [Fact]
    public void Calculate_ReserveComplete_RestOfCheckingExcessIsSurplus()
    {
        // reserva a 1.000 da meta; sobram 7.000 na corrente: 1.000 completam, 6.000 são excedente
        MoneyDistributionResult result = MoneyDistribution.Calculate(10_000m, 17_000m, 3_000m, 6);

        Assert.Equal(1_000m, result.ReserveMissing);
        Assert.Equal(1_000m, result.MovableToReserve);
        Assert.Equal(6_000m, result.Surplus);
    }

    [Fact]
    public void Calculate_ReserveAboveTarget_ExcessIsSurplus()
    {
        MoneyDistributionResult result = MoneyDistribution.Calculate(3_000m, 25_000m, 3_000m, 6);

        Assert.Equal(0m, result.ReserveMissing);
        Assert.Equal(7_000m, result.Surplus);
    }

    [Fact]
    public void Calculate_CheckingBelowOneMonth_ReportsTheShortfall()
    {
        MoneyDistributionResult result = MoneyDistribution.Calculate(1_000m, 20_000m, 3_000m, 6);

        Assert.Equal(2_000m, result.CheckingShort);
        Assert.Equal(0m, result.CheckingExcess);
    }

    [Fact]
    public void Calculate_NegativeBalancesAndExpense_AreTreatedAsZero()
    {
        MoneyDistributionResult result = MoneyDistribution.Calculate(-500m, -100m, -3_000m, 6);

        Assert.Equal(0m, result.CheckingBalance);
        Assert.Equal(0m, result.ReserveBalance);
        Assert.Equal(0m, result.ReserveTarget);
        Assert.Equal(0m, result.Surplus);
    }

    [Fact]
    public void Calculate_MonthsOutsideTheRange_AreClamped()
    {
        Assert.Equal(1_000m, MoneyDistribution.Calculate(0m, 0m, 1_000m, 0).ReserveTarget);
        Assert.Equal(24_000m, MoneyDistribution.Calculate(0m, 0m, 1_000m, 99).ReserveTarget);
    }

    [Fact]
    public void SumByType_UsesOnlyActiveAccountsIncludedInTheGeneralBalance()
    {
        List<AccountDTO> accounts =
        [
            Account(AccountType.Checking, 1_000m),
            Account(AccountType.Checking, 500m, isActive: false),
            Account(AccountType.Checking, 700m, includeInGeneral: false),
            Account(AccountType.Savings, 4_000m),
            Account(AccountType.Benefits, 900m),
        ];

        Assert.Equal(1_000m, MoneyDistribution.SumByType(accounts, AccountType.Checking));
        Assert.Equal(4_000m, MoneyDistribution.SumByType(accounts, AccountType.Savings));
        Assert.Equal(0m, MoneyDistribution.SumByType(accounts, AccountType.Benefits));
    }

    private static Gen<(decimal Checking, decimal Reserve, decimal Expense, int Months)> Inputs()
        => Gen.Choose(0, 20_000_000).SelectMany(checking =>
           Gen.Choose(0, 20_000_000).SelectMany(reserve =>
           Gen.Choose(0, 2_000_000).SelectMany(expense =>
           Gen.Choose(1, 24).Select(months => (checking / 100m, reserve / 100m, expense / 100m, months)))));

    /// <summary>Nenhum valor calculado é negativo, e a sobra movida nunca passa do que há ou do que falta.</summary>
    [Property(MaxTest = 200)]
    [Trait("Property", "1")]
    public Property AllAmountsAreNonNegative_AndMovableIsBoundedByBothSides()
        => Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            MoneyDistributionResult r = MoneyDistribution.Calculate(input.Checking, input.Reserve, input.Expense, input.Months);

            bool nonNegative = new[]
            {
                r.CheckingExcess, r.CheckingShort, r.ReserveMissing, r.MovableToReserve, r.Surplus,
            }.All(v => v >= 0);

            return (nonNegative && r.MovableToReserve <= r.CheckingExcess && r.MovableToReserve <= r.ReserveMissing)
                .Label("amounts are non-negative and movable is bounded");
        });

    /// <summary>
    /// Nada se perde: o dinheiro total é o que cobre as duas metas, mais o que se moveria da conta corrente
    /// para completar a reserva, mais o excedente.
    /// </summary>
    [Property(MaxTest = 200)]
    [Trait("Property", "2")]
    public Property Money_IsConserved()
        => Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            MoneyDistributionResult r = MoneyDistribution.Calculate(input.Checking, input.Reserve, input.Expense, input.Months);

            decimal covered = r.CheckingTarget - r.CheckingShort + (r.ReserveTarget - r.ReserveMissing);
            return (r.Total == covered + r.MovableToReserve + r.Surplus)
                .Label($"total {r.Total} should equal covered {covered} + movable {r.MovableToReserve} + surplus {r.Surplus}");
        });

    /// <summary>Só há excedente quando a reserva já pode ser completada: nunca sobra enquanto ela ainda aceitaria dinheiro.</summary>
    [Property(MaxTest = 200)]
    [Trait("Property", "3")]
    public Property Surplus_OnlyExistsOnceTheReserveCanBeCompleted()
        => Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            MoneyDistributionResult r = MoneyDistribution.Calculate(input.Checking, input.Reserve, input.Expense, input.Months);

            return (r.Surplus == 0 || r.MovableToReserve == r.ReserveMissing)
                .Label("surplus requires the reserve to be fully fundable");
        });

    /// <summary>Uma reserva maior com o mesmo resto nunca aumenta o que falta nela.</summary>
    [Property(MaxTest = 200)]
    [Trait("Property", "4")]
    public Property MoreReserve_NeverIncreasesWhatIsMissing()
        => Prop.ForAll(Inputs().ToArbitrary(), Gen.Choose(0, 1_000_000).ToArbitrary(), (input, extraCents) =>
        {
            MoneyDistributionResult before = MoneyDistribution.Calculate(input.Checking, input.Reserve, input.Expense, input.Months);
            MoneyDistributionResult after = MoneyDistribution.Calculate(input.Checking, input.Reserve + extraCents / 100m, input.Expense, input.Months);

            return (after.ReserveMissing <= before.ReserveMissing).Label("reserve missing never grows");
        });

    private static AccountDTO Account(AccountType type, decimal balance, bool isActive = true, bool includeInGeneral = true)
        => new()
        {
            UserId = 1,
            Name = type.ToString(),
            Type = type,
            CurrentBalance = balance,
            IsActive = isActive,
            IncludeInGeneralBalance = includeInGeneral,
        };
}
