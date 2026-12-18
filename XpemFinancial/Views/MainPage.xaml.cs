using Service;
using Service.Account;
using Service.Recurring;
using Service.Transaction;
using XpemFinancial.Utils.Services;
using XpemFinancial.VMs;

namespace XpemFinancial.Views
{
    public partial class MainPage : ContentPage
    {
        private readonly MainVM _vm;
        private readonly SyncService _syncService;

        public MainPage(
            IAccountService accountService,
            ITransactionService transactionService,
            IUserSessionService userSessionService,
            IRecurringRuleService recurringRuleService,
            IUserService userService,
            SyncService syncService)
        {
            InitializeComponent();

            _vm = new MainVM(accountService, transactionService, userSessionService, recurringRuleService, userService);
            BindingContext = _vm;
            _syncService = syncService;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _syncService.SyncCompleted += OnSyncCompleted;
            await _vm.InitializeAsync();
        }

        protected override void OnDisappearing()
        {
            _syncService.SyncCompleted -= OnSyncCompleted;
            base.OnDisappearing();
        }

        // A payment recorded on another device may have just arrived.
        private void OnSyncCompleted()
            => MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    await _vm.LoadFixedBillsAsync();
                }
                catch (Exception ex)
                {
                    App.WriteCrashLog("MainPage.FixedBills", ex.ToString());
                }
            });
    }
}
