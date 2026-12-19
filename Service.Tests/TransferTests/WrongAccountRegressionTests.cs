using ApiRepo;
using Microsoft.EntityFrameworkCore;
using Model.DTO;
using Model.Req;
using Model.Resp.Api;
using NSubstitute;
using Repo;
using Service.Account;
using Service.Transaction;
using Xunit;

namespace RecurringTests.TransferTests;

/// <summary>
/// Regression tests for edits and balance adjustments that ended up in the wrong account (or category),
/// and for deactivated accounts that were never reported to the server.
/// Uses the real repositories: the defects were in how the loaded entities were saved.
/// </summary>
public class WrongAccountRegressionTests
{
    private const int UserId = 1;

    private sealed class Ctx
    {
        public required IDbContextFactory<DbCtx> Factory { get; init; }
        public required TransactionService Transactions { get; init; }
        public required AccountService Accounts { get; init; }
        public required ITransactionApiRepo TransactionApi { get; init; }
        public required IAccountApiRepo AccountApi { get; init; }

        public async Task<TransactionDTO> SingleTransactionAsync()
        {
            using var db = await Factory.CreateDbContextAsync();
            return await db.Transaction.AsNoTracking().SingleAsync();
        }

        public async Task<AccountDTO> AccountAsync(int id)
        {
            using var db = await Factory.CreateDbContextAsync();
            return await db.Account.AsNoTracking().SingleAsync(a => a.Id == id);
        }
    }

    private static AccountDTO Account(int id) => new()
    {
        Id = id,
        ExternalId = id * 100,
        AccountId = Guid.NewGuid(),
        Name = $"Account {id}",
        UserId = UserId,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow,
    };

    private static CategoryDTO Category(int id, int? externalId) => new()
    {
        Id = id,
        ExternalId = externalId,
        CategoryId = Guid.NewGuid(),
        Name = $"Category {id}",
        UserId = UserId,
    };

    private static async Task<Ctx> CreateAsync()
    {
        var factory = await TransferGenerators.CreateSeededFactory(Account(1), Account(2), Account(3));
        using (var db = await factory.CreateDbContextAsync())
        {
            db.Category.AddRange(Category(1, externalId: 10), Category(2, externalId: null));
            await db.SaveChangesAsync();
        }

        var transactionApi = Substitute.For<ITransactionApiRepo>();
        transactionApi.PostAsync(Arg.Any<TransactionReq>()).Returns(900);

        // The server echoes the account that was sent.
        var accountApi = Substitute.For<IAccountApiRepo>();
        accountApi.PutAccountAsync(Arg.Any<int>(), Arg.Any<AccountReq>()).Returns(call => new AccountApiRes
        {
            Id = call.ArgAt<int>(0),
            Name = call.ArgAt<AccountReq>(1).Name,
            AccountId = call.ArgAt<AccountReq>(1).AccountId,
        });

        var accountRepo = new AccountRepo(factory);
        var cursorRepo = new SyncCursorRepo(factory);
        var transactions = new TransactionService(
            new TransactionRepo(factory), transactionApi, new CategoryRepo(factory), accountRepo, cursorRepo);

        return new Ctx
        {
            Factory = factory,
            Transactions = transactions,
            Accounts = new AccountService(accountRepo, transactions, accountApi, cursorRepo),
            TransactionApi = transactionApi,
            AccountApi = accountApi,
        };
    }

    private static TransactionDTO Transaction(TransactionType type) => new()
    {
        Description = "Test",
        Date = new DateTime(2024, 6, 15),
        Amount = -100m,
        Type = type,
        AccountId = 1,
        UserId = UserId,
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditingTransferDestination_MovesTheMoneyToTheNewAccount(bool isOnline)
    {
        var ctx = await CreateAsync();
        var transfer = Transaction(TransactionType.Transfer);
        transfer.DestinationAccountId = 2;
        await ctx.Transactions.AddAsync(transfer, isOnline);

        var loaded = await ctx.Transactions.GetByIdAsync(transfer.Id);
        loaded.DestinationAccountId = 3;
        loaded.DestinationAccountExternalId = 300;
        await ctx.Transactions.UpdateAsync(loaded, isOnline);

        Assert.Equal(3, (await ctx.SingleTransactionAsync()).DestinationAccountId);
        Assert.Equal(-100m, (await ctx.AccountAsync(1)).CurrentBalance);
        Assert.Equal(0m, (await ctx.AccountAsync(2)).CurrentBalance);
        Assert.Equal(100m, (await ctx.AccountAsync(3)).CurrentBalance);

        if (isOnline)
            await ctx.TransactionApi.Received(1)
                .PutAsync(900, Arg.Is<TransactionReq>(r => r.DestinationAccountId == 300));
    }

    [Fact]
    public async Task ChangingTransferToExpense_ClearsTheDestination()
    {
        var ctx = await CreateAsync();
        var transfer = Transaction(TransactionType.Transfer);
        transfer.DestinationAccountId = 2;
        await ctx.Transactions.AddAsync(transfer, false);

        var loaded = await ctx.Transactions.GetByIdAsync(transfer.Id);
        loaded.Type = TransactionType.Expense;
        loaded.DestinationAccountId = null;
        await ctx.Transactions.UpdateAsync(loaded, false);

        Assert.Null((await ctx.SingleTransactionAsync()).DestinationAccountId);
        Assert.Equal(0m, (await ctx.AccountAsync(2)).CurrentBalance);
    }

    [Fact]
    public async Task EditingCategory_SavesTheNewOneAndNeverSendsTheOldOne()
    {
        var ctx = await CreateAsync();
        var expense = Transaction(TransactionType.Expense);
        expense.CategoryId = 1;
        await ctx.Transactions.AddAsync(expense, true);

        var loaded = await ctx.Transactions.GetByIdAsync(expense.Id);
        loaded.CategoryId = 2; // not synced yet: has no server id
        await ctx.Transactions.UpdateAsync(loaded, true);

        Assert.Equal(2, (await ctx.SingleTransactionAsync()).CategoryId);
        await ctx.TransactionApi.DidNotReceive()
            .PutAsync(Arg.Any<int>(), Arg.Is<TransactionReq>(r => r.CategoryId == 10));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdjustingBalance_AffectsOnlyTheAdjustedAccount(bool isOnline)
    {
        var ctx = await CreateAsync();

        await ctx.Accounts.AdjustAccountBalanceAsync(2, newBalance: 50m, oldbalance: 0m, isOnline);

        var adjusted = await ctx.AccountAsync(2);
        Assert.Equal(200, adjusted.ExternalId); // still linked to its own server account
        Assert.Equal(50m, adjusted.CurrentBalance);
        Assert.Equal(0m, (await ctx.AccountAsync(1)).CurrentBalance);

        var adjustment = await ctx.SingleTransactionAsync();
        Assert.Equal(2, adjustment.AccountId);

        if (isOnline)
        {
            await ctx.TransactionApi.Received(1).PostAsync(Arg.Is<TransactionReq>(r =>
                r.AccountId == 200 && r.Amount == 50m && r.Type == TransactionType.Adjustment));
            Assert.Equal(900, adjustment.ExternalId);
            Assert.Equal(TransactionSyncStatus.Synced, adjustment.SyncStatus);
        }
        else
        {
            await ctx.TransactionApi.DidNotReceive().PostAsync(Arg.Any<TransactionReq>());
            Assert.Equal(TransactionSyncStatus.Pending, adjustment.SyncStatus);
        }
    }

    [Fact]
    public async Task DeactivatedAccount_IsReportedAsInactiveToTheServer()
    {
        var ctx = await CreateAsync();

        await ctx.Accounts.DeactivateAsync(2);
        await ctx.Accounts.PushPendingAsync(UserId);

        await ctx.AccountApi.Received(1).PutAccountAsync(200, Arg.Is<AccountReq>(r => r.Inactive));
        await ctx.AccountApi.Received(1).PutAccountAsync(100, Arg.Is<AccountReq>(r => !r.Inactive));
        Assert.False((await ctx.AccountAsync(2)).IsActive);
    }
}
