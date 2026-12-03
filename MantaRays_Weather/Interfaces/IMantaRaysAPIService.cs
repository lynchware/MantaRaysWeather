using MantaRays_Weather.Models;
using MantaRays_Weather.Models.Alerts;
using MantaRays_Weather.Models.Daily;

namespace MantaRays_Weather.Interfaces
{
    public interface IMantaRaysAPIService
    {
        Task<ApiResult> GetForecastByZip(string zip);

        Task<IReadOnlyList<string>> GetCitySuggestions(string query, CancellationToken cancellationToken = default);
    }
}
