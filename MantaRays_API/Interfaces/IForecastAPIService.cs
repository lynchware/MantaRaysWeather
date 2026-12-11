using MantaRays_API.Models;
using MantaRays_API.Models.Alerts;
using MantaRays_API.Models.Daily;

namespace MantaRays_API.Interfaces
{
    public interface IForecastAPIService
    {
        Task<ForecastResult> GetForecastByZip(string zip);

        /// <summary>Forecast for a city the user picked from the suggestions, identified by its Google place ID.</summary>
        Task<ForecastResult> GetForecastByPlaceId(string placeId);

        /// <summary>Up to a handful of US cities (display text + Google place ID) matching what the user has typed so far.</summary>
        Task<IReadOnlyList<CitySuggestion>> GetCitySuggestions(string query, CancellationToken cancellationToken = default);
    }
}
