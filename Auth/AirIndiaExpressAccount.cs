using System.Security.Cryptography;
using System.Text;
using BCommerce.AirlineService.AirIndiaExpress.Common;

namespace BCommerce.AirlineService.AirIndiaExpress.Auth
{
    /// <summary>
    /// One AIX API agent: host, domain, user and password, as configured for the supplier. A class, not a record, so no
    /// generated <c>ToString</c> or equality can expose the password.
    /// </summary>
    internal sealed class AirIndiaExpressAccount
    {
        internal AirIndiaExpressAccount(string baseUrl, string domainCode, string userName, string password)
        {
            BaseUrl = baseUrl.TrimEnd('/');
            DomainCode = domainCode;
            UserName = userName;
            Password = password;
            RejectedLoginKey = AirIndiaExpressConstants.RejectedLoginKeyPrefix + Hash($"{BaseUrl}|{DomainCode}|{UserName}|{Password}");
            CacheScope = Hash($"{BaseUrl}|{DomainCode}|{UserName}");
        }

        /// <summary>The dotREZ host without a trailing slash, e.g. https://dotrezapi.test.I5.navitaire.com.</summary>
        internal string BaseUrl { get; }

        internal string DomainCode { get; }

        internal string UserName { get; }

        internal string Password { get; }

        /// <summary>
        /// In-memory key of a refused login. A hash, so the key holds no credential; it includes the password, so a
        /// corrected password is tried at once instead of waiting for the remembered refusal to expire.
        /// </summary>
        internal string RejectedLoginKey { get; }

        /// <summary>Scopes this account's in-memory entries (SHA-256 of host, domain and user; never the password).</summary>
        internal string CacheScope { get; }

        public override string ToString() => $"AirIndiaExpressAccount {{ BaseUrl = {BaseUrl}, DomainCode = {DomainCode} }}";

        private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
