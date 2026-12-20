using ApiRepo;
using Model.Resp.Api;
using NSubstitute;
using Service.Historic;
using Xunit;

namespace RecurringTests;

public class HistoricServiceTests
{
    private readonly IFinancialHistoricApiRepo _api = Substitute.For<IFinancialHistoricApiRepo>();

    private async Task<HistoricItem> ItemAsync(HistoricAction action, params FinancialHistoricFieldApiRes[] fields)
    {
        _api.GetAsync(null, null, null).Returns(new FinancialHistoricPageApiRes
        {
            Items = [new() { Id = 1, EntityType = HistoricEntity.Transaction, Action = action, Title = "Mercado", CreatedAt = new DateTime(2026, 12, 19, 15, 0, 0), Fields = [.. fields] }],
        });
        return Assert.Single((await new HistoricService(_api).GetAsync())!.Items);
    }

    // The currency symbol is followed by a non-breaking space.
    private static string Plain(string value) => value.Replace('\u00A0', ' ');

    [Fact]
    public async Task Update_ShowsBeforeAndAfter()
    {
        var item = await ItemAsync(HistoricAction.Updated,
            new("Amount", "-1100.00", "-1250.50"), new("AccountId", "Corrente", "Poupança"), new("Date", "2026-12-01", "2026-12-02"),
            new("Type", "Expense", "Transfer"), new("Note", null, "x"));

        Assert.Equal("Transação alterada", item.Header);
        Assert.Equal("Mercado", item.Title);
        Assert.Equal(new DateTime(2026, 12, 19, 15, 0, 0, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm"), item.When);
        Assert.Equal(
            ["Valor: R$ 1.100,00 → R$ 1.250,50", "Conta: Corrente → Poupança", "Data: 01/12/2026 → 02/12/2026", "Tipo: Despesa → Transferência", "Observação: vazio → x"],
            item.Lines.Select(l => $"{l.Label}: {Plain(l.Value)}"));
    }

    [Fact]
    public async Task Update_KeepsTheSignWhenItChanged()
    {
        var item = await ItemAsync(HistoricAction.Updated, new FinancialHistoricFieldApiRes("Amount", "-10.00", "10.00"));

        Assert.Equal("-R$ 10,00 → R$ 10,00", Plain(item.Lines[0].Value));
    }

    [Theory]
    [InlineData("Transfer", "R$ 100,00")]
    [InlineData("Adjustment", "-R$ 100,00")]
    public async Task Deleted_ShowsTheValuesWithoutRepeatingTheTitle(string type, string amount)
    {
        var item = await ItemAsync(HistoricAction.Deleted,
            new("Description", null, "Mercado"), new("Type", null, type), new("Amount", null, "-100.00"), new("Repetition", null, "None"));

        Assert.Equal("Transação excluída", item.Header);
        Assert.Equal(["Tipo", "Valor"], item.Lines.Select(l => l.Label));
        Assert.Equal(amount, Plain(item.Lines[1].Value));
    }

    [Fact]
    public async Task EmptyPage_ContinuesUntilThereIsSomethingToShow()
    {
        var guid = Guid.NewGuid();
        _api.GetAsync(HistoricEntity.Account, guid, null).Returns(new FinancialHistoricPageApiRes { NextBeforeId = 9 });
        _api.GetAsync(HistoricEntity.Account, guid, 9).Returns(new FinancialHistoricPageApiRes { Items = [new() { Id = 5, EntityType = HistoricEntity.Account }] });

        var page = await new HistoricService(_api).GetAsync(HistoricEntity.Account, guid);

        Assert.Single(page!.Items);
        Assert.Null(page.NextBeforeId);
    }

    [Fact]
    public async Task ServerUnavailable_ReturnsNull()
    {
        _api.GetAsync(null, null, null).Returns((FinancialHistoricPageApiRes?)null);

        Assert.Null(await new HistoricService(_api).GetAsync());
    }
}
