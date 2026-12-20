using XpemFinancial.VMs.Historic;

namespace XpemFinancial.Views.Historic;

public partial class HistoricPage : ContentPage
{
    public HistoricPage(HistoricVM viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        await ((HistoricVM)BindingContext).Load();
    }
}
