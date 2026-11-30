using System.Security.Claims;

namespace KSS.Helper.Authorization
{
    /// <summary>
    /// Decides whether a bulk name lookup may include each person's national ID.
    /// Only callers holding one of the case permissions below receive it: their case
    /// screens match and display persons by national ID. Everyone else receives the
    /// names with an empty national ID. The check reads the "permission" claims on the
    /// caller's token, matched exactly as PermissionAuthorizationHandler matches them.
    /// </summary>
    public static class NationalIdDisclosure
    {
        public static readonly IReadOnlyList<string> Permissions = new[]
        {
            "CustomerRisk.Case.Read",
            "CustomerRisk.Search.Read",
            "CustomerRisk.Case.Modify",
        };

        public static bool MayRead(ClaimsPrincipal? user) =>
            user?.Identity?.IsAuthenticated == true
            && user.Claims.Any(c => c.Type == "permission" && Permissions.Contains(c.Value));
    }
}
