using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.Shared.DTOs;

namespace BCommerce.AirlineService.AirIndiaExpress.Auth
{
    /// <summary>
    /// Builds the AIX account from the supplier configuration the Airline API puts in <see cref="ProviderSessionData"/>.
    /// Fails closed: if any setting is missing there is no account and no call is made.
    /// </summary>
    internal static class AirIndiaExpressAccountResolver
    {
        /// <summary>The account, or null with the NAMES of the missing settings (never their values).</summary>
        internal static AccountResolution Resolve(ProviderSessionData? sessionData)
        {
            string? baseUrl = null;
            string? domainCode = null;
            sessionData?.SuppEndPoints?.TryGetValue(AirIndiaExpressConstants.BaseUrlEndpointKey, out baseUrl);
            sessionData?.SuppConfigList?.TryGetValue(AirIndiaExpressConstants.DomainCodeConfigKey, out domainCode);
            var userName = SupplierLogin.UserName(sessionData?.SuppConfigList, sessionData?.UserName);
            var password = SupplierLogin.Password(sessionData?.SuppConfigList, sessionData?.Password);

            var missing = new List<string>();
            AddIfMissing(missing, AirIndiaExpressConstants.BaseUrlEndpointKey, baseUrl);
            AddIfMissing(missing, AirIndiaExpressConstants.DomainCodeConfigKey, domainCode);
            AddIfMissing(missing, SupplierLogin.UserNameKey, userName);
            // A password is never trimmed or judged by its whitespace: only an empty one is missing.
            if (string.IsNullOrEmpty(password))
            {
                missing.Add(SupplierLogin.PasswordKey);
            }

            return missing.Count > 0
                ? new AccountResolution(null, missing)
                : new AccountResolution(new AirIndiaExpressAccount(baseUrl!.Trim(), domainCode!.Trim(), userName.Trim(), password), missing);
        }

        private static void AddIfMissing(List<string> missing, string setting, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                missing.Add(setting);
            }
        }
    }

    /// <param name="Account">The account, when every setting is present.</param>
    /// <param name="MissingSettings">Names of the settings that are missing (empty when <paramref name="Account"/> is set).</param>
    internal sealed record AccountResolution(AirIndiaExpressAccount? Account, IReadOnlyList<string> MissingSettings);
}
