using MantaRays_Weather.Interfaces;
using MantaRays_Weather.Models;

namespace MantaRays_Weather.Services;

public class MantaRaysAPIService : IMantaRaysAPIService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<MantaRaysAPIService> _logger;

    public MantaRaysAPIService(HttpClient httpClient, ILogger<MantaRaysAPIService> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<ApiResult> GetForecastByZip(string zip)
    {
        try
        {
            // GET {BaseUrl}/forecast/zip/90210
            var response = await _httpClient.GetAsync($"forecast/zip/{Uri.EscapeDataString(zip)}");

            if (response.IsSuccessStatusCode)
            {
                var dto = await response.Content.ReadFromJsonAsync<ForecastResponse>();
                if (dto?.Forecast == null)
                {
                    return Failed("The forecast response was empty.");
                }

                return new ApiResult { IsSuccess = true, City = dto.City, Data = dto.Forecast };
            }

            // 400 / 502: the API returns a ProblemDetails body with a "detail" message.
            var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>();
            return Failed(problem?.Detail ?? $"The weather service returned {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            _logger.LogError(ex, "Could not get the forecast from the MantaRays API.");
            return Failed("The weather service is unavailable. Please try again.");
        }
    }

    public async Task<IReadOnlyList<string>> GetCitySuggestions(string query, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _httpClient.GetFromJsonAsync<List<string>>(
                $"forecast/suggest?q={Uri.EscapeDataString(query)}", cancellationToken);
            return result ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            // Autocomplete is a nicety; a failure just means no suggestions.
            _logger.LogWarning(ex, "Could not get city suggestions from the MantaRays API.");
            return [];
        }
    }

    private static ApiResult Failed(string message) => new() { IsSuccess = false, ErrorMessage = message };

    // Shapes of the API's JSON responses (see ForecastController in MantaRays_API).
    private record ForecastResponse(string? City, CombinedForecast? Forecast);
    private record ProblemResponse(string? Detail);
}
