using ApiRepo;
using Model.Resp.Api;
using System.Globalization;

namespace Service.Historic
{
    public interface IHistoricService
    {
        /// <summary>
        /// Latest changes first, of every record or only of the given one. Null when the server cannot be reached:
        /// the historic exists only there.
        /// </summary>
        Task<HistoricPage?> GetAsync(HistoricEntity? entityType = null, Guid? entityGuid = null, long? beforeId = null);
    }

    public class HistoricService(IFinancialHistoricApiRepo historicApiRepo) : IHistoricService
    {
        private const string Empty = "vazio";

        private static readonly CultureInfo PtBr = new("pt-BR");

        private static readonly Dictionary<string, string> Labels = new()
        {
            ["Description"] = "Descrição",
            ["Name"] = "Nome",
            ["Type"] = "Tipo",
            ["Amount"] = "Valor",
            ["Date"] = "Data",
            ["StartDate"] = "Início",
            ["EndDate"] = "Fim",
            ["AccountId"] = "Conta",
            ["DestinationAccountId"] = "Conta destino",
            ["CategoryId"] = "Categoria",
            ["ParentTransactionCategoryId"] = "Categoria principal",
            ["Repetition"] = "Repetição",
            ["Installment"] = "Parcela",
            ["TotalInstallments"] = "Total de parcelas",
            ["Note"] = "Observação",
            ["Color"] = "Cor",
            ["IncludeInGeneralBalance"] = "Incluir no saldo geral",
            ["BankName"] = "Banco",
        };

        public async Task<HistoricPage?> GetAsync(HistoricEntity? entityType = null, Guid? entityGuid = null, long? beforeId = null)
        {
            while (true)
            {
                var page = await historicApiRepo.GetAsync(entityType, entityGuid, beforeId);
                if (page is null) return null;

                // A page may come empty with older ones left: the server leaves out internal changes.
                if (page.Items.Count > 0 || page.NextBeforeId is null)
                    return new HistoricPage([.. page.Items.Select(ToItem)], page.NextBeforeId);

                beforeId = page.NextBeforeId;
            }
        }

        private static HistoricItem ToItem(FinancialHistoricApiRes res)
        {
            bool isUpdate = res.Action == HistoricAction.Updated;
            string? type = res.Fields.FirstOrDefault(f => f.Field == "Type")?.After;

            var lines = res.Fields
                // Already in the title, unless it is what changed.
                .Where(f => isUpdate || (f.Field is not ("Description" or "Name") && !(f.Field == "Repetition" && f.After == "None")))
                .Select(f => new HistoricLine(Labels.GetValueOrDefault(f.Field, f.Field), Describe(f, isUpdate, type)))
                .ToList();

            return new HistoricItem(
                $"{EntityName(res.EntityType)} {ActionName(res.Action)}",
                DateTime.SpecifyKind(res.CreatedAt, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm", PtBr),
                string.IsNullOrWhiteSpace(res.Title) ? null : res.Title,
                res.Action,
                lines);
        }

        private static string Describe(FinancialHistoricFieldApiRes field, bool isUpdate, string? type)
        {
            if (field.Field == "Amount")
            {
                // Expenses and transfers are stored as negative: the sign matters only when it is the news.
                decimal? before = ToDecimal(field.Before), after = ToDecimal(field.After);
                bool keepSign = isUpdate ? before < 0 != after < 0 : type == "Adjustment";
                string Money(decimal? v) => v is null ? Empty : (keepSign ? v.Value : Math.Abs(v.Value)).ToString("C", PtBr);

                return isUpdate ? $"{Money(before)} → {Money(after)}" : Money(after);
            }

            return isUpdate ? $"{Format(field.Field, field.Before)} → {Format(field.Field, field.After)}" : Format(field.Field, field.After);
        }

        private static decimal? ToDecimal(string? value) =>
            decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number) ? number : null;

        private static string Format(string field, string? value)
        {
            if (string.IsNullOrEmpty(value)) return Empty;

            return field switch
            {
                "Date" or "StartDate" or "EndDate" when DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    => date.ToString("dd/MM/yyyy", PtBr),
                "Type" or "Repetition" or "IncludeInGeneralBalance" => value switch
                {
                    "Income" => "Receita",
                    "Expense" => "Despesa",
                    "Transfer" => "Transferência",
                    "Adjustment" => "Ajuste de saldo",
                    "Checking" => "Conta corrente",
                    "Savings" => "Poupança/Investimentos",
                    "Benefits" => "Benefícios",
                    "None" => "Não repete",
                    "Monthly" => "Parcelada",
                    "Recurring" => "Recorrente",
                    "true" => "Sim",
                    "false" => "Não",
                    _ => value,
                },
                _ => value,
            };
        }

        private static string EntityName(HistoricEntity entity) => entity switch
        {
            HistoricEntity.Transaction => "Transação",
            HistoricEntity.Account => "Conta",
            HistoricEntity.RecurringRule => "Recorrência",
            HistoricEntity.TransactionCategory => "Categoria",
            _ => "Registro",
        };

        private static string ActionName(HistoricAction action) => action switch
        {
            HistoricAction.Created => "criada",
            HistoricAction.Updated => "alterada",
            HistoricAction.Deleted => "excluída",
            HistoricAction.Restored => "restaurada",
            _ => "alterada",
        };
    }
}
