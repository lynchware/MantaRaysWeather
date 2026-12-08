namespace MantaRays_API.Models;

/// <summary>One city autocomplete result: the text to show, and the Google place ID to resolve it with later.</summary>
public record CitySuggestion(string Description, string PlaceId);
