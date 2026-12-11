namespace MantaRays_Weather.Models;

/// <summary>One city autocomplete result from the API: text to display, and the Google place ID to look the forecast up by.</summary>
public record CitySuggestion(string Description, string PlaceId);
