using ApiRepo;
using Model.DTO;
using Model.Req;
using Model.Resp;
using Repo;
using Service.Transaction;
namespace Service.Recurring
{
    public interface IRecurringRuleService
    {
        Task<ServiceResp> SaveAsync(RecurringRuleDTO rule, bool isOnline);
        Task<ServiceResp> EditOccurrenceAsync(EditOccurrenceReq req, bool isOnline);
        Task<ServiceResp> CancelAsync(CancelRuleReq req, bool isOnline);
        Task RunSchedulerAsync(DateTime? horizon = null);
        Task<IEnumerable<RecurringRuleDTO>> GetAllActiveAsync();
        Task<DateTime> GetLastUpdatedAtAsync();
        Task PullAsync(int uid, DateTime lastUpdatedAt);

        /// <summary>
        /// Pushes rules that were created or edited locally and have not been confirmed by the server
        /// (e.g. saved offline, or the server was unreachable). Failures keep the rule pending.
        /// </summary>
        Task PushPendingAsync(int uid);
    }

    public class RecurringRuleService(
        Repo.IRecurringRuleRepo recurringRuleRepo,
        IRecurringScheduler recurringScheduler,
        IRecurringRuleApiRepo recurringRuleApiRepo,
        ITransactionService transactionService,
        ICategoryRepo categoryRepo,
        IAccountRepo accountRepo,
        ISyncCursorRepo syncCursorRepo) : IRecurringRuleService
    {
        public async Task<ServiceResp> SaveAsync(RecurringRuleDTO rule, bool isOnline)
        {
            if (rule.Amount == 0)
                return new ServiceResp(false, "Amount must be different from zero.");

            if (string.IsNullOrWhiteSpace(rule.Description) && rule.CategoryId == 0)
                return new ServiceResp(false, "A description or category is required.");

            if (rule.EndDate != null && rule.EndDate < rule.StartDate)
                return new ServiceResp(false, "End date must be on or after the start date.");

            if (!Enum.IsDefined(typeof(Frequency), rule.Frequency))
                return new ServiceResp(false, "Invalid frequency value.");

            // Assign a new GUID if not already set
            if (rule.RecurringRuleId == Guid.Empty)
                rule.RecurringRuleId = Guid.NewGuid();

            rule.CreatedAt = DateTime.Now;
            rule.UpdatedAt = DateTime.Now;

            await recurringRuleRepo.AddAsync(rule);
            await recurringScheduler.GeneratePendingAsync([rule]);

            // If the push does not complete (offline, server down, account/category not synced yet)
            // the rule stays pending and PushPendingAsync retries it on the next sync cycle.
            if (isOnline)
                await TryPushRuleAsync(rule);

            return new ServiceResp(true);
        }

        public async Task<ServiceResp> EditOccurrenceAsync(EditOccurrenceReq req, bool isOnline)
        {
            try
            {
                switch (req.Scope)
                {
                    case EditScope.ThisOnly:
                        {
                            // Mark the occurrence as a customized exception so that:
                            // 1. The scheduler never overwrites it on this device (existingDates covers it).
                            // 2. Other devices pull it from the server and treat it as an override,
                            //    skipping projection generation for that specific date.
                            var occurrence = await transactionService.GetByIdAsync(req.TransactionId);
                            occurrence.Description = req.UpdatedRule.Description ?? occurrence.Description;
                            occurrence.Amount = req.UpdatedRule.Amount;
                            occurrence.CategoryId = req.UpdatedRule.CategoryId;
                            occurrence.CategoryExternalId = req.UpdatedRule.CategoryExternalId;
                            occurrence.Type = req.UpdatedRule.Type;
                            // TransactionId is kept, so the scheduler recognizes the moved occurrence
                            // and does not recreate it on the original date.
                            occurrence.Date = EditedDate(req, occurrence);
                            occurrence.AccountId = req.UpdatedRule.AccountId ?? occurrence.AccountId;
                            occurrence.Note = req.Note ?? occurrence.Note;
                            occurrence.IsCustomized = true;
                            occurrence.UpdatedAt = DateTime.Now;
                            // isOnline is passed through so UpdateAsync can POST/PUT to the server.
                            await transactionService.UpdateAsync(occurrence, isOnline);
                            break;
                        }

                    case EditScope.ThisAndFuture:
                        {
                            var rule = await recurringRuleRepo.GetByIdAsync(req.RecurringRuleId)
                                                 ?? throw new InvalidOperationException($"Rule {req.RecurringRuleId} not found.");
                            var targetOccurrence = await transactionService.GetByIdAsync(req.TransactionId);
                            DateTime newDate = EditedDate(req, targetOccurrence);

                            rule.Description = req.UpdatedRule.Description;
                            rule.Amount = req.UpdatedRule.Amount;
                            rule.Type = req.UpdatedRule.Type;
                            rule.CategoryId = req.UpdatedRule.CategoryId;
                            rule.AccountId = req.UpdatedRule.AccountId;
                            rule.Frequency = req.UpdatedRule.Frequency;
                            rule.EndDate = req.UpdatedRule.EndDate;
                            
                            // Update StartDate to the date chosen for the edited occurrence.
                            // This ensures that when syncing with the server, only occurrences
                            // from this date onwards are regenerated, preserving past occurrences.
                            rule.StartDate = newDate;
                            rule.UpdatedAt = DateTime.Now;

                            // Update the rule in local DB
                            await recurringRuleRepo.UpdateAsync(rule);
                            await MarkRulePendingAsync(rule);

                            // Push rule to server FIRST (if online) to ensure other clients
                            // see the new StartDate before receiving converted transactions
                            if (isOnline)
                                await PushRuleAsync(rule);

                            // Convert past occurrences to standalone transactions.
                            // This preserves them even after sync, since the rule's new StartDate
                            // will no longer cover these dates.
                            // IMPORTANT: This updates transactions and pushes them to the server,
                            // so the rule MUST be updated on the server first to avoid race conditions.
                            await ConvertPastOccurrencesToStandaloneAsync(req.RecurringRuleId, targetOccurrence.Date, isOnline);

                            // Soft-delete future occurrences and regenerate them with new rule values
                            await transactionService.DeleteFutureOccurrencesAsync(req.RecurringRuleId, targetOccurrence.Date);
                            // The occurrences were just deleted from the edited one onwards, so all of them
                            // must be regenerated, even those older than the scheduler's lookback window.
                            await recurringScheduler.GeneratePendingAsync([rule], fromRuleStart: true);

                            await SetNoteAsync(req.RecurringRuleId, newDate, req.Note ?? targetOccurrence.Note);

                            break;
                        }

                    case EditScope.All:
                        {
                            var rule = await recurringRuleRepo.GetByIdAsync(req.RecurringRuleId)
                                       ?? throw new InvalidOperationException($"Rule {req.RecurringRuleId} not found.");

                            rule.Description = req.UpdatedRule.Description;
                            rule.Amount = req.UpdatedRule.Amount;
                            rule.Type = req.UpdatedRule.Type;
                            rule.CategoryId = req.UpdatedRule.CategoryId;
                            rule.AccountId = req.UpdatedRule.AccountId;
                            rule.Frequency = req.UpdatedRule.Frequency;
                            rule.EndDate = req.UpdatedRule.EndDate;
                            rule.UpdatedAt = DateTime.Now;

                            await recurringRuleRepo.UpdateAsync(rule);
                            await MarkRulePendingAsync(rule);

                            var occurrences = await transactionService.GetByRecurringRuleIdAsync(req.RecurringRuleId);
                            foreach (var occurrence in occurrences.Where(o => !o.Inactive))
                            {
                                occurrence.Description = req.UpdatedRule.Description ?? occurrence.Description;
                                occurrence.Amount = req.UpdatedRule.Amount;
                                occurrence.Type = req.UpdatedRule.Type;
                                occurrence.CategoryId = req.UpdatedRule.CategoryId;
                                occurrence.AccountId = req.UpdatedRule.AccountId ?? occurrence.AccountId;

                                // Date and note belong to a single occurrence: only the edited one changes.
                                if (occurrence.Id == req.TransactionId)
                                {
                                    DateTime newDate = EditedDate(req, occurrence);
                                    string? newNote = req.Note ?? occurrence.Note;

                                    if (newDate.Date != occurrence.Date.Date || !SameNote(newNote, occurrence.Note))
                                    {
                                        occurrence.Date = newDate;
                                        occurrence.Note = newNote;
                                        occurrence.IsCustomized = true;
                                    }
                                }

                                occurrence.UpdatedAt = DateTime.Now;
                                await transactionService.UpdateAsync(occurrence, isOnline: false);
                            }

                            if (isOnline)
                                await PushRuleAsync(rule);

                            break;
                        }
                }

                return new ServiceResp(true);
            }
            catch (Exception ex)
            {
                return new ServiceResp(false, ex.Message);
            }
        }

        public async Task<ServiceResp> CancelAsync(CancelRuleReq req, bool isOnline)
        {
            try
            {
                switch (req.Scope)
                {
                    case CancelScope.FromThisOnwards:
                        {
                            var rule = await recurringRuleRepo.GetByIdAsync(req.RecurringRuleId)
                                                   ?? throw new InvalidOperationException($"Rule {req.RecurringRuleId} not found.");
                            var targetOccurrence = await transactionService.GetByIdAsync(req.TransactionId);

                            rule.EndDate = targetOccurrence.Date.AddDays(-1);
                            rule.UpdatedAt = DateTime.Now;

                            await transactionService.DeleteFutureOccurrencesAsync(req.RecurringRuleId, targetOccurrence.Date);
                            await recurringRuleRepo.UpdateAsync(rule);
                            await MarkRulePendingAsync(rule);

                            if (isOnline)
                                await PushRuleAsync(rule);

                            break;
                        }

                    case CancelScope.EntireRule:
                        {
                            var rule = await recurringRuleRepo.GetByIdAsync(req.RecurringRuleId)
                                       ?? throw new InvalidOperationException($"Rule {req.RecurringRuleId} not found.");

                            rule.Inactive = true;
                            rule.UpdatedAt = DateTime.Now;

                            await transactionService.DeleteFutureOccurrencesAsync(req.RecurringRuleId, DateTime.MinValue);
                            await recurringRuleRepo.UpdateAsync(rule);
                            await MarkRulePendingAsync(rule);

                            if (isOnline)
                                await PushRuleAsync(rule);

                            break;
                        }
                }

                return new ServiceResp(true);
            }
            catch (Exception ex)
            {
                return new ServiceResp(false, ex.Message);
            }
        }

        public async Task RunSchedulerAsync(DateTime? horizon = null)
        {
            IEnumerable<RecurringRuleDTO> rules = await GetAllActiveAsync();
            await recurringScheduler.GeneratePendingAsync(rules, horizon);
        }

        public async Task<IEnumerable<RecurringRuleDTO>> GetAllActiveAsync()
        {
            return await recurringRuleRepo.GetAllActiveAsync();
        }

        public async Task<DateTime> GetLastUpdatedAtAsync()
            => await syncCursorRepo.GetAsync(SyncCursorKeys.RecurringRule);

        public async Task PullAsync(int uid, DateTime lastUpdatedAt)
        {
            const int pageSize = 100;
            int page = 1;
            DateTime maxServerTs = DateTime.MinValue;
            List<RecurringRuleDTO> upsertedRules = [];

            while (true)
            {
                List<Model.Resp.Api.RecurringRuleApiRes>? results = await recurringRuleApiRepo.GetByUpdatedAtAsync(lastUpdatedAt, page);

                if (results is null || results.Count == 0) break;

                foreach (var res in results)
                {
                    // Resolve local CategoryId from the API's CategoryId (which is the ExternalId)
                    int localCategoryId = 0;
                    if (res.CategoryId.HasValue)
                    {
                        var localCategory = await categoryRepo.GetByExternalIdAsync(res.CategoryId.Value);
                        localCategoryId = localCategory?.Id ?? 0;
                    }

                    // Resolve local AccountId from the API's AccountId (which is the ExternalId).
                    // Without this, the scheduler would write the server's external ID as a FK into
                    // the local Transaction table, causing a FK constraint exception.
                    int? localAccountId = null;
                    if (res.AccountId.HasValue)
                    {
                        var localAccount = await accountRepo.GetByExternalIdAsync(res.AccountId.Value);
                        if (localAccount is not null)
                            localAccountId = localAccount.Id;
                    }

                    RecurringRuleDTO dto = new()
                    {
                        ExternalId = res.Id,
                        RecurringRuleId = res.RecurringRuleId,
                        Description = res.Description,
                        Amount = res.Amount,
                        Type = (TransactionType)res.Type,
                        CategoryId = localCategoryId,
                        CategoryExternalId = res.CategoryId,
                        AccountId = localAccountId,
                        Frequency = (Frequency)res.Frequency,
                        StartDate = res.StartDate,
                        EndDate = res.EndDate,
                        Inactive = res.Inactive,
                        CreatedAt = res.CreatedAt,
                        UpdatedAt = res.UpdatedAt,
                        UserId = uid,
                    };

                    await recurringRuleRepo.UpsertAsync(dto);
                    upsertedRules.Add(dto);
                }

                DateTime batchMax = results.Max(r => r.UpdatedAt);
                if (batchMax > maxServerTs)
                    maxServerTs = batchMax;

                if (results.Count < pageSize) break;
                page++;
            }

            // Fix #2: only run the scheduler for rules that are active — inactive rules have
            // had their occurrences soft-deleted already; regenerating them would be wasteful
            // and could re-create occurrences that were intentionally cancelled.
            var activeUpserted = upsertedRules.Where(r => !r.Inactive).ToList();
            if (activeUpserted.Count > 0)
                await recurringScheduler.GeneratePendingAsync(activeUpserted);

            // Advance the cursor using the highest server-side UpdatedAt seen across all pages.
            if (maxServerTs > DateTime.MinValue)
            {
                DateTime current = await syncCursorRepo.GetAsync(SyncCursorKeys.RecurringRule);
                if (maxServerTs > current)
                    await syncCursorRepo.SaveAsync(SyncCursorKeys.RecurringRule, maxServerTs);
            }
        }

        // ── helpers ──────────────────────────────────────────────────────────

        // The edit form sends the chosen date in UpdatedRule.StartDate; without it the date is unchanged.
        private static DateTime EditedDate(EditOccurrenceReq req, TransactionDTO occurrence)
            => req.UpdatedRule.StartDate == default ? occurrence.Date : req.UpdatedRule.StartDate.Date;

        // An empty note and no note are the same thing.
        private static bool SameNote(string? a, string? b) => (a ?? string.Empty) == (b ?? string.Empty);

        // The scheduler knows nothing about notes, and on a new date the occurrence is a new record:
        // write the note on the regenerated occurrence.
        private async Task SetNoteAsync(Guid recurringRuleId, DateTime date, string? note)
        {
            var occurrences = await transactionService.GetByRecurringRuleIdAsync(recurringRuleId);
            var occurrence = occurrences.FirstOrDefault(o => !o.Inactive && o.Date.Date == date.Date);
            if (occurrence is null || SameNote(occurrence.Note, note)) return;

            occurrence.Note = note;
            occurrence.IsCustomized = true;
            await transactionService.UpdateAsync(occurrence, isOnline: false);
        }

        /// <summary>
        /// Converts past recurring occurrences (Date < cutoffDate) into standalone transactions
        /// by removing their RecurringRuleId link. This preserves them when the rule's StartDate
        /// is moved forward, ensuring they survive sync operations.
        /// </summary>
        private async Task ConvertPastOccurrencesToStandaloneAsync(Guid recurringRuleId, DateTime cutoffDate, bool isOnline)
        {
            var allOccurrences = await transactionService.GetByRecurringRuleIdAsync(recurringRuleId);
            var pastOccurrences = allOccurrences.Where(o => o.Date < cutoffDate && !o.Inactive).ToList();

            foreach (var occurrence in pastOccurrences)
            {
                // Remove the recurring rule link to make it a standalone transaction
                occurrence.RecurringRuleId = null;
                occurrence.Repetition = Repetition.None;
                occurrence.UpdatedAt = DateTime.Now;
                // Push to server immediately if online to maintain consistency
                await transactionService.UpdateAsync(occurrence, isOnline);
            }
        }

        private async Task PushRuleAsync(RecurringRuleDTO rule) => await TryPushRuleAsync(rule);

        public async Task PushPendingAsync(int uid)
        {
            // 1) rules that never reached the server (no ExternalId)
            var pending = (await recurringRuleRepo.GetPendingPushAsync(uid) ?? []).ToList();

            // 2) rules edited locally whose push did not complete (outbox markers)
            foreach (string name in await syncCursorRepo.ListNamesAsync(SyncCursorKeys.RuleOutboxPrefix) ?? [])
            {
                Guid? ruleId = SyncCursorKeys.ParseGuid(name, SyncCursorKeys.RuleOutboxPrefix);
                RecurringRuleDTO? rule = ruleId.HasValue ? await recurringRuleRepo.GetByIdAsync(ruleId.Value) : null;

                if (rule is null)
                {
                    await syncCursorRepo.DeleteAsync(name); // orphan marker
                    continue;
                }

                if (pending.All(p => p.RecurringRuleId != rule.RecurringRuleId))
                    pending.Add(rule);
            }

            // Failures are kept pending (marker/ExternalId) and retried on the next cycle.
            foreach (var rule in pending)
                await TryPushRuleAsync(rule);
        }

        /// <summary>Records that the rule has local changes that still have to be pushed.</summary>
        private async Task MarkRulePendingAsync(RecurringRuleDTO rule)
        {
            if (rule.RecurringRuleId == Guid.Empty) return;
            await syncCursorRepo.SaveAsync(SyncCursorKeys.RuleOutbox(rule.RecurringRuleId), rule.UpdatedAt);
        }

        // Clears the marker only if no newer edit happened while the push was in flight.
        private async Task ClearRuleMarkerAsync(RecurringRuleDTO rule)
        {
            string name = SyncCursorKeys.RuleOutbox(rule.RecurringRuleId);
            if (await syncCursorRepo.GetAsync(name) == rule.UpdatedAt)
                await syncCursorRepo.DeleteAsync(name);
        }

        /// <summary>
        /// Builds the API request translating LOCAL ids to SERVER ids (account and category).
        /// Returns null when a referenced account/category exists locally but has no server id yet:
        /// pushing it would erase the reference on the server, so the push is deferred.
        /// </summary>
        private async Task<RecurringRuleReq?> BuildRequestAsync(RecurringRuleDTO rule)
        {
            int? accountExternalId = null;
            if (rule.AccountId.HasValue)
            {
                var account = await accountRepo.GetByIdAsync(rule.AccountId.Value);
                if (account is not null)
                {
                    if (account.ExternalId is not > 0) return null;
                    accountExternalId = account.ExternalId;
                }
            }

            // CategoryExternalId is [NotMapped]: it is null whenever the rule was loaded from the database.
            int? categoryExternalId = rule.CategoryExternalId;
            if (categoryExternalId is null && rule.CategoryId != 0)
            {
                var category = await categoryRepo.GetByIdAsync(rule.CategoryId);
                if (category is not null)
                {
                    if (category.ExternalId is not > 0) return null;
                    categoryExternalId = category.ExternalId;
                }
            }

            return new RecurringRuleReq
            {
                RecurringRuleId = rule.RecurringRuleId,
                Description = rule.Description,
                Amount = rule.Amount,
                Type = (int)rule.Type,
                CategoryId = categoryExternalId,
                AccountId = accountExternalId,
                Frequency = (int)rule.Frequency,
                StartDate = rule.StartDate,
                EndDate = rule.EndDate,
                Inactive = rule.Inactive,
                UpdatedAt = rule.UpdatedAt,
            };
        }

        /// <summary>
        /// Tries to deliver the rule. Returns false (rule stays pending) when the server is unreachable
        /// (the API returns 0), a dependency has no server id yet, or the request fails.
        /// </summary>
        private async Task<bool> TryPushRuleAsync(RecurringRuleDTO rule)
        {
            try
            {
                RecurringRuleReq? req = await BuildRequestAsync(rule);
                if (req is null) return false;

                int serverId = await recurringRuleApiRepo.PostAsync(req);
                if (serverId <= 0) return false;

                rule.ExternalId = serverId;
                await recurringRuleRepo.UpdateAsync(rule);
                await ClearRuleMarkerAsync(rule);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[RecurringRuleService] Push of rule {rule.RecurringRuleId} failed: {ex.Message}");
                return false;
            }
        }
    }
}
