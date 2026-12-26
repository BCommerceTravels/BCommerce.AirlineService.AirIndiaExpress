namespace BCommerce.AirlineService.AirIndiaExpress.Auth
{
    internal enum LoginOutcome
    {
        /// <summary>A session token was issued.</summary>
        Succeeded,

        /// <summary>
        /// AIX refused these credentials (a 4xx with a dotREZ error code, e.g. <c>nsk-server:Credentials:Failed</c> or
        /// <c>nsk-server:AgentNotActive</c>). Sending them again will not help, so the refusal is remembered.
        /// </summary>
        Rejected,

        /// <summary>No usable answer (5xx, deadline, network, unreadable reply). Worth trying again later.</summary>
        Unavailable
    }

    /// <summary>The outcome of one login. Never carries a credential; the token only inside <see cref="Session"/>.</summary>
    internal sealed class LoginResult
    {
        /// <summary>Error code used when there is no answer from AIX at all.</summary>
        internal const string NoResponseCode = "NoResponse";

        /// <summary>Error code used when a 2xx answer carries no token or cannot be read.</summary>
        internal const string UnreadableResponseCode = "UnreadableResponse";

        private LoginResult(LoginOutcome outcome, NavitaireSession? session, string? errorCode, int? statusCode, bool fromMemory)
        {
            Outcome = outcome;
            Session = session;
            ErrorCode = errorCode;
            StatusCode = statusCode;
            FromMemory = fromMemory;
        }

        internal LoginOutcome Outcome { get; }

        internal NavitaireSession? Session { get; }

        /// <summary>The dotREZ error code, or one of this class's codes; null on success.</summary>
        internal string? ErrorCode { get; }

        /// <summary>HTTP status of the answer; null when there was no answer or the refusal came from memory.</summary>
        internal int? StatusCode { get; }

        /// <summary>True when the refusal is a remembered one and AIX was not called.</summary>
        internal bool FromMemory { get; }

        internal static LoginResult Succeeded(NavitaireSession session, int statusCode) =>
            new(LoginOutcome.Succeeded, session, null, statusCode, false);

        internal static LoginResult Rejected(string errorCode, int? statusCode, bool fromMemory) =>
            new(LoginOutcome.Rejected, null, errorCode, statusCode, fromMemory);

        internal static LoginResult Unavailable(string errorCode, int? statusCode) =>
            new(LoginOutcome.Unavailable, null, errorCode, statusCode, false);
    }
}
