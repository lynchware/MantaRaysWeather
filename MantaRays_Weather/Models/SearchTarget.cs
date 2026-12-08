namespace MantaRays_Weather.Models;

/// <summary>What the user asked to look up: the text in the box, plus the Google place ID if they picked a suggested city.</summary>
public record SearchTarget(string Text, string? PlaceId = null);
