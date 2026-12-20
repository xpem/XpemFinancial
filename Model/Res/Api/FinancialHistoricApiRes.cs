namespace Model.Resp.Api
{
    public class FinancialHistoricPageApiRes
    {
        public List<FinancialHistoricApiRes> Items { get; set; } = [];

        /// <summary>Cursor of the next page. Null when there is nothing older.</summary>
        public long? NextBeforeId { get; set; }
    }

    public class FinancialHistoricApiRes
    {
        public long Id { get; set; }

        /// <summary>UTC. For offline changes it is when they were synced.</summary>
        public DateTime CreatedAt { get; set; }

        public HistoricEntity EntityType { get; set; }

        public HistoricAction Action { get; set; }

        public string? Title { get; set; }

        public List<FinancialHistoricFieldApiRes> Fields { get; set; } = [];
    }

    public record FinancialHistoricFieldApiRes(string Field, string? Before, string? After);

    // Same values as the server.
    public enum HistoricEntity
    {
        Transaction = 1,
        Account = 2,
        RecurringRule = 3,
        TransactionCategory = 4,
    }

    public enum HistoricAction
    {
        Created = 1,
        Updated = 2,
        Deleted = 3,
        Restored = 4,
    }
}
