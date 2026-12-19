using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Model.DTO;
using Service;
using Service.Account;
using Service.Planning;
using Service.Transaction;
using System.Globalization;

namespace XpemFinancial.VMs
{
    /// <summary>
    /// Fôlego financeiro: quanto tempo a reserva dura se a renda principal parar, e a projeção
    /// do saldo dessa reserva nos próximos 12 meses.
    /// </summary>
    public partial class RunwayVM(
        ITransactionService transactionService,
        IAccountService accountService,
        IUserSessionService userSessionService) : VMBase
    {
        private static readonly string[] MonthAbbreviations =
            ["Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez"];

        /// <summary>Meses completos (sem o mês atual, que ainda está em andamento) usados nas medianas.</summary>
        private const int HistoryMonths = 6;

        /// <summary>Meses projetados no gráfico; o gráfico tem um ponto a mais, o de hoje.</summary>
        private const int ProjectionMonths = 12;

        /// <summary>Até quantos meses à frente procurar parcelas já lançadas (10 anos).</summary>
        private const int MaxInstallmentMonths = 120;

        /// <summary>Abaixo disso o fôlego é mostrado, mas com aviso de que o histórico é curto.</summary>
        private const int ComfortableClosedMonths = 3;

        private static readonly CultureInfo PtBr = new("pt-BR");

        private const string LostIncomeKey = "runway.lostIncome";
        private const string ExtraReserveKey = "runway.extraReserve";
        private const string ScopeChosenKey = "runway.scopeChosen";
        private const string UsesAllBalanceKey = "runway.usesAllBalance";
        private const string ReserveMonthsKey = "runway.reserveMonths";

        // ---- Distribuição do dinheiro (conta corrente, reserva e excedente) ----

        /// <summary>Quantos meses de gastos a reserva de emergência deve cobrir.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ReserveMonthsText))]
        public partial int ReserveMonths { get; set; } = MoneyDistribution.DefaultReserveMonths;

        public string ReserveMonthsText => $"{ReserveMonths} {(ReserveMonths == 1 ? "mês" : "meses")} de gastos";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDistributionAdvice))]
        public partial string DistributionAdvice { get; set; } = string.Empty;

        public bool HasDistributionAdvice => DistributionAdvice.Length > 0;

        [ObservableProperty] public partial bool HasDistribution { get; set; }
        [ObservableProperty] public partial string DistributionCheckingTitle { get; set; } = string.Empty;
        [ObservableProperty] public partial string DistributionCheckingStatus { get; set; } = string.Empty;
        [ObservableProperty] public partial string DistributionReserveTitle { get; set; } = string.Empty;
        [ObservableProperty] public partial string DistributionReserveStatus { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDistributionSurplus))]
        public partial string DistributionSurplusStatus { get; set; } = string.Empty;

        public bool HasDistributionSurplus => DistributionSurplusStatus.Length > 0;

        partial void OnReserveMonthsChanged(int value)
        {
            if (!_loadingPreferences) Preferences.Default.Set(ReserveMonthsKey, value);
            RecomputeDistribution();
        }

        [RelayCommand]
        private void IncreaseReserveMonths()
            => ReserveMonths = Math.Min(ReserveMonths + 1, MoneyDistribution.MaxReserveMonths);

        [RelayCommand]
        private void DecreaseReserveMonths()
            => ReserveMonths = Math.Max(ReserveMonths - 1, MoneyDistribution.MinReserveMonths);

        /// <summary>Renda mensal que o usuário deixaria de receber.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSuggestion))]
        public partial string LostIncomeText { get; set; } = "0,00";

        // Renda principal provável, descoberta no histórico; o usuário confirma com um toque.
        private MainIncomeSuggestion? _suggestion;

        private string? SuggestedAmountText => _suggestion?.MonthlyAmount.ToString("N2", PtBr);

        /// <summary>Há uma sugestão e o campo ainda não tem esse valor.</summary>
        public bool HasSuggestion => _suggestion is not null && LostIncomeText != SuggestedAmountText;

        public string SuggestionText => _suggestion is null
            ? string.Empty
            : $"Renda principal provável: {_suggestion.Description}, {_suggestion.MonthlyAmount.ToString("C", PtBr)} por mês " +
              $"(presente em {_suggestion.MonthsPresent} de {_closedMonths} meses).";

        [RelayCommand]
        private void UseSuggestedIncome()
        {
            if (SuggestedAmountText is { } amount) LostIncomeText = amount;
        }

        /// <summary>Valores a receber de uma vez (rescisão, FGTS, seguro-desemprego), somados à reserva.</summary>
        [ObservableProperty] public partial string ExtraReserveText { get; set; } = "0,00";
        [ObservableProperty] public partial string SubtitleText { get; set; } = string.Empty;
        [ObservableProperty] public partial string Headline { get; set; } = "—";
        [ObservableProperty] public partial string Detail { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasNote))]
        public partial string Note { get; set; } = string.Empty;

        public bool HasNote => Note.Length > 0;

        /// <summary>
        /// Quando true, a reserva é o saldo de todas as contas (exceto benefícios), não só poupança/investimentos.
        /// Começa ligado se o usuário não tem conta de poupança/investimentos; depois que ele mexe, a escolha dele vale.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ScopeText))]
        public partial bool UsesAllBalance { get; set; }

        public string ScopeText =>
            (UsesAllBalance
                ? "Reserva: saldo de todas as contas ativas, exceto benefícios (VA/VR). "
                : "Reserva: contas de poupança/investimentos ativas. ")
            + $"Entradas e gasto base: mediana dos últimos {HistoryMonths} meses completos, sem contar parcelamentos. " +
              "Parcelas já lançadas entram nos meses em que vencem. Os valores extras são somados à reserva de uma vez.";

        /// <summary>Text description of the chart for screen readers.</summary>
        [ObservableProperty] public partial string ChartSummary { get; set; } = string.Empty;

        /// <summary>Saldo da reserva de hoje (ponto 1) até daqui a 12 meses (ponto 13).</summary>
        public List<ChartPoint> BalancePoints { get; private set; } = [];

        /// <summary>Rótulos do eixo X ("dez/26" ..), um por ponto.</summary>
        public string[] XAxisLabels { get; private set; } = [];

        public decimal MaxValue { get; private set; } = 1;

        /// <summary>Ponto (1-based) em que a reserva zera dentro da janela de 12 meses; null se sobra dinheiro no fim.</summary>
        public int? ZeroPointIndex { get; private set; }

        /// <summary>Raised quando os dados mudam, para o GraphicsView se invalidar.</summary>
        public event Action? DataChanged;

        // Base do cálculo, carregada uma vez e reaproveitada enquanto o usuário digita.
        private List<AccountDTO> _accounts = [];
        private decimal _income;

        /// <summary>Gasto base: mediana dos meses completos, sem as parcelas (elas entram à parte, mês a mês).</summary>
        private decimal _expense;

        /// <summary>Parcelas já lançadas por mês; o item 0 é o mês seguinte ao atual.</summary>
        private List<decimal> _installmentsByMonth = [];

        private int _closedMonths;
        private bool _scopeChosenByUser;
        private bool _applyingScopeDefault;
        private bool _preferencesLoaded;
        private bool _loadingPreferences;

        partial void OnLostIncomeTextChanged(string value)
        {
            if (!_loadingPreferences) Preferences.Default.Set(LostIncomeKey, value);
            Recompute();
        }

        partial void OnExtraReserveTextChanged(string value)
        {
            if (!_loadingPreferences) Preferences.Default.Set(ExtraReserveKey, value);
            Recompute();
        }

        partial void OnUsesAllBalanceChanged(bool value)
        {
            if (!_applyingScopeDefault)
            {
                _scopeChosenByUser = true;

                if (!_loadingPreferences)
                {
                    Preferences.Default.Set(ScopeChosenKey, true);
                    Preferences.Default.Set(UsesAllBalanceKey, value);
                }
            }

            Recompute();
        }

        /// <summary>Recupera o que o usuário digitou na última visita; roda uma vez por tela.</summary>
        private void LoadPreferences()
        {
            if (_preferencesLoaded) return;
            _preferencesLoaded = true;

            _loadingPreferences = true;
            try
            {
                LostIncomeText = Preferences.Default.Get(LostIncomeKey, LostIncomeText);
                ExtraReserveText = Preferences.Default.Get(ExtraReserveKey, ExtraReserveText);
                ReserveMonths = Math.Clamp(
                    Preferences.Default.Get(ReserveMonthsKey, ReserveMonths),
                    MoneyDistribution.MinReserveMonths, MoneyDistribution.MaxReserveMonths);

                if (Preferences.Default.Get(ScopeChosenKey, false))
                {
                    _scopeChosenByUser = true;
                    UsesAllBalance = Preferences.Default.Get(UsesAllBalanceKey, false);
                }
            }
            finally
            {
                _loadingPreferences = false;
            }
        }

        public async Task InitializeAsync()
        {
            LoadPreferences();
            IsBusy = true;

            try
            {
                var today = DateTime.Today;
                var currentMonthStart = new DateTime(today.Year, today.Month, 1);
                var from = currentMonthStart.AddMonths(-HistoryMonths);
                var to = currentMonthStart.AddDays(-1);

                var transactions = (await transactionService.GetByDateRangeAsync(from, to)).ToList();

                var months = Enumerable.Range(0, HistoryMonths).Select(i => from.AddMonths(i)).ToList();

                var incomeByMonth = transactions
                    .Where(t => t.Type == TransactionType.Income)
                    .GroupBy(t => (t.Date.Year, t.Date.Month))
                    .ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));

                // Parcelas ficam fora do gasto base: as que ainda vão vencer entram mês a mês (veja abaixo),
                // e contar também as passadas na mediana as contaria duas vezes.
                var expenseByMonth = transactions
                    .Where(t => t.Type == TransactionType.Expense && t.Repetition != Repetition.Monthly)
                    .GroupBy(t => (t.Date.Year, t.Date.Month))
                    .ToDictionary(g => g.Key, g => g.Sum(t => Math.Abs(t.Amount)));

                // Mês sem nenhuma transação (de qualquer tipo) é "ainda sem dados", não um mês de zero real.
                var monthsWithData = transactions.Select(t => (t.Date.Year, t.Date.Month)).ToHashSet();
                var monthsToUse = months.Where(m => monthsWithData.Contains((m.Year, m.Month))).ToList();

                _closedMonths = monthsToUse.Count;
                _income = Median(monthsToUse.Select(m => incomeByMonth.GetValueOrDefault((m.Year, m.Month))).ToList());
                _expense = Median(monthsToUse.Select(m => expenseByMonth.GetValueOrDefault((m.Year, m.Month))).ToList());

                _suggestion = MainIncomeSuggester.Suggest(
                    transactions.Where(t => t.Type == TransactionType.Income), _closedMonths);
                OnPropertyChanged(nameof(HasSuggestion));
                OnPropertyChanged(nameof(SuggestionText));

                _installmentsByMonth = await LoadInstallmentsByMonthAsync(currentMonthStart);
                _accounts = await LoadAccountsWithBalanceAsync();

                if (!_scopeChosenByUser)
                {
                    _applyingScopeDefault = true;
                    UsesAllBalance = !RunwayCalculator.HasSavingsAccount(_accounts);
                    _applyingScopeDefault = false;
                }

                SubtitleText = _closedMonths == 0
                    ? "Sem dados suficientes para estimar o fôlego."
                    : $"Se a renda principal parar, por quanto tempo a reserva dura. Base: {_closedMonths} {(_closedMonths == 1 ? "mês completo" : "meses completos")}.";

                XAxisLabels = Enumerable.Range(0, ProjectionMonths + 1)
                    .Select(i => today.AddMonths(i))
                    .Select(m => $"{MonthAbbreviations[m.Month - 1]}/{m.Year % 100:00}")
                    .ToArray();

                Recompute();
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>
        /// Parcelas de despesas já lançadas para os meses seguintes ao atual (o atual já está no saldo).
        /// O app grava todas as parcelas de uma compra de uma vez, com data futura.
        /// Lançamentos de regras recorrentes não entram: já estão no gasto base.
        /// </summary>
        private async Task<List<decimal>> LoadInstallmentsByMonthAsync(DateTime currentMonthStart)
        {
            var nextMonthStart = currentMonthStart.AddMonths(1);
            var to = currentMonthStart.AddMonths(MaxInstallmentMonths + 1).AddDays(-1);

            var future = await transactionService.GetByDateRangeAsync(nextMonthStart, to);

            var byMonth = future
                .Where(t => t.Type == TransactionType.Expense && t.Repetition == Repetition.Monthly)
                .GroupBy(t => (t.Date.Year - nextMonthStart.Year) * 12 + t.Date.Month - nextMonthStart.Month)
                .ToDictionary(g => g.Key, g => g.Sum(t => Math.Abs(t.Amount)));

            if (byMonth.Count == 0) return [];

            return Enumerable.Range(0, byMonth.Keys.Max() + 1)
                .Select(i => byMonth.GetValueOrDefault(i))
                .ToList();
        }

        /// <summary>
        /// Contas ativas com o saldo atual calculado pelas transações — o mesmo que a tela de contas mostra.
        /// O <see cref="AccountDTO.CurrentBalance"/> gravado na conta pode estar defasado.
        /// </summary>
        private async Task<List<AccountDTO>> LoadAccountsWithBalanceAsync()
        {
            var user = await userSessionService.GetCurrentUserAsync();
            if (user is null) return [];

            var accounts = await accountService.GetActiveAsync(user.Id);

            foreach (var account in accounts)
                account.CurrentBalance = await transactionService.GetBalanceAsync(account.Id) ?? 0;

            return accounts;
        }

        /// <summary>
        /// Recalcula resultado e gráfico a partir da base já carregada — puro, sem I/O, para reagir
        /// enquanto o usuário digita.
        /// </summary>
        private void Recompute()
        {
            RecomputeDistribution();

            if (_closedMonths == 0)
            {
                Headline = "—";
                Detail = "Ainda não há um mês completo com dados para estimar o fôlego.";
                Note = string.Empty;
                BalancePoints = [];
                ZeroPointIndex = null;
                MaxValue = 1;
                ChartSummary = string.Empty;
                DataChanged?.Invoke();
                return;
            }

            decimal.TryParse(LostIncomeText, NumberStyles.Currency, PtBr, out decimal lostIncome);
            decimal.TryParse(ExtraReserveText, NumberStyles.Currency, PtBr, out decimal extraReserve);
            extraReserve = Math.Max(extraReserve, 0);

            decimal accountsReserve = RunwayCalculator.SumReserve(_accounts, UsesAllBalance);
            decimal reserve = accountsReserve + extraReserve;
            RunwayResult result = RunwayCalculator.Calculate(reserve, _expense, _income, lostIncome, _installmentsByMonth);

            string reserveText = result.Reserve.ToString("C", PtBr)
                + (extraReserve > 0 ? $" (com {extraReserve.ToString("C", PtBr)} de valores extras)" : string.Empty);
            string installmentsText = result.ScheduledExtraTotal > 0
                ? $" Parcelas já lançadas somam {result.ScheduledExtraTotal.ToString("C", PtBr)} nos próximos meses."
                : string.Empty;

            if (result.Status == RunwayStatus.NeverRunsOut)
            {
                Headline = "A reserva não acaba";
                Detail =
                    $"Reserva de {reserveText}. As entradas restantes ({result.RemainingIncome.ToString("C", PtBr)}) cobrem o gasto base ({result.MonthlyExpense.ToString("C", PtBr)})." +
                    installmentsText;
            }
            else
            {
                decimal months = result.Months!.Value;
                Headline = $"{months.ToString("0.0", PtBr)} {(months == 1m ? "mês" : "meses")}";
                Detail =
                    $"Reserva de {reserveText}. Gasto base de {result.MonthlyExpense.ToString("C", PtBr)} menos " +
                    $"{result.RemainingIncome.ToString("C", PtBr)} de entradas restantes: saem {result.MonthlyBurn.ToString("C", PtBr)} por mês." +
                    installmentsText;
            }

            var notes = new List<string>();
            if (lostIncome <= 0)
                notes.Add("Informe a renda mensal que deixaria de receber.");
            if (reserve <= 0)
                notes.Add(extraReserve > 0 ? "A reserva é só o valor extra informado." : UsesAllBalance
                    ? "Seu saldo atual não é positivo."
                    : "Nenhuma conta de poupança/investimentos com saldo foi encontrada.");
            if (_closedMonths < ComfortableClosedMonths)
                notes.Add($"Estimativa com apenas {_closedMonths} {(_closedMonths == 1 ? "mês completo" : "meses completos")} de histórico.");

            Note = string.Join(" ", notes);

            var balance = RunwayCalculator.ProjectBalance(result.Reserve, result.BaseNet, ProjectionMonths, _installmentsByMonth);
            BalancePoints = balance.Select((value, i) => new ChartPoint(i + 1, value)).ToList();
            MaxValue = Math.Max(result.Reserve, 1);

            int zeroIndex = result.Status == RunwayStatus.Consumed ? balance.ToList().FindIndex(v => v == 0) : -1;
            ZeroPointIndex = zeroIndex >= 0 ? zeroIndex + 1 : null;

            ChartSummary = ZeroPointIndex is { } zero
                    ? $"Gráfico da reserva nos próximos {ProjectionMonths} meses: começa em {result.Reserve:C2} e zera no mês {zero - 1}."
                    : $"Gráfico da reserva nos próximos {ProjectionMonths} meses: começa em {result.Reserve:C2} e termina em {balance[^1]:C2}.";

            DataChanged?.Invoke();
        }

        /// <summary>
        /// Compara o que há na conta corrente e em poupança/investimentos com as metas de cada camada.
        /// Só descreve a situação em relação às metas: não indica produtos nem instituições.
        /// </summary>
        private void RecomputeDistribution()
        {
            if (_closedMonths == 0)
            {
                HasDistribution = false;
                DistributionAdvice = string.Empty;
                return;
            }

            // gasto de referência: o base mais as parcelas que já vencem no mês seguinte
            decimal monthlyExpense = _expense + _installmentsByMonth.FirstOrDefault();

            decimal checking = MoneyDistribution.SumByType(_accounts, AccountType.Checking);
            decimal savings = MoneyDistribution.SumByType(_accounts, AccountType.Savings);
            MoneyDistributionResult r = MoneyDistribution.Calculate(checking, savings, monthlyExpense, ReserveMonths);

            string Money(decimal value) => value.ToString("C", PtBr);

            DistributionCheckingTitle = $"Conta corrente: {Money(r.CheckingBalance)} de {Money(r.CheckingTarget)} (1 mês de gastos)";
            DistributionCheckingStatus = r.CheckingShort > 0
                ? $"Faltam {Money(r.CheckingShort)} para cobrir um mês."
                : r.CheckingExcess > 0
                    ? $"{Money(r.CheckingExcess)} além do necessário."
                    : "Cobre exatamente um mês.";

            DistributionReserveTitle = $"Reserva: {Money(r.ReserveBalance)} de {Money(r.ReserveTarget)} ({ReserveMonthsText})";
            DistributionReserveStatus = r.ReserveMissing > 0
                ? $"Faltam {Money(r.ReserveMissing)} para a meta."
                : "Meta atingida.";

            DistributionSurplusStatus = r.Surplus > 0
                ? $"Excedente: {Money(r.Surplus)}, além das duas metas — dinheiro para objetivos de prazo mais longo."
                : string.Empty;

            var advice = new List<string>();
            if (r.MovableToReserve > 0)
                advice.Add($"{Money(r.MovableToReserve)} da conta corrente poderiam completar a reserva.");
            if (!_accounts.Any(a => a.IsActive && a.IncludeInGeneralBalance && a.Type == AccountType.Savings))
                advice.Add("Você não tem conta de poupança/investimentos cadastrada: crie uma para acompanhar a reserva separada do dinheiro do mês.");
            DistributionAdvice = string.Join(" ", advice);

            HasDistribution = true;
        }

        private static decimal Median(List<decimal> values)
        {
            if (values.Count == 0) return 0m;

            var sorted = values.OrderBy(v => v).ToList();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 0
                ? (sorted[mid - 1] + sorted[mid]) / 2m
                : sorted[mid];
        }
    }
}
