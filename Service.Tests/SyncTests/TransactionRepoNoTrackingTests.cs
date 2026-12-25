using ApiRepo;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Model.DTO;
using Model.Req;
using Model.Resp.Api;
using NSubstitute;
using Repo;
using Service.Transaction;
using Xunit;

namespace RecurringTests.SyncTests;

/// <summary>
/// The app configures the context with NoTracking (BuildDI.AddDbContext). A "load, change, save" that does
/// not ask for tracking writes nothing and raises no error, so these tests use the same setup as the app.
/// </summary>
public sealed class TransactionRepoNoTrackingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Factory _factory;
    private readonly TransactionRepo _repo;

    public TransactionRepoNoTrackingTests()
    {
        _connection.Open();
        _factory = new Factory(new DbContextOptionsBuilder<DbCtx>()
            .UseSqlite(_connection)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .Options);
        _repo = new TransactionRepo(_factory);

        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
        db.User.Add(new UserDTO { Id = 1, Name = "Test" });
        db.Account.Add(new AccountDTO { Id = 10, ExternalId = 100, Name = "Conta", UserId = 1, AccountId = Guid.NewGuid() });
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    private async Task<TransactionDTO> SeedAsync(
        int? externalId = 500, int? accountId = 10, TransactionSyncStatus status = TransactionSyncStatus.Synced)
    {
        var transaction = new TransactionDTO
        {
            TransactionId = Guid.NewGuid(),
            ExternalId = externalId,
            Description = "Mercado",
            Date = new DateTime(2026, 12, 20),
            Amount = -50m,
            Type = TransactionType.Expense,
            AccountId = accountId,
            UserId = 1,
            SyncStatus = status,
        };
        await _repo.Add(transaction);
        return transaction;
    }

    [Theory]
    [InlineData(true, TransactionSyncStatus.Synced)]
    [InlineData(false, TransactionSyncStatus.Pending)]
    public async Task EditingTheDate_IsSavedAndSynced(bool isOnline, TransactionSyncStatus expectedStatus)
    {
        var api = Substitute.For<ITransactionApiRepo>();
        var sut = new TransactionService(_repo, api, Substitute.For<ICategoryRepo>(), new AccountRepo(_factory), new SyncCursorRepo(_factory));
        var newDate = new DateTime(2026, 12, 10);

        var transaction = await sut.GetByIdAsync((await SeedAsync()).Id);
        transaction.Date = newDate;
        await sut.UpdateAsync(transaction, isOnline);

        var stored = await _repo.GetByIdAsync(transaction.Id);
        Assert.Equal(newDate, stored.Date);
        Assert.Equal(expectedStatus, stored.SyncStatus);
        await api.Received(isOnline ? 1 : 0).PutAsync(500, Arg.Is<TransactionReq>(r => r.Date == newDate));
    }

    /// <summary>
    /// The local UpdatedAt is local time and the server's is UTC, so an older server version can look newer.
    /// </summary>
    [Fact]
    public async Task Pull_AfterAFailedPush_KeepsThePendingEdit_AndTheNextCycleSendsIt()
    {
        var api = Substitute.For<ITransactionApiRepo>();
        var sut = new TransactionService(_repo, api, Substitute.For<ICategoryRepo>(), new AccountRepo(_factory), new SyncCursorRepo(_factory));
        var newDate = new DateTime(2026, 12, 10);

        var transaction = await sut.GetByIdAsync((await SeedAsync()).Id);
        transaction.Date = newDate;
        await sut.UpdateAsync(transaction, isOnline: false);

        api.PutAsync(500, Arg.Any<TransactionReq>()).Returns(Task.FromException(new Exception("push failed")), Task.CompletedTask);
        api.GetByUpdatedAtAsync(Arg.Any<DateTime>(), 1).Returns(
        [
            new TransactionApiRes
            {
                Id = 500,
                TransactionId = transaction.TransactionId,
                Description = "Mercado",
                Date = new DateTime(2026, 12, 20),
                Amount = -50m,
                Type = (int)TransactionType.Expense,
                AccountId = 100,
                UpdatedAt = DateTime.Now.AddHours(3),
            },
        ]);

        await sut.PushPendingAsync(1);
        await sut.PullAsync(1, DateTime.MinValue);

        var stored = await _repo.GetByIdAsync(transaction.Id);
        Assert.Equal(newDate, stored.Date);
        Assert.Equal(TransactionSyncStatus.Pending, stored.SyncStatus);

        await sut.PushPendingAsync(1);

        await api.Received(2).PutAsync(500, Arg.Is<TransactionReq>(r => r.Date == newDate));
        Assert.Equal(TransactionSyncStatus.Synced, (await _repo.GetByIdAsync(transaction.Id)).SyncStatus);
    }

    [Fact]
    public async Task SetSyncStatus_IsSaved()
    {
        var transaction = await SeedAsync();
        await _repo.SetSyncStatusAsync(transaction.Id, TransactionSyncStatus.Pending);
        Assert.Equal(TransactionSyncStatus.Pending, (await _repo.GetByIdAsync(transaction.Id)).SyncStatus);
    }

    [Fact]
    public async Task SetExternalIdAndSynced_IsSaved()
    {
        var transaction = await SeedAsync(externalId: null, status: TransactionSyncStatus.Pushing);
        await _repo.SetExternalIdAndSyncedAsync(transaction.Id, 777);

        var stored = await _repo.GetByIdAsync(transaction.Id);
        Assert.Equal(777, stored.ExternalId);
        Assert.Equal(TransactionSyncStatus.Synced, stored.SyncStatus);
    }

    [Fact]
    public async Task ResetStuckPushing_IsSaved()
    {
        var transaction = await SeedAsync(externalId: 0, status: TransactionSyncStatus.Pushing);
        await _repo.ResetStuckPushingAsync();

        var stored = await _repo.GetByIdAsync(transaction.Id);
        Assert.Null(stored.ExternalId);
        Assert.Equal(TransactionSyncStatus.Pending, stored.SyncStatus);
    }

    [Fact]
    public async Task AssignAccountToOrphans_IsSaved()
    {
        var transaction = await SeedAsync(accountId: null);
        await _repo.AssignAccountToOrphansAsync(10);
        Assert.Equal(10, (await _repo.GetByIdAsync(transaction.Id)).AccountId);
    }

    private sealed class Factory(DbContextOptions<DbCtx> options) : IDbContextFactory<DbCtx>
    {
        public DbCtx CreateDbContext() => new(options);
    }
}
