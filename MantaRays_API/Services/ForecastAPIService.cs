using MantaRays_API.Interfaces;
using MantaRays_API.Models;
using MantaRays_API.Models.Alerts;
using MantaRays_API.Models.Current;
using MantaRays_API.Models.Daily;
using MantaRays_API.Models.Hourly;
using Microsoft.Extensions.Caching.Memory;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MantaRays_API.Services;

public class ForecastAPIService : IForecastAPIService
{
    private const int MaxAttempts = 3;
    private const int MinSuggestionLength = 3;
    private const int MaxSuggestions = 5;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SuggestionCacheDuration = TimeSpan.FromHours(1);

    private readonly ILogger<ForecastAPIService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;

    public ForecastAPIService(
        ILogger<ForecastAPIService> logger,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _cache = cache;
    }

    public Task<ForecastResult> GetForecastByZip(string zip) =>
        GetOrFetchForecast($"forecast:{zip}", zip, () => FetchForecast(zip));

    public Task<ForecastResult> GetForecastByPlaceId(string placeId) =>
        GetOrFetchForecast($"forecast:place:{placeId}", placeId, () => FetchForecastByPlaceId(placeId));

    private async Task<ForecastResult> GetOrFetchForecast(string cacheKey, string location, Func<Task<ForecastResult>> fetch)
    {
        // Serve repeat lookups from memory so we don't spend Google/NWS calls every time.
        if (_cache.TryGetValue(cacheKey, out ForecastSuccess? cached) && cached is not null)
        {
            return cached;
        }

        ForecastResult result;
        try
        {
            result = await fetch();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            // Geocoding or the NWS grid lookup threw. Report it as an upstream failure, not a 500.
            _logger.LogError(ex, "Unexpected upstream error while fetching the forecast for {Location}", location);
            return new UpstreamFailure("Upstream", "A weather data provider is unavailable.");
        }

        // Only cache successes. A failure should be retried on the next request.
        if (result is ForecastSuccess success)
        {
            _cache.Set(cacheKey, success, CacheDuration);
        }

        return result;
    }

    public async Task<IReadOnlyList<CitySuggestion>> GetCitySuggestions(string query, CancellationToken cancellationToken = default)
    {
        query = query.Trim();

        // Same rules the UI applies; enforced here too so the API can't be used to burn Places quota.
        if (query.Length < MinSuggestionLength || char.IsDigit(query[0]))
        {
            return [];
        }

        var cacheKey = $"suggest:{query.ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<CitySuggestion>? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var httpClient = _httpClientFactory.CreateClient("GeoCode");
            var apiKey = _configuration["APIs:GeoCode:Key"];

            // The GeoCode client points at .../maps/api/geocode/; Places lives next to it.
            var requestUri = new Uri(httpClient.BaseAddress!,
                $"../place/autocomplete/json?input={Uri.EscapeDataString(query)}&types=(cities)&components=country:us&key={apiKey}");

            var response = await httpClient.GetFromJsonAsync<PlacesAutocompleteResponse>(requestUri, cancellationToken);
            if (response?.Status is not ("OK" or "ZERO_RESULTS"))
            {
                _logger.LogWarning("Places autocomplete returned Status {Status}: {Error}.", response?.Status, response?.ErrorMessage);
                return [];
            }

            // Keep only predictions that have both pieces: the text to display and the place ID to resolve later.
            IReadOnlyList<CitySuggestion> suggestions = (response.Predictions ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p.Description) && !string.IsNullOrWhiteSpace(p.PlaceId))
                .Select(p => new CitySuggestion(p.Description!, p.PlaceId!))
                .Take(MaxSuggestions)
                .ToList();

            _cache.Set(cacheKey, suggestions, SuggestionCacheDuration);
            return suggestions;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller moved on (e.g. the user kept typing and the UI aborted this request). Not an error.
            return [];
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            _logger.LogWarning(ex, "City autocomplete failed for '{Query}'.", query);
            return [];
        }
    }

    private sealed record PlacesAutocompleteResponse(string? Status, [property: JsonPropertyName("error_message")] string? ErrorMessage, List<PlacePrediction>? Predictions);
    private sealed record PlacePrediction(string? Description, [property: JsonPropertyName("place_id")] string? PlaceId);

    private async Task<ForecastResult> FetchForecast(string zip)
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

        return await FetchForecastForLocation(coordinates, zip);
    }

    private async Task<ForecastResult> FetchForecastByPlaceId(string placeId)
    {
        GeoLocation? geoLocation = await GetGeoLocationByPlaceId(placeId);
        if (geoLocation == null)
        {
            return Failed("GeoCode", $"Failed to fetch GeoLocation for place: {placeId}");
        }

        var coordinates = geoLocation.results?.FirstOrDefault();
        if (coordinates == null)
        {
            // The geocoder answered but found nothing: the place ID is bad or no longer exists.
            return new InvalidPlace(placeId);
        }

        return await FetchForecastForLocation(coordinates, placeId);
    }

    /// <summary>Everything after geocoding: NWS grid point, daily/hourly/current forecasts, and alerts.</summary>
    private async Task<ForecastResult> FetchForecastForLocation(Result coordinates, string location)
    {
        var lat = coordinates.geometry.Location.Lat;
        var lng = coordinates.geometry.Location.Lng;

        OfficeGridPoints? gridPoints = await GetGridPoints(lat, lng);
        if (gridPoints == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch Grid Points.");
        }

        var dailyForecast = await GetWithRetry<DailyForecast>(gridPoints.Forecast);
        if (dailyForecast == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch daily forecast.");
        }
        var hourlyForecast = await GetWithRetry<HourlyForecast>(gridPoints.ForecastHourly);
        if (hourlyForecast == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch hourly forecast.");
        }
        var currentForecast = await GetCurrentForecast(gridPoints.ObservationStations);
        if (currentForecast == null)
        {
            return Failed("NationalWeatherService", "Failed to fetch current forecast.");
        }

        // Alerts are a bonus. If they fail, still return the forecast (with no alerts).
        ActiveAlerts? currentAlerts = null;
        try
        {
            currentAlerts = await GetActiveAlerts(lat, lng);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load active alerts for {Location}; returning the forecast without them.", location);
        }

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

    /// <summary>GET and deserialize from NWS, trying up to MaxAttempts times with a growing pause.</summary>
    private async Task<T?> GetWithRetry<T>(string url)
        where T : class
    {
        var httpClient = _httpClientFactory.CreateClient("NationalWeatherService");

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                var data = await httpClient.GetFromJsonAsync<T>(url);
                if (data != null)
                {
                    return data;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException)
            {
                _logger.LogWarning("NWS call failed (attempt {Attempt}/{Max}): {Message}", attempt, MaxAttempts, ex.Message);
            }

            if (attempt < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt));
            }
        }

        _logger.LogError("NWS did not return {Type} after {Max} attempts.", typeof(T).Name, MaxAttempts);
        return null;
    }

    /// <summary>The "current" data comes from the nearest observation station, so it takes two calls.</summary>
    private async Task<CurrentForecast?> GetCurrentForecast(string stationsUrl)
    {
        var stations = await GetWithRetry<Stations>(stationsUrl);
        var closestStation = stations?.observationStations?.FirstOrDefault();
        if (closestStation == null)
        {
            return null;
        }

        return await GetWithRetry<CurrentForecast>(closestStation + "/observations/latest");
    }

    private async Task<GeoLocation?> GetGeoLocation(string zip)
    {
        var httpClient = _httpClientFactory.CreateClient("GeoCode");
        var geoApiKey = _configuration["APIs:GeoCode:Key"];

        var completeUrl = $"{httpClient.BaseAddress}json?components=postal_code:{Uri.EscapeDataString(zip)}%7Ccountry:US&key={geoApiKey}";

        return await httpClient.GetFromJsonAsync<GeoLocation>(completeUrl);
    }

    private async Task<GeoLocation?> GetGeoLocationByPlaceId(string placeId)
    {
        var httpClient = _httpClientFactory.CreateClient("GeoCode");
        var geoApiKey = _configuration["APIs:GeoCode:Key"];

        var completeUrl = $"{httpClient.BaseAddress}json?place_id={Uri.EscapeDataString(placeId)}&key={geoApiKey}";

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

