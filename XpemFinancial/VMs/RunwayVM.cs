using CommunityToolkit.Mvvm.ComponentModel;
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

        /// <summary>Abaixo disso o fôlego é mostrado, mas com aviso de que o histórico é curto.</summary>
        private const int ComfortableClosedMonths = 3;

        private static readonly CultureInfo PtBr = new("pt-BR");

        /// <summary>Renda mensal que o usuário deixaria de receber.</summary>
        [ObservableProperty] public partial string LostIncomeText { get; set; } = "0,00";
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
            + $"Gasto e entradas: mediana dos últimos {HistoryMonths} meses completos. " +
              "Não inclui parcelas futuras nem valores extras (rescisão, FGTS, seguro-desemprego).";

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
        private decimal _expense;
        private int _closedMonths;
        private bool _scopeChosenByUser;
        private bool _applyingScopeDefault;

        partial void OnLostIncomeTextChanged(string value) => Recompute();

        partial void OnUsesAllBalanceChanged(bool value)
        {
            if (!_applyingScopeDefault) _scopeChosenByUser = true;
            Recompute();
        }

        public async Task InitializeAsync()
        {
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

                var expenseByMonth = transactions
                    .Where(t => t.Type == TransactionType.Expense)
                    .GroupBy(t => (t.Date.Year, t.Date.Month))
                    .ToDictionary(g => g.Key, g => g.Sum(t => Math.Abs(t.Amount)));

                // Mês sem nenhuma transação (de qualquer tipo) é "ainda sem dados", não um mês de zero real.
                var monthsWithData = transactions.Select(t => (t.Date.Year, t.Date.Month)).ToHashSet();
                var monthsToUse = months.Where(m => monthsWithData.Contains((m.Year, m.Month))).ToList();

                _closedMonths = monthsToUse.Count;
                _income = Median(monthsToUse.Select(m => incomeByMonth.GetValueOrDefault((m.Year, m.Month))).ToList());
                _expense = Median(monthsToUse.Select(m => expenseByMonth.GetValueOrDefault((m.Year, m.Month))).ToList());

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

            decimal reserve = RunwayCalculator.SumReserve(_accounts, UsesAllBalance);
            RunwayResult result = RunwayCalculator.Calculate(reserve, _expense, _income, lostIncome);

            if (result.Status == RunwayStatus.NotConsumed)
            {
                Headline = "Reserva intacta";
                Detail =
                    $"As entradas restantes ({result.RemainingIncome.ToString("C", PtBr)}) cobrem o gasto mensal ({result.MonthlyExpense.ToString("C", PtBr)}).";
            }
            else
            {
                decimal months = result.Months!.Value;
                Headline = $"{months.ToString("0.0", PtBr)} {(months == 1m ? "mês" : "meses")}";
                Detail =
                    $"Reserva de {result.Reserve.ToString("C", PtBr)} ÷ saída líquida de {result.MonthlyBurn.ToString("C", PtBr)} por mês " +
                    $"(gasto de {result.MonthlyExpense.ToString("C", PtBr)} menos {result.RemainingIncome.ToString("C", PtBr)} de entradas restantes).";
            }

            var notes = new List<string>();
            if (lostIncome <= 0)
                notes.Add("Informe a renda mensal que deixaria de receber.");
            if (reserve <= 0)
                notes.Add(UsesAllBalance
                    ? "Seu saldo atual não é positivo."
                    : "Nenhuma conta de poupança/investimentos com saldo foi encontrada.");
            if (_closedMonths < ComfortableClosedMonths)
                notes.Add($"Estimativa com apenas {_closedMonths} {(_closedMonths == 1 ? "mês completo" : "meses completos")} de histórico.");

            Note = string.Join(" ", notes);

            var balance = RunwayCalculator.ProjectBalance(result.Reserve, result.MonthlyBurn, ProjectionMonths);
            BalancePoints = balance.Select((value, i) => new ChartPoint(i + 1, value)).ToList();
            MaxValue = Math.Max(result.Reserve, 1);

            int zeroIndex = result.Status == RunwayStatus.Consumed ? balance.ToList().FindIndex(v => v == 0) : -1;
            ZeroPointIndex = zeroIndex >= 0 ? zeroIndex + 1 : null;

            ChartSummary = result.Status == RunwayStatus.NotConsumed
                ? $"Gráfico da reserva nos próximos {ProjectionMonths} meses: fica em {result.Reserve:C2}, sem consumo."
                : ZeroPointIndex is { } zero
                    ? $"Gráfico da reserva nos próximos {ProjectionMonths} meses: começa em {result.Reserve:C2} e zera no mês {zero - 1}."
                    : $"Gráfico da reserva nos próximos {ProjectionMonths} meses: começa em {result.Reserve:C2} e termina em {balance[^1]:C2}.";

            DataChanged?.Invoke();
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
