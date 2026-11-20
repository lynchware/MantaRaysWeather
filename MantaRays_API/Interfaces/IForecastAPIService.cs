using MantaRays_API.Models;
using MantaRays_API.Models.Alerts;
using MantaRays_API.Models.Daily;

namespace MantaRays_API.Interfaces
{
    public interface IForecastAPIService
    {
        Task<ForecastResult> GetForecastByZip(string zip);
    }
}
