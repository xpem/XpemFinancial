using XpemFinancial.Utils;
using XpemFinancial.VMs;

namespace XpemFinancial.Views
{
    public partial class AveragesProjectionsPage : ContentPage
    {
        private readonly AveragesProjectionsVM _vm;
        private readonly AveragesChartDrawable _drawable = new();

        public AveragesProjectionsPage(AveragesProjectionsVM vm)
        {
            InitializeComponent();

            _vm = vm;
            BindingContext = _vm;

            ChartCanvas.Drawable = _drawable;
        }

        private void OnDataChanged()
        {
            _drawable.IncomePoints = _vm.IncomePoints;
            _drawable.ExpensePoints = _vm.ExpensePoints;
            _drawable.XAxisPointCount = _vm.XAxisPointCount;
            _drawable.XAxisLabels = _vm.XAxisLabels;
            _drawable.RealPointCount = _vm.RealPointCount;
            _drawable.MaxValue = _vm.MaxValue;
            _drawable.IncomeOutlierIndex = _vm.IncomeOutlierIndex;
            _drawable.ExpenseOutlierIndex = _vm.ExpenseOutlierIndex;
            _drawable.SimulatedProjectionPoints = _vm.SimulatedProjectionPoints;

            MainThread.BeginInvokeOnMainThread(() => ChartCanvas.Invalidate());
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();

            // A página é reaproveitada pelo Shell, então a inscrição precisa ser refeita a cada
            // exibição (o "-=" evita inscrição duplicada).
            _vm.DataChanged -= OnDataChanged;
            _vm.DataChanged += OnDataChanged;

            await _vm.InitializeAsync();
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            _vm.DataChanged -= OnDataChanged;
        }
    }
}
