using Model.DTO;

namespace Service.Planning
{
    public enum RunwayStatus
    {
        /// <summary>A reserva acaba: <see cref="RunwayResult.Months"/> tem a duração.</summary>
        Consumed,

        /// <summary>A reserva nunca acaba: depois das despesas já lançadas, as entradas restantes cobrem o gasto.</summary>
        NeverRunsOut,
    }

    /// <param name="Reserve">Dinheiro disponível para cobrir o período sem a renda principal.</param>
    /// <param name="MonthlyExpense">Gasto mensal base (sem as parcelas já lançadas).</param>
    /// <param name="RemainingIncome">Entradas mensais que continuam depois de perder a renda principal.</param>
    /// <param name="MonthlyBurn">Quanto da reserva sai por mês depois que as despesas já lançadas acabam (gasto base menos entradas restantes, nunca negativo).</param>
    /// <param name="ScheduledExtraTotal">Soma das despesas já lançadas para os meses seguintes (parcelas).</param>
    /// <param name="Months">Meses de fôlego, arredondados para baixo em uma casa; null quando a reserva nunca acaba.</param>
    public record RunwayResult(
        RunwayStatus Status,
        decimal Reserve,
        decimal MonthlyExpense,
        decimal RemainingIncome,
        decimal MonthlyBurn,
        decimal ScheduledExtraTotal,
        decimal? Months)
    {
        /// <summary>Gasto base menos entradas restantes; negativo quando as entradas sobram.</summary>
        public decimal BaseNet => MonthlyExpense - RemainingIncome;
    }

    /// <summary>
    /// Quanto tempo a reserva dura se a renda principal parar. Cada mês, a reserva diminui em
    /// <c>gasto base − entradas restantes + despesas já lançadas para aquele mês</c> (parcelas), sem nunca
    /// crescer: entrada que sobra não vira reserva.
    /// </summary>
    public static class RunwayCalculator
    {
        /// <param name="scheduledExtra">
        /// Despesas já lançadas além do gasto base, por mês: o item 0 é o mês seguinte ao atual, o item 1 o outro, e assim por diante.
        /// Depois do último item, o gasto volta a ser só o base.
        /// </param>
        public static RunwayResult Calculate(
            decimal reserve, decimal monthlyExpense, decimal monthlyIncome, decimal lostIncome,
            IReadOnlyList<decimal>? scheduledExtra = null)
        {
            reserve = Math.Max(reserve, 0);
            monthlyExpense = Math.Max(monthlyExpense, 0);

            // perder mais do que se recebe não gera entrada negativa
            decimal remainingIncome = Math.Max(Math.Max(monthlyIncome, 0) - Math.Max(lostIncome, 0), 0);
            decimal baseNet = monthlyExpense - remainingIncome;
            decimal steadyBurn = Math.Max(baseNet, 0);

            IReadOnlyList<decimal> extras = Sanitize(scheduledExtra);
            decimal extraTotal = extras.Sum();

            decimal balance = reserve;
            for (int month = 1; month <= extras.Count; month++)
            {
                decimal net = NetBurn(baseNet, extras, month);

                if (net > balance)
                    return Consumed(reserve, monthlyExpense, remainingIncome, steadyBurn, extraTotal, (month - 1) + balance / net);

                balance -= net;
            }

            if (steadyBurn <= 0)
                return new RunwayResult(RunwayStatus.NeverRunsOut, reserve, monthlyExpense, remainingIncome, 0, extraTotal, null);

            return Consumed(reserve, monthlyExpense, remainingIncome, steadyBurn, extraTotal, extras.Count + balance / steadyBurn);
        }

        /// <summary>
        /// Saldo da reserva mês a mês: <paramref name="months"/> + 1 valores, do mês 0 (hoje) ao mês
        /// <paramref name="months"/>. A cada mês cai <c>monthlyBaseNet</c> mais as despesas já lançadas daquele mês,
        /// para em zero e nunca sobe.
        /// </summary>
        /// <param name="monthlyBaseNet">Gasto base menos entradas restantes (<see cref="RunwayResult.BaseNet"/>); pode ser negativo.</param>
        public static IReadOnlyList<decimal> ProjectBalance(
            decimal reserve, decimal monthlyBaseNet, int months, IReadOnlyList<decimal>? scheduledExtra = null)
        {
            IReadOnlyList<decimal> extras = Sanitize(scheduledExtra);
            var balance = new List<decimal> { Math.Max(reserve, 0) };

            for (int month = 1; month <= Math.Max(months, 0); month++)
                balance.Add(Math.Max(balance[^1] - NetBurn(monthlyBaseNet, extras, month), 0));

            return balance;
        }

        /// <summary>
        /// Reserva das contas ativas e incluídas no saldo geral. Por padrão, só poupança/investimentos;
        /// com <paramref name="includeAllBalance"/>, o saldo de todas, para quem guarda tudo numa conta só.
        /// Benefícios (VA/VR) ficam sempre de fora: o saldo não vira dinheiro livre se a renda parar.
        /// Usa <see cref="AccountDTO.CurrentBalance"/>, que o chamador deve preencher com o saldo atual.
        /// </summary>
        public static decimal SumReserve(IEnumerable<AccountDTO> accounts, bool includeAllBalance = false)
            => accounts
                .Where(a => a.IsActive && a.IncludeInGeneralBalance && a.Type != AccountType.Benefits)
                .Where(a => includeAllBalance || a.Type == AccountType.Savings)
                .Sum(a => a.CurrentBalance);

        /// <summary>Se há ao menos uma conta de poupança/investimentos que conta para a reserva.</summary>
        public static bool HasSavingsAccount(IEnumerable<AccountDTO> accounts)
            => accounts.Any(a => a.IsActive && a.IncludeInGeneralBalance && a.Type == AccountType.Savings);

        // Quanto sai da reserva no mês (1 = mês seguinte ao atual); a entrada que sobra não vira reserva.
        private static decimal NetBurn(decimal baseNet, IReadOnlyList<decimal> extras, int month)
            => Math.Max(baseNet + (month <= extras.Count ? extras[month - 1] : 0), 0);

        private static IReadOnlyList<decimal> Sanitize(IReadOnlyList<decimal>? extras)
            => extras is null ? [] : extras.Select(e => Math.Max(e, 0)).ToList();

        // para baixo, para o número nunca prometer mais tempo do que a reserva dá
        private static RunwayResult Consumed(
            decimal reserve, decimal monthlyExpense, decimal remainingIncome, decimal steadyBurn, decimal extraTotal, decimal exactMonths)
            => new(RunwayStatus.Consumed, reserve, monthlyExpense, remainingIncome, steadyBurn, extraTotal,
                Math.Floor(exactMonths * 10m) / 10m);
    }
}
