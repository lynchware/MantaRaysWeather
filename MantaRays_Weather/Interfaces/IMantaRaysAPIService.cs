using MantaRays_Weather.Models;
using MantaRays_Weather.Models.Alerts;
using MantaRays_Weather.Models.Daily;

namespace MantaRays_Weather.Interfaces
{
    public interface IMantaRaysAPIService
    {
        Task<ApiResult> GetForecastByZip(string zip);

        /// <summary>Forecast for a city picked from the suggestions, identified by its Google place ID.</summary>
        Task<ApiResult> GetForecastByPlaceId(string placeId);

        Task<IReadOnlyList<CitySuggestion>> GetCitySuggestions(string query, CancellationToken cancellationToken = default);
    }
}
