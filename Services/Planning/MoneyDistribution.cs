using Model.DTO;

namespace Service.Planning
{
    /// <param name="CheckingBalance">Saldo na conta corrente (contas do tipo corrente).</param>
    /// <param name="CheckingTarget">Quanto a conta corrente precisa ter: um mês de gastos.</param>
    /// <param name="ReserveBalance">Saldo em poupança/investimentos.</param>
    /// <param name="ReserveTarget">Meta da reserva: <c>meses × gasto mensal</c>.</param>
    /// <param name="CheckingExcess">Quanto a conta corrente tem além do necessário.</param>
    /// <param name="CheckingShort">Quanto falta na conta corrente para cobrir o mês.</param>
    /// <param name="ReserveMissing">Quanto falta para a reserva chegar à meta.</param>
    /// <param name="MovableToReserve">Quanto da sobra da conta corrente poderia completar a reserva.</param>
    /// <param name="Surplus">O que passa da meta da reserva e do necessário na conta corrente: sobra para objetivos de prazo mais longo.</param>
    public record MoneyDistributionResult(
        decimal CheckingBalance,
        decimal CheckingTarget,
        decimal ReserveBalance,
        decimal ReserveTarget,
        decimal CheckingExcess,
        decimal CheckingShort,
        decimal ReserveMissing,
        decimal MovableToReserve,
        decimal Surplus)
    {
        public decimal Total => CheckingBalance + ReserveBalance;
    }

    /// <summary>
    /// Divide o dinheiro em três camadas por prazo de uso: contas do mês (conta corrente), reserva de
    /// emergência (poupança/investimentos) e excedente. Só compara com metas: não indica produtos nem instituições.
    /// </summary>
    public static class MoneyDistribution
    {
        public const int MinReserveMonths = 1;
        public const int MaxReserveMonths = 24;
        public const int DefaultReserveMonths = 6;

        public static MoneyDistributionResult Calculate(
            decimal checkingBalance, decimal reserveBalance, decimal monthlyExpense, int reserveMonths)
        {
            checkingBalance = Math.Max(checkingBalance, 0);
            reserveBalance = Math.Max(reserveBalance, 0);
            monthlyExpense = Math.Max(monthlyExpense, 0);
            reserveMonths = Math.Clamp(reserveMonths, MinReserveMonths, MaxReserveMonths);

            decimal checkingTarget = monthlyExpense;
            decimal reserveTarget = monthlyExpense * reserveMonths;

            decimal checkingExcess = Math.Max(checkingBalance - checkingTarget, 0);
            decimal checkingShort = Math.Max(checkingTarget - checkingBalance, 0);
            decimal reserveMissing = Math.Max(reserveTarget - reserveBalance, 0);
            decimal reserveExcess = Math.Max(reserveBalance - reserveTarget, 0);

            decimal movable = Math.Min(checkingExcess, reserveMissing);
            decimal surplus = reserveExcess + (checkingExcess - movable);

            return new MoneyDistributionResult(
                checkingBalance, checkingTarget, reserveBalance, reserveTarget,
                checkingExcess, checkingShort, reserveMissing, movable, surplus);
        }

        /// <summary>
        /// Soma o saldo das contas ativas e incluídas no saldo geral do tipo dado. Benefícios (VA/VR) nunca
        /// entram: esse saldo só serve para o fim a que se destina. Usa <see cref="AccountDTO.CurrentBalance"/>,
        /// que o chamador deve preencher com o saldo atual.
        /// </summary>
        public static decimal SumByType(IEnumerable<AccountDTO> accounts, AccountType type)
            => type == AccountType.Benefits
                ? 0
                : accounts
                    .Where(a => a.IsActive && a.IncludeInGeneralBalance && a.Type == type)
                    .Sum(a => a.CurrentBalance);
    }
}
