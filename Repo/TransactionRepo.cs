using Microsoft.EntityFrameworkCore;
using Model.DTO;
using Model.Res;

namespace Repo
{
    public interface ITransactionRepo
    {
        Task Add(TransactionDTO transaction);
        Task Update(TransactionDTO transaction);
        Task<TransactionDTO?> GetByExternalIdAsync(int externalId);
        Task<TransactionDTO?> GetByTransactionIdAsync(Guid transactionId);
        Task<DateTime> GetMaxUpdatedAtAsync();
        Task<IEnumerable<TransactionDTO>> GetByMonthYear(DateTime monthYear, int? accountId = null);
        Task<decimal> GetPreviousBalanceAsync(DateTime monthYear, int? accountId = null);
        Task<decimal?> GetBalanceAsync(int accountId, DateTime dateLimit);
        Task<TransactionDTO> GetByIdAsync(int transactionId);
        Task<IEnumerable<TransactionDTO>> GetByRecurringRuleIdAsync(Guid recurringRuleId);
        Task<decimal> GetSumByAccountIdAsync(int accountId);
        Task AssignAccountToOrphansAsync(int accountId);

        Task<IEnumerable<TransactionDTO>> GetByYear(int year, int? accountId = null);
        Task<IEnumerable<TransactionDTO>> GetByDateRangeAsync(DateTime from, DateTime to, int? accountId = null);
        Task<List<TransactionDescriptionRes>> GetTransactionDescription(string description);
        Task<List<TransactionDTO>> GetPendingPushAsync(int userId);
        Task ResetStuckPushingAsync();
        Task SetSyncStatusAsync(int transactionId, TransactionSyncStatus status);
        Task SetExternalIdAndSyncedAsync(int transactionId, int externalId);
    }

    public class TransactionRepo(IDbContextFactory<DbCtx> DbCtx) : ITransactionRepo
    {
        public async Task Add(TransactionDTO transaction)
        {
            try
            {
                using var db = await DbCtx.CreateDbContextAsync();
                db.Transaction.Add(transaction);
                await db.SaveChangesAsync();
            }catch(Exception) { throw; }
        }

        public async Task Update(TransactionDTO transaction)
        {
            using var db = await DbCtx.CreateDbContextAsync();

            // Copies only the columns. DbSet.Update would also attach the loaded navigations
            // (Category, DestinationAccount), and EF gives them precedence over the foreign keys:
            // changing DestinationAccountId/CategoryId was silently reverted to the old value.
            // AsTracking is required: the app's context is NoTracking by default (BuildDI.AddDbContext) and
            // SaveChanges would silently write nothing.
            var stored = await db.Transaction.AsTracking().FirstOrDefaultAsync(t => t.Id == transaction.Id)
                ?? throw new InvalidOperationException($"Transação com Id {transaction.Id} não encontrada.");

            db.Entry(stored).CurrentValues.SetValues(transaction);
            await db.SaveChangesAsync();
        }

        public async Task<IEnumerable<TransactionDTO>> GetByMonthYear(DateTime monthYear, int? accountId = null)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var query = db.Transaction
                .Include(t => t.Account)
                .Include(t => t.DestinationAccount)
                .Where(t => t.Date.Month == monthYear.Month
                         && t.Date.Year == monthYear.Year
                         && t.Type != TransactionType.Adjustment
                         && !t.Inactive);

            if (accountId.HasValue)
                query = query.Where(t => t.AccountId == accountId.Value
                                      || (t.Type == TransactionType.Transfer && t.DestinationAccountId == accountId.Value));

            var transactions = await query
                .OrderByDescending(t => t.Date)
                .ToListAsync();

            // Seen from the filtered account, a transfer may be money coming in.
            foreach (var transaction in transactions)
                transaction.IsIncomingTransfer = accountId.HasValue && transaction.AccountId != accountId.Value;

            return transactions;
        }

        public async Task<IEnumerable<TransactionDTO>> GetByYear(int year, int? accountId = null)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var query = db.Transaction
                .Include(t => t.Account)
                .Include(t => t.DestinationAccount)
                .Where(t => t.Date.Year == year
                         && t.Type != TransactionType.Adjustment
                         && !t.Inactive);

            if (accountId.HasValue)
                query = query.Where(t => t.AccountId == accountId.Value);

            return await query
                .OrderByDescending(t => t.Date)
                .ToListAsync();
        }

        public async Task<IEnumerable<TransactionDTO>> GetByDateRangeAsync(DateTime from, DateTime to, int? accountId = null)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var query = db.Transaction
                .Include(t => t.Account)
                .Include(t => t.DestinationAccount)
                .Where(t => t.Date >= from
                         && t.Date <= to
                         && t.Type != TransactionType.Adjustment
                         && !t.Inactive);

            if (accountId.HasValue)
                query = query.Where(t => t.AccountId == accountId.Value);

            return await query
                .OrderByDescending(t => t.Date)
                .ToListAsync();
        }

        //calculo do saldo anteior, que é o total das transações até o inicio do mes selecionado, considera todas as transações de ajuste, entrada e saída.
        public async Task<decimal> GetPreviousBalanceAsync(DateTime monthYear, int? accountId = null)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var firstDayOfMonth = new DateTime(monthYear.Year, monthYear.Month, 1);

            if (accountId.HasValue)
            {
                // Per-account: sum transactions where AccountId matches (origin)
                var originSum = await db.Transaction
                    .Where(t => t.Date < firstDayOfMonth && !t.Inactive && t.AccountId == accountId.Value)
                    .SumAsync(t => t.Amount);

                // Plus: sum -Amount of Transfer transactions where DestinationAccountId matches
                // (Transfer Amount is negative, so -Amount = positive = money entering the destination)
                var destinationSum = await db.Transaction
                    .Where(t => t.Date < firstDayOfMonth && !t.Inactive
                             && t.Type == TransactionType.Transfer
                             && t.DestinationAccountId == accountId.Value)
                    .SumAsync(t => -t.Amount);

                return originSum + destinationSum;
            }
            else
            {
                // General balance (no account filter): a transfer is a single record, negative on the origin,
                // so it must be left out. Money moving between accounts does not change the total.
                var total = await db.Transaction
                    .Where(t => t.Date < firstDayOfMonth && !t.Inactive && t.Type != TransactionType.Transfer)
                    .SumAsync(t => t.Amount);

                return total;
            }
        }

        public async Task<decimal?> GetBalanceAsync(int accountId, DateTime dateLimit)
        {
            using var db = await DbCtx.CreateDbContextAsync();

            // Sum of all transactions where this account is the origin
            var originSum = await db.Transaction
                .Where(t => t.AccountId == accountId && t.Date < dateLimit && !t.Inactive)
                .SumAsync(t => t.Amount);

            // Plus: sum -Amount of Transfer transactions where this account is the destination
            // (Transfer Amount is negative, so -Amount = positive = money entering the destination)
            var destinationSum = await db.Transaction
                .Where(t => t.Type == TransactionType.Transfer
                         && t.DestinationAccountId == accountId
                         && t.Date < dateLimit
                         && !t.Inactive)
                .SumAsync(t => -t.Amount);

            return originSum + destinationSum;
        }

        public async Task<TransactionDTO?> GetByExternalIdAsync(int externalId)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            return await db.Transaction.FirstOrDefaultAsync(t => t.ExternalId == externalId);
        }

        public async Task<TransactionDTO?> GetByTransactionIdAsync(Guid transactionId)
        {
            if (transactionId == Guid.Empty) return null;

            using var db = await DbCtx.CreateDbContextAsync();
            return await db.Transaction.FirstOrDefaultAsync(t => t.TransactionId == transactionId);
        }

        public async Task<DateTime> GetMaxUpdatedAtAsync()
        {
            using var db = await DbCtx.CreateDbContextAsync();
            if (!await db.Transaction.AnyAsync()) return DateTime.MinValue;
            return await db.Transaction.MaxAsync(t => t.UpdatedAt);
        }

        public async Task<TransactionDTO> GetByIdAsync(int transactionId)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            return await db.Transaction
                .Include(x => x.Category)
                .Include(x => x.DestinationAccount)
                .FirstAsync(t => t.Id == transactionId);
        }

        public async Task<IEnumerable<TransactionDTO>> GetByRecurringRuleIdAsync(Guid recurringRuleId)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            return await db.Transaction
                .Where(t => t.RecurringRuleId == recurringRuleId)
                .ToListAsync();
        }

        public async Task<decimal> GetSumByAccountIdAsync(int accountId)
        {
            using var db = await DbCtx.CreateDbContextAsync();

            // Sum of all transactions where this account is the origin
            var originSum = await db.Transaction
                .Where(t => t.AccountId == accountId && !t.Inactive)
                .SumAsync(t => t.Amount);

            // Plus: sum -Amount of Transfer transactions where this account is the destination
            // (Transfer Amount is negative, so -Amount = positive = money entering the destination)
            var destinationSum = await db.Transaction
                .Where(t => t.Type == TransactionType.Transfer
                         && t.DestinationAccountId == accountId
                         && !t.Inactive)
                .SumAsync(t => -t.Amount);

            return originSum + destinationSum;
        }

        public async Task AssignAccountToOrphansAsync(int accountId)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var orphans = await db.Transaction
                .AsTracking()
                .Where(t => t.AccountId == null)
                .ToListAsync();

            foreach (var t in orphans)
            {
                t.AccountId = accountId;
            }

            await db.SaveChangesAsync();
        }

        /// <summary>
        /// para construir a lista de recomendações de auto preenchimento da transação
        /// </summary>
        /// <param name="description"></param>
        /// <returns></returns>
        public async Task<List<TransactionDescriptionRes>> GetTransactionDescription(string description)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var list = await db.Transaction
                .Where(t => EF.Functions.Like(t.Description, $"%{description}%"))
                .Include(t => t.Category)
                .Select(t => new TransactionDescriptionRes
                {
                    TransactionID = t.Id,
                    Description = t.Description,
                    CategoryId = t.CategoryId,
                    CategoryName = t.Category != null ? t.Category.Name : string.Empty,
                    AccountId = t.AccountId
                })
                .ToListAsync();
            return list;
        }

        public async Task<List<TransactionDTO>> GetPendingPushAsync(int userId)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            return await db.Transaction
                .Where(t => t.UserId == userId && t.SyncStatus == TransactionSyncStatus.Pending)
                .ToListAsync();
        }

        public async Task ResetStuckPushingAsync()
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var stuck = await db.Transaction
                .AsTracking()
                .Where(t => t.SyncStatus == TransactionSyncStatus.Pushing || t.ExternalId == 0)
                .ToListAsync();

            foreach (var t in stuck)
            {
                // ExternalId == 0 was stored by a legacy bug when the server was unreachable:
                // the record never reached the server, so it must be created again.
                if (t.ExternalId == 0)
                    t.ExternalId = null;

                t.SyncStatus = TransactionSyncStatus.Pending;
            }

            await db.SaveChangesAsync();
        }

        public async Task SetSyncStatusAsync(int transactionId, TransactionSyncStatus status)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var transaction = await db.Transaction.AsTracking().FirstOrDefaultAsync(t => t.Id == transactionId);
            if (transaction is null) return;

            transaction.SyncStatus = status;
            await db.SaveChangesAsync();
        }

        public async Task SetExternalIdAndSyncedAsync(int transactionId, int externalId)
        {
            using var db = await DbCtx.CreateDbContextAsync();
            var transaction = await db.Transaction.AsTracking().FirstOrDefaultAsync(t => t.Id == transactionId);
            if (transaction is null) return;

            transaction.ExternalId = externalId;
            transaction.SyncStatus = TransactionSyncStatus.Synced;
            await db.SaveChangesAsync();
        }
    }
}
