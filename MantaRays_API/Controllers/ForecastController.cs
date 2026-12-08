using MantaRays_API.Interfaces;
using MantaRays_API.Models;
using MantaRays_API.Security;
using Microsoft.AspNetCore.Mvc;

namespace MantaRays_API.Controllers;

[ApiController]
[Route("[controller]")]
[RequireApiKey]
public class ForecastController : ControllerBase
{
    private readonly IForecastAPIService _forecastService;

    public ForecastController(IForecastAPIService forecastService)
    {
        _forecastService = forecastService;
    }

    // GET forecast/suggest?q=Aus
    [HttpGet("suggest")]
    [ProducesResponseType<IReadOnlyList<CitySuggestion>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Suggest([FromQuery] string? q, CancellationToken cancellationToken)
    {
        return Ok(await _forecastService.GetCitySuggestions(q ?? string.Empty, cancellationToken));
    }

    // GET forecast/zip/90210
    [HttpGet("zip/{zip:regex(^[[0-9]]{{5}}$)}")]
    [ProducesResponseType<ForecastDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetByZip(string zip)
    {
        ForecastResult result = await _forecastService.GetForecastByZip(zip);

        // No discard arm on purpose: adding a case to the union produces a compiler warning here.
        return result switch
        {
            ForecastSuccess s => Ok(new ForecastDto(s.City, s.Forecast)),
            InvalidZip z => Problem($"'{z.Zip}' is not a valid zip code.", statusCode: StatusCodes.Status400BadRequest),
            UpstreamFailure u => Problem(u.Message, statusCode: StatusCodes.Status502BadGateway),
        };
    }
}

public record ForecastDto(string? City, CombinedForecast Forecast);
