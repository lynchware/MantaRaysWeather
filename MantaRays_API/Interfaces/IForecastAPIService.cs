using MantaRays_API.Models;
using MantaRays_API.Models.Alerts;
using MantaRays_API.Models.Daily;

namespace MantaRays_API.Interfaces
{
    public interface IForecastAPIService
    {
        Task<ForecastResult> GetForecastByZip(string zip);

        /// <summary>Up to a handful of US city names matching what the user has typed so far.</summary>
        Task<IReadOnlyList<string>> GetCitySuggestions(string query, CancellationToken cancellationToken = default);
    }
}
