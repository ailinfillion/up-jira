using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace UpJira.Api.Services;

public static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? throw new InvalidOperationException("Token sin claim 'sub'.");
        return Guid.Parse(value);
    }
}
