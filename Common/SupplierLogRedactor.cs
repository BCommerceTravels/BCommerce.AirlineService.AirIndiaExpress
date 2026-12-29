using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace BCommerce.AirlineService.AirIndiaExpress.Common
{
    /// <summary>
    /// Masks credentials and passenger personal data in the COPY of a payload written to the supplier archive (MinIO
    /// "airlinelogs"; VAPT L5: archives drop PII). What is sent to AIX, parsed and returned is never touched. Everything
    /// else (keys, codes, prices, the PNR) is kept verbatim so the archive stays useful for supplier disputes.
    /// </summary>
    internal static class SupplierLogRedactor
    {
        internal const string Mask = "***";

        /// <summary>Archived instead of the payload if a pattern times out: fail closed, never the raw text.</summary>
        internal const string RedactionTimedOutMarker = "(payload withheld: credential redaction timed out)";

        private const RegexOptions PatternOptions = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        private const string JsonReplacement = "${key}\"" + Mask + "\"";
        private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

        // "password" (token request credentials) and "token" (token response data.token); then the personal data of the
        // booking calls and the booking read (names, birth dates, e-mail, phone, address, GSTIN, passport numbers and expiry dates).
        private static readonly Regex SecretJsonProperty = new(
            @"(?<key>""(?:password|newPassword|token|first|middle|last|dateOfBirth|emailAddress|number|lineOne|lineTwo|lineThree|postalCode|customerNumber|companyName|documentNumber|expirationDate)""\s*:\s*)""(?:[^""\\]|\\.)*""",
            PatternOptions, MatchTimeout);

        // dotREZ carries the session token as the raw "Authorization" header value on every call after login.
        private static readonly HashSet<string> CredentialHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie"
        };

        /// <summary>Masks the string value of credential and personal-data properties (case-insensitive).</summary>
        [return: NotNullIfNotNull(nameof(json))]
        internal static string? RedactJson(string? json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return json;
            }

            try
            {
                return SecretJsonProperty.Replace(json, JsonReplacement);
            }
            catch (RegexMatchTimeoutException)
            {
                // Deliberate fail-closed: the archive gets a visible marker rather than an unredacted secret.
                return RedactionTimedOutMarker;
            }
        }

        /// <summary>The mask for a credential-bearing header, otherwise the values joined.</summary>
        internal static string MaskHeaderValue(string headerName, IEnumerable<string> headerValues)
            => CredentialHeaders.Contains(headerName) ? Mask : string.Join(", ", headerValues);
    }
}
