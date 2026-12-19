using Model.DTO;
using Service.Planning;
using Xunit;

namespace RecurringTests.PlanningTests;

[Trait("Feature", "runway")]
public class MainIncomeSuggesterTests
{
    private static readonly DateTime FirstMonth = new(2026, 6, 1);

    [Fact]
    public void Suggest_SalaryThatRepeatsBeatsAOneOffBonusEvenIfTheBonusIsBigger()
    {
        List<TransactionDTO> incomes = [.. Monthly("Salário", 5_000m, months: 6), Income("Bônus", 12_000m, month: 2)];

        MainIncomeSuggestion? suggestion = MainIncomeSuggester.Suggest(incomes, closedMonthsWithData: 6);

        Assert.NotNull(suggestion);
        Assert.Equal("Salário", suggestion.Description);
        Assert.Equal(5_000m, suggestion.MonthlyAmount);
        Assert.Equal(6, suggestion.MonthsPresent);
    }

    [Fact]
    public void Suggest_SeveralPaymentsInTheSameMonthAreSummed()
    {
        List<TransactionDTO> incomes = [];
        for (int month = 0; month < 4; month++)
        {
            incomes.Add(Income("Salário", 2_500m, month, day: 5));
            incomes.Add(Income("Salário", 2_500m, month, day: 20));
        }

        MainIncomeSuggestion? suggestion = MainIncomeSuggester.Suggest(incomes, closedMonthsWithData: 4);

        Assert.Equal(5_000m, suggestion!.MonthlyAmount);
        Assert.Equal(4, suggestion.MonthsPresent);
    }

    [Fact]
    public void Suggest_GroupsDescriptionsIgnoringCaseAndSpaces()
    {
        List<TransactionDTO> incomes =
        [
            Income("Salário", 4_000m, 0),
            Income(" salário ", 4_000m, 1),
            Income("SALÁRIO", 4_000m, 2),
        ];

        MainIncomeSuggestion? suggestion = MainIncomeSuggester.Suggest(incomes, closedMonthsWithData: 3);

        Assert.Equal(3, suggestion!.MonthsPresent);
        Assert.Equal(4_000m, suggestion.MonthlyAmount);
    }

    [Fact]
    public void Suggest_UsesTheMedianSoOneUnusualMonthDoesNotMoveTheAmount()
    {
        List<TransactionDTO> incomes =
        [
            Income("Salário", 5_000m, 0),
            Income("Salário", 5_000m, 1),
            Income("Salário", 9_000m, 2),
            Income("Salário", 5_000m, 3),
            Income("Salário", 5_000m, 4),
        ];

        Assert.Equal(5_000m, MainIncomeSuggester.Suggest(incomes, 5)!.MonthlyAmount);
    }

    [Fact]
    public void Suggest_IncomeInLessThanHalfOfTheMonths_IsNotSuggested()
    {
        // 6 meses com dados: precisa aparecer em pelo menos 3
        List<TransactionDTO> incomes = [Income("Freela", 3_000m, 0), Income("Freela", 3_000m, 3)];

        Assert.Null(MainIncomeSuggester.Suggest(incomes, closedMonthsWithData: 6));
    }

    [Fact]
    public void Suggest_WithASingleMonthOfHistory_AcceptsThatMonth()
    {
        MainIncomeSuggestion? suggestion = MainIncomeSuggester.Suggest([Income("Salário", 4_000m, 0)], closedMonthsWithData: 1);

        Assert.Equal("Salário", suggestion!.Description);
    }

    [Fact]
    public void Suggest_IgnoresExpensesTransfersAndNonPositiveAmounts()
    {
        List<TransactionDTO> incomes =
        [
            Income("Aluguel", 1_500m, 0, type: TransactionType.Expense),
            Income("Entre contas", 3_000m, 0, type: TransactionType.Transfer),
            Income("Estorno", 0m, 0),
        ];

        Assert.Null(MainIncomeSuggester.Suggest(incomes, closedMonthsWithData: 1));
    }

    [Fact]
    public void Suggest_NoData_ReturnsNull()
    {
        Assert.Null(MainIncomeSuggester.Suggest([], closedMonthsWithData: 6));
        Assert.Null(MainIncomeSuggester.Suggest([Income("Salário", 4_000m, 0)], closedMonthsWithData: 0));
    }

    [Fact]
    public void Suggest_TieInAmount_PrefersTheOneThatRepeatsMore()
    {
        List<TransactionDTO> incomes = [.. Monthly("Aluguel recebido", 2_000m, months: 5), .. Monthly("Pensão", 2_000m, months: 3)];

        Assert.Equal("Aluguel recebido", MainIncomeSuggester.Suggest(incomes, 5)!.Description);
    }

    private static List<TransactionDTO> Monthly(string description, decimal amount, int months)
        => Enumerable.Range(0, months).Select(month => Income(description, amount, month)).ToList();

    private static TransactionDTO Income(string description, decimal amount, int month, int day = 10, TransactionType type = TransactionType.Income)
        => new()
        {
            TransactionId = Guid.NewGuid(),
            UserId = 1,
            Description = description,
            Date = FirstMonth.AddMonths(month).AddDays(day - 1),
            Amount = amount,
            Type = type,
            Repetition = Repetition.None,
            AccountId = 1,
            SyncStatus = TransactionSyncStatus.Pending,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
}
