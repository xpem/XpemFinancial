using Model.Resp.Api;

namespace Service.Historic
{
    /// <summary>A change ready to be shown.</summary>
    public record HistoricItem(string Header, string When, string? Title, HistoricAction Action, IReadOnlyList<HistoricLine> Lines);

    /// <param name="Value">"before → after" for updates, or just the value.</param>
    public record HistoricLine(string Label, string Value);

    public record HistoricPage(IReadOnlyList<HistoricItem> Items, long? NextBeforeId);
}
