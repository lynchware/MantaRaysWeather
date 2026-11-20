using MantaRays_API.Interfaces;
using System.Net.Http;
using MantaRays_API.Models.Daily;
using MantaRays_API.Models.Hourly;
using MantaRays_API.Models.Current; 
using Microsoft.AspNetCore.Http.HttpResults;
using MantaRays_API.Models;
using MantaRays_API.Models.Alerts;
using System.Text.Json;
using System.Globalization;

namespace MantaRays_API.Services;

public class ForecastAPIService : IForecastAPIService
{
    private readonly ILogger<ForecastAPIService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public ForecastAPIService(ILogger<ForecastAPIService> logger, IConfiguration configuration, IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    public async Task<ForecastResult> GetForecastByZip(string zip)
    {
        GeoLocation? geoLocation = await GetGeoLocation(zip);
        if (geoLocation == null)
        {
            return Failed("GeoCode", $"Failed to fetch GeoLocation for zip: {zip}");
        }

        var coordinates = geoLocation.results?.FirstOrDefault();
        if (coordinates == null)
        {
            // The geocoder answered but found nothing: the zip itself is bad.
            return new InvalidZip(zip);
        }

        var lat = coordinates.geometry.Location.Lat;
        var lng = coordinates.geometry.Location.Lng;

        OfficeGridPoints? gridPoints = await GetGridPoints(lat, lng);
        if (gridPoints == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch Grid Points.");
        }

        var dailyForecast = await GetForecast<DailyForecast>(gridPoints.Forecast);
        if (dailyForecast == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch daily forecast.");
        }
        var hourlyForecast = await GetForecast<HourlyForecast>(gridPoints.ForecastHourly);
        if (hourlyForecast == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch hourly forecast.");
        }
        var currentForecast = await GetForecast<CurrentForecast>(gridPoints.ObservationStations);
        if (currentForecast == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch current forecast.");
        }
        var currentAlerts = await GetActiveAlerts(lat, lng);

        return new ForecastSuccess(coordinates.formatted_address, new CombinedForecast
        {
            Current = currentForecast,
            Daily = dailyForecast,
            Hourly = hourlyForecast,
            Alerts = currentAlerts
        });
    }

    private UpstreamFailure Failed(string source, string message)
    {
        _logger.LogError("{Source}: {Message}", source, message);
        return new UpstreamFailure(source, message);
    }

    private async Task<T?> GetForecast<T>(string url)
        where T : class
    {
        var httpClient = _httpClientFactory.CreateClient("NationalWeatherService");
        int retries = 3;

        if (typeof(T) == typeof(CurrentForecast))
        {
            var stations = await httpClient.GetFromJsonAsync<Stations>(url);
            var closestStation = stations.observationStations[0];
            string append = "/observations/latest";
            url = closestStation + append;
        }

        while (retries > 0)
        {
            try
            {
                var forecast = await httpClient.GetFromJsonAsync<T>(url);
                if (forecast != null)
                {
                    return forecast;
                }
            }
             catch (Exception ex)
            {
                _logger.LogWarning($"Will retry calling api as there was an error getting the forecast: {ex.Message}");
                retries--;

                if (retries == 0)
                {
                    _logger.LogError($"After 3 retries The API would not deliver our forecast: {ex.Message}");
                    return null;
                }
            }
        }

        return null;
    }

    private async Task<CurrentForecast?> GetCurrentForecast(string url)
    {
        var httpClient = _httpClientFactory.CreateClient("NationalWeatherService");
        var stations = await httpClient.GetFromJsonAsync<Stations>(url);
        var closestStation = stations.observationStations[0];
        string append = "/observations/latest";
        string completeUrl = closestStation + append;
        return await httpClient.GetFromJsonAsync<CurrentForecast>(completeUrl);
    }

    private async Task<GeoLocation?> GetGeoLocation(string zip)
    {
        var httpClient = _httpClientFactory.CreateClient("GeoCode");
        var geoApiKey = _configuration["APIs:GeoCode:Key"];

        var completeUrl = $"{httpClient.BaseAddress}json?address={zip}&key={geoApiKey}";

        return await httpClient.GetFromJsonAsync<GeoLocation>(completeUrl);
    }

    private async Task<OfficeGridPoints?> GetGridPoints(double latitude, double longitude)
    {
        var httpClient = _httpClientFactory.CreateClient("NationalWeatherService");
        var point = string.Join(",",
            latitude.ToString(CultureInfo.InvariantCulture),
            longitude.ToString(CultureInfo.InvariantCulture));
        var requestUri = $"points/{point}";

        return (await httpClient.GetFromJsonAsync<OfficeGridPointsResponse>(requestUri))?.properties;
    }

    private async Task<ActiveAlerts> GetActiveAlerts(double latitude, double longitude, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(latitude) || latitude < -90 || latitude > 90)
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), "Latitude must be between -90 and 90 degrees.");
        }

        if (!double.IsFinite(longitude) || longitude < -180 || longitude > 180)
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), "Longitude must be between -180 and 180 degrees.");
        }

        var point = string.Join(",",
            latitude.ToString(CultureInfo.InvariantCulture),
            longitude.ToString(CultureInfo.InvariantCulture));
        var alertsEndpoint = _configuration["APIs:Alerts:Uri"]
            ?? throw new InvalidOperationException("Configuration value 'APIs:Alerts:Uri' is required.");
        if (!Uri.TryCreate(alertsEndpoint, UriKind.Absolute, out var alertsEndpointUri)
            || (alertsEndpointUri.Scheme != Uri.UriSchemeHttps && alertsEndpointUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Configuration value 'APIs:Alerts:Uri' must be an absolute HTTP or HTTPS URL.");
        }

        var separator = string.IsNullOrEmpty(alertsEndpointUri.Query) ? "?" : "&";
        var requestUri = new Uri($"{alertsEndpointUri}{separator}point={point}", UriKind.Absolute);
        var httpClient = _httpClientFactory.CreateClient("NationalWeatherService");

        try
        {
            var alerts = await httpClient.GetFromJsonAsync<ActiveAlerts>(requestUri, cancellationToken);
            return alerts ?? throw new JsonException("The active alerts response was empty.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Failed to fetch active weather alerts.");
            throw;
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to deserialize active weather alerts.");
            throw;
        }
    }
}

