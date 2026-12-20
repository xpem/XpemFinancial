using Model.Resp.Api;
using System.Text.Json;

namespace ApiRepo
{
    public interface IFinancialHistoricApiRepo
    {
        /// <summary>Latest changes first. Null when the server cannot be reached.</summary>
        Task<FinancialHistoricPageApiRes?> GetAsync(HistoricEntity? entityType, Guid? entityGuid, long? beforeId);
    }

    public class FinancialHistoricApiRepo(IUserApiRepo userApiRepo) : IFinancialHistoricApiRepo
    {
        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public async Task<FinancialHistoricPageApiRes?> GetAsync(HistoricEntity? entityType, Guid? entityGuid, long? beforeId)
        {
            List<string> query = [];
            if (entityType is not null) query.Add($"entityType={(int)entityType}");
            if (entityGuid is not null) query.Add($"entityGuid={entityGuid}");
            if (beforeId is not null) query.Add($"beforeId={beforeId}");

            ApiResp resp = await userApiRepo.AuthRequestAsync(
                RequestsTypes.Get,
                ApiKeys.ApiAddress + "/financial/historic" + (query.Count > 0 ? "?" + string.Join('&', query) : ""));

            if (resp.Error == ErrorTypes.ServerUnavaliable)
                return null;

            if (resp.Error == ErrorTypes.RefreshTokenExpired)
                throw new UnauthorizedAccessException("Sessão expirada.");

            if (!resp.Success || string.IsNullOrEmpty(resp.Content))
                throw new Exception($"Falha ao buscar o histórico na API: {resp.Error}");

            return JsonSerializer.Deserialize<FinancialHistoricPageApiRes>(resp.Content, _jsonOptions);
        }
    }
}
