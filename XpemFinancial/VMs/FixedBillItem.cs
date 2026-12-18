namespace XpemFinancial.VMs
{
    /// <summary>One line of the "Contas fixas" block on the main page.</summary>
    public record FixedBillItem(string Key, string Description, string Detail, bool IsMissing);
}
