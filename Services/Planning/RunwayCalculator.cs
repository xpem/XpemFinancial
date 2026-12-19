using Model.DTO;

namespace Service.Planning
{
    public enum RunwayStatus
    {
        /// <summary>A reserva é consumida: <see cref="RunwayResult.Months"/> tem a duração.</summary>
        Consumed,

        /// <summary>As entradas que sobram cobrem os gastos: a reserva não é consumida.</summary>
        NotConsumed,
    }

    /// <param name="Reserve">Dinheiro disponível para cobrir o período sem a renda principal.</param>
    /// <param name="MonthlyExpense">Gasto mensal de referência.</param>
    /// <param name="RemainingIncome">Entradas mensais que continuam depois de perder a renda principal.</param>
    /// <param name="MonthlyBurn">Quanto da reserva sai por mês (gasto menos entradas restantes); zero quando não é consumida.</param>
    /// <param name="Months">Meses de fôlego, arredondados para baixo em uma casa; null quando não é consumida.</param>
    public record RunwayResult(
        RunwayStatus Status,
        decimal Reserve,
        decimal MonthlyExpense,
        decimal RemainingIncome,
        decimal MonthlyBurn,
        decimal? Months);

    /// <summary>
    /// Quanto tempo a reserva dura se a renda principal parar:
    /// <c>reserva ÷ (gasto mensal − outras entradas)</c>.
    /// </summary>
    public static class RunwayCalculator
    {
        public static RunwayResult Calculate(decimal reserve, decimal monthlyExpense, decimal monthlyIncome, decimal lostIncome)
        {
            reserve = Math.Max(reserve, 0);
            monthlyExpense = Math.Max(monthlyExpense, 0);

            // perder mais do que se recebe não gera entrada negativa
            decimal remainingIncome = Math.Max(Math.Max(monthlyIncome, 0) - Math.Max(lostIncome, 0), 0);
            decimal burn = monthlyExpense - remainingIncome;

            if (burn <= 0)
                return new RunwayResult(RunwayStatus.NotConsumed, reserve, monthlyExpense, remainingIncome, 0, null);

            // para baixo, para o número nunca prometer mais tempo do que a reserva dá
            decimal months = Math.Floor(reserve / burn * 10m) / 10m;

            return new RunwayResult(RunwayStatus.Consumed, reserve, monthlyExpense, remainingIncome, burn, months);
        }

        /// <summary>
        /// Saldo da reserva mês a mês: <paramref name="months"/> + 1 valores, do mês 0 (hoje) ao mês
        /// <paramref name="months"/>. Cai <paramref name="monthlyBurn"/> por mês e para em zero; sem consumo
        /// (<paramref name="monthlyBurn"/> ≤ 0), fica na reserva.
        /// </summary>
        public static IReadOnlyList<decimal> ProjectBalance(decimal reserve, decimal monthlyBurn, int months)
        {
            reserve = Math.Max(reserve, 0);
            monthlyBurn = Math.Max(monthlyBurn, 0);

            return Enumerable.Range(0, Math.Max(months, 0) + 1)
                .Select(month => Math.Max(reserve - monthlyBurn * month, 0))
                .ToList();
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
    }
}
