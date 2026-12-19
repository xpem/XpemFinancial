using XpemFinancial.Utils;
using XpemFinancial.VMs;

namespace XpemFinancial.Views
{
    public partial class RunwayPage : ContentPage
    {
        private readonly RunwayVM _vm;
        private readonly RunwayChartDrawable _drawable = new();

        public RunwayPage(RunwayVM vm)
        {
            InitializeComponent();

            _vm = vm;
            BindingContext = _vm;

            ChartCanvas.Drawable = _drawable;
        }

        private void OnDataChanged()
        {
            _drawable.BalancePoints = _vm.BalancePoints;
            _drawable.XAxisLabels = _vm.XAxisLabels;
            _drawable.MaxValue = _vm.MaxValue;
            _drawable.ZeroPointIndex = _vm.ZeroPointIndex;

            MainThread.BeginInvokeOnMainThread(() => ChartCanvas.Invalidate());
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();

            // O Shell reaproveita a página, então a inscrição é refeita a cada exibição
            // (o "-=" evita inscrição duplicada).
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
