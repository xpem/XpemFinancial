using Model.DTO;
using Repo;
using Service.Transaction;
using System.Diagnostics;

namespace Service.Recurring
{
    public interface IRecurringScheduler
    {
        /// <summary>
        /// Generates all missing occurrences for the given rules up to the given horizon date.
        /// If no horizon is provided, defaults to today + 6 months.
        /// Only looks back one month, unless <paramref name="fromRuleStart"/> is set: then every
        /// occurrence since the rule's StartDate is generated.
        /// </summary>
        Task GeneratePendingAsync(IEnumerable<RecurringRuleDTO> rules, DateTime? horizon = null, bool fromRuleStart = false);
    }

    public class RecurringScheduler(ITransactionService transactionService, ITransactionRepo transactionRepo) : IRecurringScheduler
    {
        private const int DefaultHorizonInMonths = 6;

        // How far into the past we look for missing occurrences.
        // Gaps older than this are assumed to be intentional deletions and are not regenerated.
        private const int LookbackMonths = 1;

        public async Task GeneratePendingAsync(IEnumerable<RecurringRuleDTO> rules, DateTime? horizon = null, bool fromRuleStart = false)
        {
            if (rules == null || !rules.Any())
                return;

            DateTime defaultHorizon = DateTime.Today.AddMonths(DefaultHorizonInMonths);
            DateTime resolvedHorizon = horizon.HasValue && horizon.Value > defaultHorizon
                ? horizon.Value
                : defaultHorizon;

            // Fix #1: sequential fetches instead of Task.WhenAll to avoid concurrent SQLite
            // readers racing on the same connection pool under write load.
            foreach (var rule in rules)
            {
                var existingTransactions = await transactionService.GetByRecurringRuleIdAsync(rule.RecurringRuleId);
                await ProcessRuleAsync(rule, resolvedHorizon, existingTransactions, fromRuleStart);
            }
        }

        private async Task ProcessRuleAsync(
            RecurringRuleDTO rule,
            DateTime resolvedHorizon,
            IEnumerable<TransactionDTO> existingTransactions,
            bool fromRuleStart)
        {
            if (rule.Inactive)
                return;

            DateTime cutoff = resolvedHorizon;
            if (rule.EndDate.HasValue && rule.EndDate.Value < cutoff)
                cutoff = rule.EndDate.Value;

            // Fix #3: don't walk the entire history from StartDate.
            // Start from max(StartDate, today - LookbackMonths) so ancient gaps that were
            // intentionally deleted are never regenerated, and the loop stays short.
            DateTime lookbackStart = DateTime.Today.AddMonths(-LookbackMonths);
            DateTime effectiveStart = fromRuleStart || rule.StartDate.Date > lookbackStart
                ? rule.StartDate.Date
                : lookbackStart;

            // Fix #2: exclude inactive (soft-deleted) occurrences from the seen-dates set so
            // that a date whose occurrence was deleted is not permanently skipped.
            var existingDates = new HashSet<DateTime>(
                existingTransactions
                    .Where(t => !t.Inactive)
                    .Select(t => t.Date.Date));

            var expectedDates = ComputeExpectedDates(rule.StartDate, effectiveStart, cutoff, rule.Frequency);

            foreach (var date in expectedDates)
            {
                if (existingDates.Contains(date.Date))
                    continue;

                try
                {
                    var occurrence = BuildOccurrence(rule, date);

                    // Req 6.4: Skip generation if deterministic Guid derivation returned Guid.Empty
                    // (indicates invalid RecurringRuleId or default DateTime)
                    if (occurrence.TransactionId == Guid.Empty)
                    {
                        Debug.WriteLine(
                            $"[RecurringScheduler] Skipping occurrence for rule " +
                            $"{rule.RecurringRuleId} on {date:yyyy-MM-dd}: invalid inputs for deterministic Guid.");
                        continue;
                    }

                    // Req 6.3: Deduplication by TransactionId — if an ACTIVE record with this
                    // deterministic Guid already exists, skip generation.
                    // GetByTransactionIdAsync does NOT filter out inactive records, so an inactive
                    // match must fall through to the reactivation branch below instead of being
                    // treated as "already there" (which would leave it inactive forever).
                    var existing = await transactionRepo.GetByTransactionIdAsync(occurrence.TransactionId);
                    if (existing is not null && !existing.Inactive)
                    {
                        existingDates.Add(date.Date);
                        continue;
                    }

                    // An inactive occurrence with this TransactionId exists.
                    // This happens after EditScope.ThisAndFuture soft-deletes future occurrences
                    // and then attempts to regenerate them with the same deterministic TransactionId.
                    if (existing is not null)
                    {
                        // Reactivate and update the existing inactive occurrence instead of creating a new one
                        existing.Inactive = false;
                        existing.Description = occurrence.Description;
                        existing.Amount = occurrence.Amount;
                        existing.Type = occurrence.Type;
                        existing.CategoryId = occurrence.CategoryId;
                        existing.CategoryExternalId = occurrence.CategoryExternalId;
                        existing.AccountId = occurrence.AccountId;
                        existing.AccountExternalId = occurrence.AccountExternalId;
                        existing.Date = occurrence.Date;
                        existing.UpdatedAt = DateTime.Now;
                        await transactionService.UpdateAsync(existing, isOnline: false);
                        existingDates.Add(date.Date);
                        continue;
                    }

                    await transactionService.AddOccurrenceAsync(occurrence);
                    existingDates.Add(date.Date);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        $"[RecurringScheduler] Failed to add occurrence for rule " +
                        $"{rule.RecurringRuleId} on {date:yyyy-MM-dd}: {ex.Message}");
                    throw;
                }
            }
        }

        /// <summary>
        /// Returns all dates produced by stepping from <paramref name="ruleStart"/> that fall
        /// within [<paramref name="windowStart"/>, <paramref name="cutoff"/>], in ascending order.
        ///
        /// We still need <paramref name="ruleStart"/> to compute the correct phase of the
        /// recurrence (e.g. a monthly rule starting on the 15th always lands on the 15th).
        /// The original day-of-month is preserved across steps so that a rule starting on the
        /// 31st correctly lands on 30 or 28/29 when needed, but returns to 31 when possible.
        /// </summary>
        private static List<DateTime> ComputeExpectedDates(
            DateTime ruleStart,
            DateTime windowStart,
            DateTime cutoff,
            Frequency frequency)
        {
            var dates = new List<DateTime>();
            int originalDay = ruleStart.Day;
            DateTime current = ruleStart.Date;
            DateTime cutoffDate = cutoff.Date;
            DateTime windowStartDate = windowStart.Date;

            // Advance from ruleStart until we reach the window, then collect.
            while (current <= cutoffDate)
            {
                if (current >= windowStartDate)
                    dates.Add(current);

                current = Step(current, originalDay, frequency);
            }

            return dates;
        }

        /// <summary>
        /// Advances the date by the given frequency while preserving the original day-of-month.
        /// When the target month has fewer days than <paramref name="originalDay"/>, clamps to
        /// the last day of that month (e.g. day 31 → 28 in February), but restores the
        /// original day in subsequent months that support it.
        /// </summary>
        private static DateTime Step(DateTime date, int originalDay, Frequency frequency) => frequency switch
        {
            Frequency.Monthly => StepMonthly(date, originalDay),
            _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unknown frequency value.")
        };

        private static DateTime StepMonthly(DateTime date, int originalDay)
        {
            int nextMonth = date.Month == 12 ? 1 : date.Month + 1;
            int nextYear = date.Month == 12 ? date.Year + 1 : date.Year;
            int daysInNextMonth = DateTime.DaysInMonth(nextYear, nextMonth);
            int day = Math.Min(originalDay, daysInNextMonth);
            return new DateTime(nextYear, nextMonth, day);
        }

        private static TransactionDTO BuildOccurrence(RecurringRuleDTO rule, DateTime date) => new()
        {
            Description = rule.Description ?? string.Empty,
            Amount = rule.Amount,
            Type = rule.Type,
            // CategoryId = 0 is the sentinel for "no category" in RecurringRuleDTO (int, non-nullable).
            // TransactionDTO.CategoryId is int? — translate 0 → null so we never write an invalid FK.
            CategoryId = rule.CategoryId == 0 ? null : rule.CategoryId,
            AccountId = rule.AccountId,
            RecurringRuleId = rule.RecurringRuleId,
            Repetition = Repetition.Recurring,
            Date = date,
            UserId = rule.UserId,
            TransactionId = DeterministicGuid.FromRecurringRule(rule.RecurringRuleId, date),
        };
    }
}