using Microsoft.EntityFrameworkCore;
using Model.DTO;
using Repo;
using Xunit;

namespace RecurringTests.TransferTests;

/// <summary>
/// Filtering the month by the destination account used to hide the transfers it received,
/// although they were already part of the account balance.
/// </summary>
public class IncomingTransferInMonthListTests
{
    private const int Origin = 1, Destination = 2, Unrelated = 3;
    private static readonly DateTime Month = new(2026, 12, 1);

    private static AccountDTO Account(int id) => new()
    {
        Id = id, AccountId = Guid.NewGuid(), Name = $"Account {id}", UserId = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static TransactionDTO Transaction(TransactionType type, int account, int? destination, decimal amount, DateTime? date = null, bool inactive = false) => new()
    {
        TransactionId = Guid.NewGuid(), Description = type.ToString(), UserId = 1, Type = type, Amount = amount, AccountId = account,
        DestinationAccountId = destination, Date = date ?? Month.AddDays(9), Inactive = inactive, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static async Task<(TransactionRepo repo, IDbContextFactory<DbCtx> factory)> CreateAsync(params TransactionDTO[] transactions)
    {
        var factory = await TransferGenerators.CreateSeededFactory(Account(Origin), Account(Destination), Account(Unrelated));
        using var db = await factory.CreateDbContextAsync();
        db.Transaction.AddRange(transactions);
        await db.SaveChangesAsync();
        return (new TransactionRepo(factory), factory);
    }

    [Fact]
    public async Task DestinationAccount_ListsTheTransferAsMoneyComingIn()
    {
        var (repo, _) = await CreateAsync(Transaction(TransactionType.Transfer, Origin, Destination, -100m));

        var transfer = Assert.Single(await repo.GetByMonthYear(Month, Destination));

        Assert.True(transfer.IsIncomingTransfer);
        Assert.Equal(100m, transfer.DisplayAmount);
        Assert.Equal(-100m, transfer.Amount); // the stored value does not change
        Assert.Equal("Account 1", transfer.Account!.Name);
    }

    [Theory]
    [InlineData(Origin)]
    [InlineData(null)]
    public async Task OriginAccountOrNoFilter_ListsTheTransferOnceAsMoneyGoingOut(int? accountId)
    {
        var (repo, _) = await CreateAsync(Transaction(TransactionType.Transfer, Origin, Destination, -100m));

        var transfer = Assert.Single(await repo.GetByMonthYear(Month, accountId));

        Assert.False(transfer.IsIncomingTransfer);
        Assert.Equal(-100m, transfer.DisplayAmount);
    }

    [Fact]
    public async Task DestinationAccount_IgnoresWhatDoesNotBelongToTheMonthOrAccount()
    {
        var (repo, _) = await CreateAsync(
            Transaction(TransactionType.Expense, Destination, null, -30m),
            Transaction(TransactionType.Transfer, Origin, Unrelated, -1m),
            Transaction(TransactionType.Transfer, Origin, Destination, -2m, inactive: true),
            Transaction(TransactionType.Transfer, Origin, Destination, -3m, date: Month.AddMonths(1)),
            Transaction(TransactionType.Expense, Origin, Destination, -4m)); // leftover destination, not a transfer

        var only = Assert.Single(await repo.GetByMonthYear(Month, Destination));

        Assert.Equal(-30m, only.Amount);
        Assert.False(only.IsIncomingTransfer);
    }

    [Fact]
    public async Task ListedAmounts_MatchTheBalanceOfEachAccount()
    {
        var (repo, _) = await CreateAsync(
            Transaction(TransactionType.Income, Origin, null, 500m),
            Transaction(TransactionType.Transfer, Origin, Destination, -100m),
            Transaction(TransactionType.Transfer, Destination, Origin, -20m),
            Transaction(TransactionType.Expense, Destination, null, -30m));

        foreach (int account in new[] { Origin, Destination, Unrelated })
            Assert.Equal(
                await repo.GetBalanceAsync(account, Month.AddMonths(1)),
                (await repo.GetByMonthYear(Month, account)).Sum(t => t.DisplayAmount));
    }
}
