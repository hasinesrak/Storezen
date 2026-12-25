using System.Security.Claims;

namespace Storezen.Infrastructure;

public static class ClaimsPrincipalExtensions
{
    /// <summary>Returns the signed-in user's database id, or null when not authenticated.</summary>
    public static int? GetUserId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
