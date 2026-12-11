namespace MantaRays_API.Models;

public record class ForecastSuccess(string? City, CombinedForecast Forecast);

public record class InvalidZip(string Zip);

public record class InvalidPlace(string PlaceId);

public record class UpstreamFailure(string Source, string Message);

/// <summary>
/// Every possible outcome of looking up a forecast. Consumers must handle each case.
/// </summary>
public union ForecastResult(ForecastSuccess, InvalidZip, InvalidPlace, UpstreamFailure);