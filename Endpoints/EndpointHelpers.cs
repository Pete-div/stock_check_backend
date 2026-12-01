using System.Security.Claims;

namespace stockCheck.Endpoints;

public static class EndpointHelpers
{
    public const string EditorPolicy = "Editor";

    public static string? UserId(this ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    public static string NormalizeTicker(string ticker) => ticker.Trim().ToUpperInvariant();
}
