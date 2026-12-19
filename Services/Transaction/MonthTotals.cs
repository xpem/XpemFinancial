using Model.DTO;

namespace Service.Transaction
{
    /// <summary>
    /// Totals of a month's transactions. Transfers are never income nor expense, but within a single account
    /// they change the balance, so they have their own total. Across all accounts they cancel out.
    /// </summary>
    public record MonthTotals(decimal Income, decimal Expense, decimal Transfers, bool HasTransfers)
    {
        /// <param name="transactions">The month list, already filtered by account when <paramref name="singleAccount"/>.</param>
        /// <param name="singleAccount">True when the list is the view of one account.</param>
        public static MonthTotals Calculate(IReadOnlyCollection<TransactionDTO> transactions, bool singleAccount)
        {
            var transfers = singleAccount
                ? transactions.Where(t => t.Type == TransactionType.Transfer).ToList()
                : [];

            return new MonthTotals(
                transactions.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount),
                transactions.Where(t => t.Type is not (TransactionType.Income or TransactionType.Transfer)).Sum(t => t.Amount),
                transfers.Sum(t => t.DisplayAmount),
                transfers.Count > 0);
        }
    }
}
