using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Model.DTO;
using Service.Planning;
using Xunit;

namespace RecurringTests.PlanningTests;

[Trait("Feature", "runway")]
public class RunwayCalculatorTests
{
    [Fact]
    public void Calculate_ReserveDividedByMonthlyBurn()
    {
        // renda 5.000, perde 4.000 → sobra 1.000; gasto 4.000 → sai 3.000 por mês
        RunwayResult result = RunwayCalculator.Calculate(reserve: 18_000m, monthlyExpense: 4_000m, monthlyIncome: 5_000m, lostIncome: 4_000m);

        Assert.Equal(RunwayStatus.Consumed, result.Status);
        Assert.Equal(1_000m, result.RemainingIncome);
        Assert.Equal(3_000m, result.MonthlyBurn);
        Assert.Equal(6.0m, result.Months);
    }

    [Fact]
    public void Calculate_LowerExpenseExtendsTheRunway()
    {
        RunwayResult result = RunwayCalculator.Calculate(18_000m, 3_000m, 5_000m, 4_000m);

        Assert.Equal(9.0m, result.Months);
    }

    [Fact]
    public void Calculate_RemainingIncomeCoversExpense_ReserveIsNotConsumed()
    {
        RunwayResult result = RunwayCalculator.Calculate(18_000m, 4_000m, 5_000m, 1_000m);

        Assert.Equal(RunwayStatus.NotConsumed, result.Status);
        Assert.Null(result.Months);
        Assert.Equal(0m, result.MonthlyBurn);
    }

    [Fact]
    public void Calculate_RoundsDownToOneDecimal()
    {
        // 1.000 / 300 = 3,333...
        RunwayResult result = RunwayCalculator.Calculate(1_000m, 300m, 0m, 0m);

        Assert.Equal(3.3m, result.Months);
    }

    [Fact]
    public void Calculate_NoReserve_LastsZeroMonths()
    {
        RunwayResult result = RunwayCalculator.Calculate(0m, 3_000m, 0m, 0m);

        Assert.Equal(RunwayStatus.Consumed, result.Status);
        Assert.Equal(0m, result.Months);
    }

    [Fact]
    public void Calculate_LostIncomeLargerThanIncome_LeavesNoNegativeIncome()
    {
        RunwayResult result = RunwayCalculator.Calculate(9_000m, 3_000m, 2_000m, 5_000m);

        Assert.Equal(0m, result.RemainingIncome);
        Assert.Equal(3.0m, result.Months);
    }

    [Fact]
    public void Calculate_NegativeInputs_AreTreatedAsZero()
    {
        RunwayResult result = RunwayCalculator.Calculate(-500m, 1_000m, -200m, -100m);

        Assert.Equal(0m, result.Reserve);
        Assert.Equal(0m, result.RemainingIncome);
        Assert.Equal(0m, result.Months);
    }

    [Fact]
    public void ProjectBalance_FallsByTheBurnEachMonthAndStopsAtZero()
    {
        IReadOnlyList<decimal> balance = RunwayCalculator.ProjectBalance(reserve: 7_000m, monthlyBurn: 3_000m, months: 4);

        Assert.Equal([7_000m, 4_000m, 1_000m, 0m, 0m], balance);
    }

    [Fact]
    public void ProjectBalance_WithoutBurn_StaysAtTheReserve()
    {
        IReadOnlyList<decimal> balance = RunwayCalculator.ProjectBalance(5_000m, 0m, 12);

        Assert.Equal(13, balance.Count);
        Assert.All(balance, value => Assert.Equal(5_000m, value));
    }

    [Fact]
    public void ProjectBalance_NegativeInputs_AreTreatedAsZero()
    {
        Assert.Equal([0m, 0m, 0m], RunwayCalculator.ProjectBalance(-100m, 50m, 2));
        Assert.Equal([100m, 100m], RunwayCalculator.ProjectBalance(100m, -50m, 1));
    }

    /// <summary>A curva nunca sobe, nunca fica negativa e começa na reserva.</summary>
    [Property(MaxTest = 100)]
    [Trait("Property", "4")]
    public Property ProjectBalance_StartsAtTheReserveAndNeverRises()
    {
        return Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            decimal burn = Math.Max(input.Expense - input.Income, 0);
            IReadOnlyList<decimal> balance = RunwayCalculator.ProjectBalance(input.Reserve, burn, 12);

            bool nonIncreasing = Enumerable.Range(1, 12).All(i => balance[i] <= balance[i - 1]);

            return (balance.Count == 13 && balance[0] == input.Reserve && nonIncreasing && balance.All(v => v >= 0))
                .Label("13 points, starts at the reserve, never rises, never negative");
        });
    }

    /// <summary>A curva e o número de meses contam a mesma história: ainda há dinheiro em todo mês anterior ao fim do fôlego.</summary>
    [Property(MaxTest = 100)]
    [Trait("Property", "5")]
    public Property ProjectBalance_HasMoneyInEveryMonthBeforeTheRunwayEnds()
    {
        return Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            RunwayResult result = RunwayCalculator.Calculate(input.Reserve, input.Expense, input.Income, input.Lost);
            if (result.Status == RunwayStatus.NotConsumed) return true.ToProperty();

            IReadOnlyList<decimal> balance = RunwayCalculator.ProjectBalance(result.Reserve, result.MonthlyBurn, 12);

            return Enumerable.Range(0, 13)
                .Where(month => month < result.Months!.Value)
                .All(month => balance[month] > 0)
                .Label($"balance should be positive in every month before {result.Months}");
        });
    }

    [Fact]
    public void SumReserve_CountsOnlyActiveSavingsIncludedInGeneralBalance()
    {
        List<AccountDTO> accounts =
        [
            Account(AccountType.Savings, 10_000m),
            Account(AccountType.Savings, 2_500m),
            Account(AccountType.Savings, 700m, isActive: false),
            Account(AccountType.Savings, 900m, includeInGeneralBalance: false),
            Account(AccountType.Checking, 4_000m),
            Account(AccountType.Benefits, 600m),
        ];

        Assert.Equal(12_500m, RunwayCalculator.SumReserve(accounts));
    }

    [Fact]
    public void SumReserve_AllBalance_CountsEveryAccountExceptBenefitsAndExcluded()
    {
        List<AccountDTO> accounts =
        [
            Account(AccountType.Savings, 10_000m),
            Account(AccountType.Checking, 4_000m),
            Account(AccountType.Checking, 300m, isActive: false),
            Account(AccountType.Checking, 800m, includeInGeneralBalance: false),
            Account(AccountType.Benefits, 600m),
        ];

        Assert.Equal(14_000m, RunwayCalculator.SumReserve(accounts, includeAllBalance: true));
    }

    [Fact]
    public void SumReserve_SingleCheckingAccount_IsZeroByDefaultAndFullBalanceWhenAskedFor()
    {
        List<AccountDTO> accounts = [Account(AccountType.Checking, 7_500m)];

        Assert.Equal(0m, RunwayCalculator.SumReserve(accounts));
        Assert.Equal(7_500m, RunwayCalculator.SumReserve(accounts, includeAllBalance: true));
    }

    [Fact]
    public void HasSavingsAccount_OnlyCountsActiveSavingsIncludedInGeneralBalance()
    {
        Assert.False(RunwayCalculator.HasSavingsAccount([Account(AccountType.Checking, 100m)]));
        Assert.False(RunwayCalculator.HasSavingsAccount([Account(AccountType.Savings, 100m, isActive: false)]));
        Assert.False(RunwayCalculator.HasSavingsAccount([Account(AccountType.Savings, 100m, includeInGeneralBalance: false)]));
        Assert.True(RunwayCalculator.HasSavingsAccount([Account(AccountType.Checking, 100m), Account(AccountType.Savings, 0m)]));
    }

    [Fact]
    public void SumReserve_NoAccounts_IsZero()
        => Assert.Equal(0m, RunwayCalculator.SumReserve([]));

    /// <summary>O fôlego nunca promete mais tempo do que a reserva realmente dá.</summary>
    [Property(MaxTest = 100)]
    [Trait("Property", "1")]
    public Property Months_NeverOverstateTheReserve()
    {
        return Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            RunwayResult result = RunwayCalculator.Calculate(input.Reserve, input.Expense, input.Income, input.Lost);

            if (result.Status == RunwayStatus.NotConsumed)
                return (result.Months is null && result.MonthlyBurn == 0).Label("not consumed has no months");

            return (result.Months!.Value * result.MonthlyBurn <= result.Reserve)
                .Label($"months {result.Months} × burn {result.MonthlyBurn} should not exceed reserve {result.Reserve}");
        });
    }

    /// <summary>Mais reserva nunca reduz o fôlego.</summary>
    [Property(MaxTest = 100)]
    [Trait("Property", "2")]
    public Property MoreReserve_NeverShortensTheRunway()
    {
        return Prop.ForAll(Inputs().ToArbitrary(), Gen.Choose(0, 5_000_000).ToArbitrary(), (input, extraCents) =>
        {
            RunwayResult before = RunwayCalculator.Calculate(input.Reserve, input.Expense, input.Income, input.Lost);
            RunwayResult after = RunwayCalculator.Calculate(input.Reserve + extraCents / 100m, input.Expense, input.Income, input.Lost);

            if (before.Status == RunwayStatus.NotConsumed)
                return (after.Status == RunwayStatus.NotConsumed).Label("still not consumed");

            return (after.Months >= before.Months).Label($"{after.Months} should be >= {before.Months}");
        });
    }

    /// <summary>Perder uma renda maior nunca aumenta o fôlego.</summary>
    [Property(MaxTest = 100)]
    [Trait("Property", "3")]
    public Property LosingMoreIncome_NeverLengthensTheRunway()
    {
        return Prop.ForAll(Inputs().ToArbitrary(), Gen.Choose(0, 5_000_000).ToArbitrary(), (input, extraCents) =>
        {
            RunwayResult before = RunwayCalculator.Calculate(input.Reserve, input.Expense, input.Income, input.Lost);
            RunwayResult after = RunwayCalculator.Calculate(input.Reserve, input.Expense, input.Income, input.Lost + extraCents / 100m);

            if (after.Status == RunwayStatus.NotConsumed)
                return (before.Status == RunwayStatus.NotConsumed).Label("could not have been consumed before");

            return (before.Status == RunwayStatus.NotConsumed || after.Months <= before.Months)
                .Label($"{after.Months} should be <= {before.Months}");
        });
    }

    private static Gen<(decimal Reserve, decimal Expense, decimal Income, decimal Lost)> Inputs()
        => from reserve in Gen.Choose(0, 100_000_000)
           from expense in Gen.Choose(0, 1_000_000)
           from income in Gen.Choose(0, 1_000_000)
           from lost in Gen.Choose(0, 1_000_000)
           select (reserve / 100m, expense / 100m, income / 100m, lost / 100m);

    private static AccountDTO Account(AccountType type, decimal balance, bool isActive = true, bool includeInGeneralBalance = true)
        => new()
        {
            Name = type.ToString(),
            UserId = 1,
            Type = type,
            CurrentBalance = balance,
            IsActive = isActive,
            IncludeInGeneralBalance = includeInGeneralBalance,
        };
}
