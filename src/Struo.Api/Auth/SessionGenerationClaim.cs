using System.Globalization;
using System.Security.Claims;

namespace Struo.Api.Auth;

/// <summary>
/// The claim a cookie ticket carries: the user's session generation when the session was issued. Every cookie
/// request compares it with the stored generation. A ticket without the claim counts as generation 0, so a
/// session issued before the claim existed stays valid until the generation moves.
/// </summary>
public static class SessionGenerationClaim
{
    public const string Type = "struo:session-generation";

    public static Claim Create(long generation) =>
        new(Type, generation.ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64);

    public static long Read(ClaimsPrincipal? principal) =>
        long.TryParse(principal?.FindFirst(Type)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
}
