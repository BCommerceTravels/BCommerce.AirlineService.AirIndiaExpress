using BCommerce.AirlineService.AirIndiaExpress.Common;

namespace BCommerce.AirlineService.AirIndiaExpress.Auth
{
    /// <summary>
    /// A dotREZ session token. The token IS the booking session: the draft booking built by sell / passengers / payment
    /// lives against it until commit, so one session serves one flow and is never shared between users. A class, not a
    /// record, so no generated <c>ToString</c> can expose the token. A token kept with the flight session (design doc §4)
    /// is <see cref="IsKept"/>: it may have expired, and its draft may hold journeys an earlier step sold.
    /// </summary>
    internal sealed class NavitaireSession
    {
        private const string AuthorizationHeader = "Authorization";

        internal NavitaireSession(string token, TimeSpan idleTimeout, DateTimeOffset issuedUtc)
        {
            Token = token;
            IdleTimeout = idleTimeout;
            IssuedUtc = issuedUtc;
        }

        /// <summary>
        /// The token the search put in the fare's <c>SearchResult.JSessionId</c> (kept encrypted by the Airline API). Its
        /// idle timeout is not known here, so the default; its issue time is not known either.
        /// </summary>
        internal static NavitaireSession Kept(string token) =>
            new(token, TimeSpan.FromMinutes(AirIndiaExpressConstants.DefaultIdleTimeoutMinutes), DateTimeOffset.MinValue) { IsKept = true };

        internal string Token { get; }

        /// <summary>True for a token taken from the flight session; false for one this request logged in for.</summary>
        internal bool IsKept { get; private init; }

        /// <summary>Navitaire ends the session after this long without a call.</summary>
        internal TimeSpan IdleTimeout { get; }

        internal DateTimeOffset IssuedUtc { get; }

        /// <summary>
        /// Adds the token as the raw <c>Authorization</c> header value (no "Bearer" scheme), as in every AIX sample.
        /// Any earlier value is replaced.
        /// </summary>
        internal void Authorize(HttpRequestMessage request)
        {
            ArgumentNullException.ThrowIfNull(request);
            request.Headers.Remove(AuthorizationHeader);
            request.Headers.TryAddWithoutValidation(AuthorizationHeader, Token);
        }

        public override string ToString() => $"NavitaireSession {{ IssuedUtc = {IssuedUtc:o}, IdleTimeout = {IdleTimeout} }}";
    }
}
