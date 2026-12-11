using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MantaRays_API.Security;

/// <summary>
/// Rejects requests that don't send the shared secret in the X-Api-Key header.
/// The expected value comes from configuration key "ApiAccess:Key" (checked at startup in Program.cs).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireApiKeyAttribute : Attribute, IAuthorizationFilter
{
    public const string HeaderName = "X-Api-Key";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var expected = context.HttpContext.RequestServices
            .GetRequiredService<IConfiguration>()["ApiAccess:Key"] ?? string.Empty;

        var provided = context.HttpContext.Request.Headers[HeaderName].ToString();

        // FixedTimeEquals avoids leaking how many leading characters matched via response timing.
        var isValid = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(expected));

        if (!isValid)
        {
            context.Result = new UnauthorizedResult(); // 401
        }
    }
}
