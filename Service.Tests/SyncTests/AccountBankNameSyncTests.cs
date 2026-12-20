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

namespace RecurringTests.SyncTests;

public class AccountBankNameSyncTests
{
    private static IDbContextFactory<DbCtx> CreateFactory() => new TestDbContextFactory(
        new DbContextOptionsBuilder<DbCtx>().UseInMemoryDatabase($"AccountBankName_{Guid.NewGuid()}").Options);

    private static (AccountService service, IAccountApiRepo api, IDbContextFactory<DbCtx> factory) Build()
    {
        var factory = CreateFactory();
        var api = Substitute.For<IAccountApiRepo>();
        var service = new AccountService(
            new AccountRepo(factory), Substitute.For<ITransactionService>(), api, Substitute.For<ISyncCursorRepo>());
        return (service, api, factory);
    }

    [Fact]
    public async Task Create_WithBank_StoresAndSendsBankToServer()
    {
        var (service, api, factory) = Build();
        AccountReq? sent = null;
        api.PostAccountAsync(Arg.Do<AccountReq>(r => sent = r))
            .Returns(new AccountApiRes { Id = 7, Name = "CDB", BankName = "Nubank" });

        await service.CreateAsync(1, "CDB", AccountType.Savings, true, isOn: true, bankName: "Nubank");

        using var ctx = await factory.CreateDbContextAsync();
        Assert.Equal("Nubank", (await ctx.Account.SingleAsync()).BankName);
        Assert.Equal("Nubank", sent?.BankName);
    }

    [Fact]
    public async Task Create_WithoutBank_KeepsBankEmpty()
    {
        var (service, _, factory) = Build();

        await service.CreateAsync(1, "Carteira", AccountType.Checking, true, isOn: false);

        using var ctx = await factory.CreateDbContextAsync();
        Assert.Null((await ctx.Account.SingleAsync()).BankName);
    }

    [Fact]
    public async Task Pull_NewAccount_ReceivesBank()
    {
        var (service, api, factory) = Build();
        api.GetAccountsAsync(Arg.Any<DateTime>(), 1).Returns(
        [
            new AccountApiRes
            {
                Id = 5, AccountId = Guid.NewGuid(), Name = "Reserva", BankName = "XP",
                UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            },
        ]);

        await service.PullAsync(1);

        using var ctx = await factory.CreateDbContextAsync();
        Assert.Equal("XP", (await ctx.Account.SingleAsync(a => a.Name == "Reserva")).BankName);
    }

    [Fact]
    public async Task Pull_NewerServerVersion_ReplacesAndClearsBank()
    {
        var (service, api, factory) = Build();
        var accountId = Guid.NewGuid();
        var older = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        using (var ctx = await factory.CreateDbContextAsync())
        {
            ctx.Account.Add(new AccountDTO
            {
                AccountId = accountId, ExternalId = 5, Name = "Reserva", BankName = "XP",
                UserId = 1, UpdatedAt = older, CreatedAt = older,
            });
            await ctx.SaveChangesAsync();
        }

        api.GetAccountsAsync(Arg.Any<DateTime>(), 1).Returns(
        [
            new AccountApiRes
            {
                Id = 5, AccountId = accountId, Name = "Reserva", BankName = null, UpdatedAt = older.AddDays(1),
            },
        ]);

        await service.PullAsync(1);

        using var check = await factory.CreateDbContextAsync();
        Assert.Null((await check.Account.SingleAsync(a => a.AccountId == accountId)).BankName);
    }

    private sealed class TestDbContextFactory(DbContextOptions<DbCtx> options) : IDbContextFactory<DbCtx>
    {
        public DbCtx CreateDbContext() => new(options);
        public Task<DbCtx> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new DbCtx(options));
    }
}
