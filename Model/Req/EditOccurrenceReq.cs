using Model.DTO;

namespace Model.Req
{
    public enum EditScope
    {
        ThisOnly,
        ThisAndFuture,
        All,
    }

    public class EditOccurrenceReq
    {
        public int TransactionId { get; set; }

        public Guid RecurringRuleId { get; set; }

        public EditScope Scope { get; set; }

        public required RecurringRuleDTO UpdatedRule { get; set; }

        /// <summary>
        /// Note of the edited occurrence only (rules have no note). Null keeps the current one; empty clears it.
        /// </summary>
        public string? Note { get; set; }
    }
}
