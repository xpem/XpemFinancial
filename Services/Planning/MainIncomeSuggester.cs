using Model.DTO;

namespace Service.Planning
{
    /// <param name="Description">Descrição como aparece na entrada mais recente do grupo.</param>
    /// <param name="MonthlyAmount">Mediana do total recebido por mês com essa descrição.</param>
    /// <param name="MonthsPresent">Em quantos meses completos ela apareceu.</param>
    public record MainIncomeSuggestion(string Description, decimal MonthlyAmount, int MonthsPresent);

    /// <summary>
    /// Descobre qual entrada é a renda principal: a de maior valor mensal entre as que se repetem
    /// em pelo menos metade dos meses completos. Um bônus avulso ou um freela de um mês não ganha
    /// de um salário que cai todo mês, mesmo valendo mais naquele mês.
    /// </summary>
    public static class MainIncomeSuggester
    {
        /// <param name="incomes">Entradas dos meses completos; outros tipos são ignorados.</param>
        /// <param name="closedMonthsWithData">Quantos meses completos têm dados (base para "se repete").</param>
        public static MainIncomeSuggestion? Suggest(IEnumerable<TransactionDTO> incomes, int closedMonthsWithData)
        {
            if (closedMonthsWithData <= 0) return null;

            int minMonths = Math.Max(1, (closedMonthsWithData + 1) / 2);

            return incomes
                .Where(t => t.Type == TransactionType.Income && t.Amount > 0 && !string.IsNullOrWhiteSpace(t.Description))
                .GroupBy(t => t.Description.Trim().ToLowerInvariant())
                .Select(group =>
                {
                    var monthlyTotals = group
                        .GroupBy(t => (t.Date.Year, t.Date.Month))
                        .Select(month => month.Sum(t => t.Amount))
                        .ToList();

                    return new MainIncomeSuggestion(
                        group.OrderByDescending(t => t.Date).First().Description.Trim(),
                        Median(monthlyTotals),
                        monthlyTotals.Count);
                })
                .Where(s => s.MonthsPresent >= minMonths)
                .OrderByDescending(s => s.MonthlyAmount)
                .ThenByDescending(s => s.MonthsPresent)
                .FirstOrDefault();
        }

        private static decimal Median(List<decimal> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 0
                ? (sorted[mid - 1] + sorted[mid]) / 2m
                : sorted[mid];
        }
    }
}
