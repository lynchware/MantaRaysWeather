using System.Text.Json;

namespace MantaRays_Weather.Models;

/// <summary>What the user asked to look up: the text in the box, plus the Google place ID if they picked a suggested city.</summary>
public record SearchTarget(string Text, string? PlaceId = null)
{
    /// <summary>JSON, URL-encoded: the cookie helper writes values raw, so accents, commas and semicolons in a city name would otherwise corrupt it.</summary>
    public string ToCookieValue() => Uri.EscapeDataString(JsonSerializer.Serialize(this));

    /// <summary>The inverse of <see cref="ToCookieValue"/>; null if the cookie is missing, blank, or not something we wrote.</summary>
    public static SearchTarget? FromCookieValue(string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            return null;
        }

        try
        {
            var target = JsonSerializer.Deserialize<SearchTarget>(Uri.UnescapeDataString(cookie));
            return string.IsNullOrWhiteSpace(target?.Text) ? null : target;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
