using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Model.Resp.Api;
using Service.Historic;
using System.Collections.ObjectModel;
using XpemFinancial.Utils;

namespace XpemFinancial.VMs.Historic;

/// <summary>Changes of every record or, when opened from one of them, only its own. Read-only.</summary>
public partial class HistoricVM(IHistoricService historicService) : VMBase, IQueryAttributable
{
    private HistoricEntity? _entityType;
    private Guid? _entityGuid;
    private long? _nextBeforeId;

    [ObservableProperty] public partial ObservableCollection<HistoricItem> Items { get; set; } = [];

    /// <summary>Shown in place of the list: nothing recorded, no connection or an error.</summary>
    [ObservableProperty] public partial string? Message { get; set; }

    public static Task OpenAsync(HistoricEntity entityType, Guid entityGuid)
        => Shell.Current.GoToAsync($"{nameof(Views.Historic.HistoricPage)}?EntityType={(int)entityType}&EntityGuid={entityGuid}");

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("EntityType", out var type) && int.TryParse(type?.ToString(), out int entityType)
            && query.TryGetValue("EntityGuid", out var guid) && Guid.TryParse(guid?.ToString(), out Guid entityGuid))
        {
            _entityType = (HistoricEntity)entityType;
            _entityGuid = entityGuid;
        }
    }

    [RelayCommand]
    public async Task Load()
    {
        if (IsBusy) return;

        _nextBeforeId = null;
        await LoadPageAsync(firstPage: true);
    }

    [RelayCommand]
    private async Task LoadMore()
    {
        if (IsBusy || _nextBeforeId is null) return;

        await LoadPageAsync(firstPage: false);
    }

    private async Task LoadPageAsync(bool firstPage)
    {
        IsBusy = true;
        try
        {
            var page = IsOn ? await historicService.GetAsync(_entityType, _entityGuid, _nextBeforeId) : null;

            if (page is null)
            {
                await ReportAsync("O histórico fica no servidor. Conecte-se à internet para consultar.");
                return;
            }

            if (firstPage) Items = [];

            foreach (var item in page.Items)
                Items.Add(item);

            _nextBeforeId = page.NextBeforeId;
            Message = Items.Count == 0 ? "Nenhuma alteração registrada." : null;
        }
        catch (UnauthorizedAccessException)
        {
            await SessionExpiredHandler.HandleAsync();
        }
        catch (Exception)
        {
            await ReportAsync("Não foi possível carregar o histórico. Tente novamente.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // What is already on screen is kept.
    private async Task ReportAsync(string message)
    {
        if (Items.Count == 0) Message = message;
        else await ShowMessage("Aviso", message);
    }
}
