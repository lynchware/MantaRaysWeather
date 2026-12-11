using MantaRays_API.Models.Alerts;
using MantaRays_API.Models.Current;
using MantaRays_API.Models.Daily;
using MantaRays_API.Models.Hourly;

namespace MantaRays_API.Models
{
    public class CombinedForecast
    {
        public CurrentForecast? Current { get; set; }
        public DailyForecast? Daily { get; set; }
        public HourlyForecast? Hourly { get; set; }
        public ActiveAlerts? Alerts { get; set; }
    }
}
