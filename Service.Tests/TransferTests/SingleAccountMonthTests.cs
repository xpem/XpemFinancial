using ApiRepo;
using Microsoft.EntityFrameworkCore;
using Model.DTO;
using NSubstitute;
using Repo;
using Service.Account;
using Service.Transaction;
using Xunit;

namespace RecurringTests.TransferTests;

/// <summary>
/// Month total of a single account and the accounts offered when editing a transaction.
/// </summary>
public class SingleAccountMonthTests
{
    private const int Origin = 1, Destination = 2, Deactivated = 3, OtherDeactivated = 4;
    private static readonly DateTime Month = new(2026, 12, 1);

    private static AccountDTO Account(int id, bool active = true) => new()
    {
        Id = id, AccountId = Guid.NewGuid(), Name = $"Account {id}", IsActive = active, UserId = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static TransactionDTO Transaction(TransactionType type, int account, int? destination, decimal amount) => new()
    {
        TransactionId = Guid.NewGuid(), Description = type.ToString(), UserId = 1, Type = type, Amount = amount, AccountId = account,
        DestinationAccountId = destination, Date = Month.AddDays(9), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static async Task<IDbContextFactory<DbCtx>> CreateAsync()
    {
        var factory = await TransferGenerators.CreateSeededFactory(
            Account(Origin), Account(Destination), Account(Deactivated, active: false), Account(OtherDeactivated, active: false));
        using var db = await factory.CreateDbContextAsync();
        db.Transaction.AddRange(
            Transaction(TransactionType.Income, Origin, null, 500m),
            Transaction(TransactionType.Transfer, Origin, Destination, -100m),
            Transaction(TransactionType.Transfer, Destination, Origin, -20m),
            Transaction(TransactionType.Expense, Destination, null, -30m));
        await db.SaveChangesAsync();
        return factory;
    }

    [Theory]
    [InlineData(Origin, 500, 0, -80)]
    [InlineData(Destination, 0, -30, 80)]
    public async Task SingleAccount_TotalIncludesTransfersAndMatchesNextMonthPreviousBalance(int account, int income, int expense, int transfers)
    {
        var repo = new TransactionRepo(await CreateAsync());

        var totals = MonthTotals.Calculate((await repo.GetByMonthYear(Month, account)).ToList(), singleAccount: true);

        Assert.Equal(new MonthTotals(income, expense, transfers, HasTransfers: true), totals);
        Assert.Equal(await repo.GetPreviousBalanceAsync(Month.AddMonths(1), account), totals.Income + totals.Expense + totals.Transfers);
    }

    [Fact]
    public async Task AllAccounts_TransfersCancelOut()
    {
        var repo = new TransactionRepo(await CreateAsync());

        var totals = MonthTotals.Calculate((await repo.GetByMonthYear(Month)).ToList(), singleAccount: false);

        Assert.Equal(new MonthTotals(500m, -30m, 0m, HasTransfers: false), totals);
    }

    [Fact]
    public async Task AllAccounts_PreviousBalanceIgnoresTransfersAndMatchesTheSumOfTheAccounts()
    {
        var repo = new TransactionRepo(await CreateAsync());
        var nextMonth = Month.AddMonths(1);

        var general = await repo.GetPreviousBalanceAsync(nextMonth);

        Assert.Equal(470m, general);
        Assert.Equal(await repo.GetPreviousBalanceAsync(nextMonth, Origin) + await repo.GetPreviousBalanceAsync(nextMonth, Destination), general);
    }

    [Fact]
    public async Task Selectable_IncludesOnlyTheDeactivatedAccountsInUse()
    {
        var service = new AccountService(
            new AccountRepo(await CreateAsync()), Substitute.For<ITransactionService>(),
            Substitute.For<IAccountApiRepo>(), Substitute.For<ISyncCursorRepo>());

        Assert.Equal([Origin, Destination], (await service.GetSelectableAsync(1, null, null)).Select(a => a.Id).Order());
        Assert.Equal([Origin, Destination, Deactivated], (await service.GetSelectableAsync(1, Deactivated, null)).Select(a => a.Id).Order());
        Assert.Equal([Origin, Destination, Deactivated], (await service.GetSelectableAsync(1, Origin, Deactivated)).Select(a => a.Id).Order());
    }
}
