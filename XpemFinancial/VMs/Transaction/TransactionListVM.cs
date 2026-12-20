using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Model.DTO;
using Service;
using Service.Account;
using Service.Category;
using Service.Transaction;
using System.Collections.ObjectModel;
using XpemFinancial.Views;

namespace XpemFinancial.VMs.Transaction
{
    public partial class TransactionListVM(
        ITransactionService transactionService,
        IUserSessionService userSessionService,
        IAccountService accountService,
        ICategoryService categoryService) : VMBase
    {
        [ObservableProperty] public partial string MonthYearDisplay { get; set; } = string.Empty;
        [ObservableProperty] public partial ObservableCollection<TransactionDTO> Transactions { get; set; } = [];
        // FilteredTransactions holds only the pages shown so far; _filteredAll holds every match.
        [ObservableProperty] public partial ObservableCollection<TransactionDTO> FilteredTransactions { get; set; } = [];
        [ObservableProperty] public partial int FilteredCount { get; set; }
        [ObservableProperty] public partial TransactionDTO? SelectedTransaction { get; set; }
        [ObservableProperty] public partial bool HasMultipleAccounts { get; set; }

        // Search fields
        [ObservableProperty] public partial string SearchDescription { get; set; } = string.Empty;
        [ObservableProperty] public partial DateTime StartDate { get; set; } = DateTime.Now.AddMonths(-1);
        [ObservableProperty] public partial DateTime EndDate { get; set; } = DateTime.Now;

        // Period filter: 0 = selected month (navigable), 1 = all time, 2 = custom range
        private const int PeriodMonth = 0;
        private const int PeriodAll = 1;
        private const int PeriodCustom = 2;
        public string[] PeriodOptions { get; } = ["Mês selecionado", "Todo o período", "Intervalo personalizado"];
        [ObservableProperty] public partial int SelectedPeriodIndex { get; set; } = PeriodMonth;
        [ObservableProperty] public partial bool IsMonthPeriod { get; set; } = true;
        [ObservableProperty] public partial bool IsCustomPeriod { get; set; }
        [ObservableProperty] public partial ObservableCollection<CategoryDTO> AvailableCategories { get; set; } = [];
        [ObservableProperty] public partial CategoryDTO? SelectedCategory { get; set; }
        [ObservableProperty] public partial bool FilterIncomeOnly { get; set; }
        [ObservableProperty] public partial bool FilterExpenseOnly { get; set; }
        [ObservableProperty] public partial bool ShowFilters { get; set; } = false;

        private DateTime _selectedDate;
        private int? _currentUserId;
        private const int PageSize = 50;
        private List<TransactionDTO> _filteredAll = [];
        private bool _suppressReload;
        private bool _reloadPending;

        partial void OnSelectedPeriodIndexChanged(int value)
        {
            IsMonthPeriod = value == PeriodMonth;
            IsCustomPeriod = value == PeriodCustom;
            if (!_suppressReload) _ = ReloadAsync();
        }

        partial void OnStartDateChanged(DateTime value)
        {
            if (!_suppressReload && IsCustomPeriod) _ = ReloadAsync();
        }

        partial void OnEndDateChanged(DateTime value)
        {
            if (!_suppressReload && IsCustomPeriod) _ = ReloadAsync();
        }

        partial void OnSelectedTransactionChanged(TransactionDTO? oldValue, TransactionDTO? newValue)
        {
            if (newValue == null) return;
            GoToTransactionEditCommand.Execute(newValue.Id);
        }

        partial void OnSearchDescriptionChanged(string value) => ApplyFilters();
        partial void OnSelectedCategoryChanged(CategoryDTO? value) => ApplyFilters();
        partial void OnFilterIncomeOnlyChanged(bool value)
        {
            if (value) FilterExpenseOnly = false;
            ApplyFilters();
        }
        partial void OnFilterExpenseOnlyChanged(bool value)
        {
            if (value) FilterIncomeOnly = false;
            ApplyFilters();
        }

        public async Task InitializeAsync()
        {
            var user = await userSessionService.GetCurrentUserAsync();
            if (user != null)
            {
                _currentUserId = user.Id;

                var activeAccounts = await accountService.GetActiveAsync(user.Id);
                HasMultipleAccounts = activeAccounts.Count > 1;

                // Load categories
                var categories = await categoryService.GetAllAsync();
                AvailableCategories = new ObservableCollection<CategoryDTO>(categories.OrderBy(c => c.Name));
            }

            _selectedDate = DateTime.Now;
            await ReloadAsync();
        }

        [RelayCommand]
        private async Task LoadPreviousPeriod()
        {
            _selectedDate = _selectedDate.AddMonths(-1);
            await ReloadAsync();
        }

        [RelayCommand]
        private async Task LoadNextPeriod()
        {
            _selectedDate = _selectedDate.AddMonths(1);
            await ReloadAsync();
        }

        [RelayCommand]
        private async Task ClearFilters()
        {
            // Reset everything first and reload only once at the end
            _suppressReload = true;
            try
            {
                SearchDescription = string.Empty;
                SelectedCategory = null;
                FilterIncomeOnly = false;
                FilterExpenseOnly = false;
                StartDate = DateTime.Now.AddMonths(-1);
                EndDate = DateTime.Now;
                SelectedPeriodIndex = PeriodMonth;
                _selectedDate = DateTime.Now;
            }
            finally
            {
                _suppressReload = false;
            }

            await ReloadAsync();
        }

        [RelayCommand]
        private void ToggleFilters()
        {
            ShowFilters = !ShowFilters;
        }

        // Serializes loads; a request made while one is running is replayed afterwards
        // so the list never ends up showing a stale period.
        private async Task ReloadAsync()
        {
            if (IsBusy)
            {
                _reloadPending = true;
                return;
            }

            do
            {
                _reloadPending = false;
                await LoadTransactionsAsync();
            }
            while (_reloadPending);
        }

        private async Task LoadTransactionsAsync()
        {
            try
            {
                IsBusy = true;

                IEnumerable<TransactionDTO> loaded;
                switch (SelectedPeriodIndex)
                {
                    case PeriodAll:
                        MonthYearDisplay = "TODO O PERÍODO";
                        loaded = await transactionService.GetByDateRangeAsync(new DateTime(1900, 1, 1), DateTime.MaxValue);
                        break;

                    case PeriodCustom:
                        var start = StartDate.Date;
                        var end = EndDate.Date.AddDays(1).AddTicks(-1); // include the whole end day
                        if (end < start)
                        {
                            // Invalid range while the user is still picking dates: keep the current list.
                            return;
                        }
                        MonthYearDisplay = $"{start:dd/MM/yyyy} - {end:dd/MM/yyyy}";
                        loaded = await transactionService.GetByDateRangeAsync(start, end);
                        break;

                    default:
                        MonthYearDisplay = _selectedDate.ToString("MMMM yyyy").ToUpper();
                        loaded = await transactionService.GetByMonthYear(_selectedDate);
                        break;
                }

                Transactions = new ObservableCollection<TransactionDTO>(loaded.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id));

                ApplyFilters();
            }
            catch (Exception ex)
            {
                await ShowMessage("Erro", $"Erro ao carregar transações: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void ApplyFilters()
        {
            var filtered = Transactions.AsEnumerable();

            // Filter by description
            if (!string.IsNullOrWhiteSpace(SearchDescription))
            {
                filtered = filtered.Where(t => t.Description.Contains(SearchDescription, StringComparison.OrdinalIgnoreCase));
            }

            // Filter by category
            if (SelectedCategory != null)
            {
                filtered = filtered.Where(t => t.Category?.Id == SelectedCategory.Id);
            }

            // Filter by type
            if (FilterIncomeOnly)
            {
                filtered = filtered.Where(t => t.Amount > 0);
            }
            else if (FilterExpenseOnly)
            {
                filtered = filtered.Where(t => t.Amount < 0);
            }

            _filteredAll = filtered.ToList();
            FilteredCount = _filteredAll.Count;

            // Show only the first page; the rest is appended while the user scrolls.
            FilteredTransactions = new ObservableCollection<TransactionDTO>(_filteredAll.Take(PageSize));
        }

        [RelayCommand]
        private void LoadMoreTransactions()
        {
            var shown = FilteredTransactions.Count;
            if (shown >= _filteredAll.Count) return;

            foreach (var transaction in _filteredAll.Skip(shown).Take(PageSize))
                FilteredTransactions.Add(transaction);
        }

        [RelayCommand]
        private async Task GoToTransactionEdit(int transactionId)
        {
            SelectedTransaction = null;
            await Shell.Current.GoToAsync($"{nameof(TransactionEditPage)}?TransactionId={transactionId}");
        }

        [RelayCommand]
        private async Task GoToNewTransaction()
        {
            await Shell.Current.GoToAsync(nameof(TransactionEditPage));
        }

        [RelayCommand]
        private async Task ExportToCsv()
        {
            if (_filteredAll.Count == 0)
            {
                await ShowMessage("Aviso", "Não há transações para exportar.");
                return;
            }

            try
            {
                IsBusy = true;

                // Generate CSV content with UTF-8 BOM for Excel compatibility
                var csv = new System.Text.StringBuilder();
                
                // Add header
                csv.AppendLine("Data,Descrição,Categoria,Conta,Valor,Tipo,Recorrente");

                foreach (var transaction in _filteredAll)
                {
                    var tipo = transaction.Amount >= 0 ? "Entrada" : "Saída";
                    var recorrente = transaction.RecurringRuleId.HasValue ? "Sim" : "Não";
                    
                    var line = $"{transaction.Date:dd/MM/yyyy}," +
                               $"\"{EscapeCsvField(transaction.Description)}\"," +
                               $"\"{EscapeCsvField(transaction.Category?.Name ?? "")}\"," +
                               $"\"{EscapeCsvField(transaction.Account?.Name ?? "")}\"," +
                               $"\"{transaction.Amount:F2}\"," +
                               $"{tipo}," +
                               $"{recorrente}";
                    csv.AppendLine(line);
                }

                // Add summary
                var totalEntradas = _filteredAll.Where(t => t.Amount > 0).Sum(t => t.Amount);
                var totalSaidas = _filteredAll.Where(t => t.Amount < 0).Sum(t => t.Amount);
                var saldo = totalEntradas + totalSaidas;
                
                csv.AppendLine();
                csv.AppendLine("Resumo");
                csv.AppendLine($"Total de Entradas,\"{totalEntradas:F2}\"");
                csv.AppendLine($"Total de Saídas,\"{totalSaidas:F2}\"");
                csv.AppendLine($"Saldo,\"{saldo:F2}\"");
                csv.AppendLine($"Período,{MonthYearDisplay}");

                // Generate filename with timestamp
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                var fileName = $"transacoes_{timestamp}.csv";

                // Save file with UTF-8 encoding (with BOM for Excel)
                var filePath = Path.Combine(FileSystem.CacheDirectory, fileName);
                var encoding = new System.Text.UTF8Encoding(true); // true = include BOM
                await File.WriteAllTextAsync(filePath, csv.ToString(), encoding);

                // Share the file
                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = "Exportar Transações",
                    File = new ShareFile(filePath)
                });
            }
            catch (Exception ex)
            {
                await ShowMessage("Erro", $"Erro ao exportar: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        private static string EscapeCsvField(string field)
        {
            if (string.IsNullOrEmpty(field))
                return field;
            
            // Escape double quotes by doubling them
            return field.Replace("\"", "\"\"");
        }
    }
}
