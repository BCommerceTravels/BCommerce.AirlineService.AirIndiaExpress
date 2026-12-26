using System.Net;
using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Auth
{
    /// <summary>
    /// Opens a Navitaire dotREZ session for an AIX API agent (<c>POST api/nsk/v1/token</c>).
    /// Every login gets a NEW session: a dotREZ token holds one draft booking, so it is never shared between requests.
    /// A refused login is remembered for <see cref="AirIndiaExpressConstants.RejectedLoginMemory"/> so a wrong or
    /// expired password is not sent again on every search (AIX spec 4.3.6).
    /// </summary>
    internal sealed class AirIndiaExpressAuthClient
    {
        private const string Operation = "Auth";

        private readonly NavitaireTransport _transport;
        private readonly IMemoryCache _rejectedLogins;
        private readonly ILogger _logger;

        /// <param name="transport">Sends and archives the call.</param>
        /// <param name="rejectedLogins">Process-wide memory cache (singleton) that remembers refused logins.</param>
        /// <param name="logger">Structured log; never receives the token, the password or the user name.</param>
        internal AirIndiaExpressAuthClient(NavitaireTransport transport, IMemoryCache rejectedLogins, ILogger logger)
        {
            _transport = transport;
            _rejectedLogins = rejectedLogins;
            _logger = logger;
        }

        /// <summary>
        /// Logs in. Returns Succeeded with a new session, Rejected (refused, now remembered) or Unavailable (try later).
        /// A cancellation by the caller is passed on as <see cref="OperationCanceledException"/>.
        /// </summary>
        internal async Task<LoginResult> LoginAsync(AirIndiaExpressAccount account, string? sessionId, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(account);

            if (_rejectedLogins.TryGetValue(account.RejectedLoginKey, out string? rememberedCode) && rememberedCode != null)
            {
                _logger.LogWarning("AIX login not sent: these credentials were refused in the last {Minutes} min. ErrorCode={ErrorCode} SessionId={SessionId}",
                    AirIndiaExpressConstants.RejectedLoginMemory.TotalMinutes, rememberedCode, sessionId);
                return LoginResult.Rejected(rememberedCode, null, fromMemory: true);
            }

            var call = new NavitaireCall($"{account.BaseUrl}/{AirIndiaExpressConstants.TokenPath}", null, Operation, AirIndiaExpressConstants.LoginTimeout, sessionId);
            var answer = await _transport.PostAsync(call, NavitaireTransport.Serialize(BuildTokenRequest(account)), cancellationToken).ConfigureAwait(false);
            return answer == null
                ? LoginResult.Unavailable(LoginResult.NoResponseCode, null)
                : Interpret(account, answer, sessionId);
        }

        private LoginResult Interpret(AirIndiaExpressAccount account, NavitaireAnswer answer, string? sessionId)
        {
            if (answer.IsSuccess)
            {
                return ReadSession(answer, sessionId);
            }

            var errorCode = NavitaireTransport.ReadErrorCode(answer.Body);
            if (IsRefusal(answer.StatusCode) && errorCode != null)
            {
                _rejectedLogins.Set(account.RejectedLoginKey, errorCode, AirIndiaExpressConstants.RejectedLoginMemory);
                _logger.LogError("AIX login refused; not retried for {Minutes} min. StatusCode={StatusCode} ErrorCode={ErrorCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                    AirIndiaExpressConstants.RejectedLoginMemory.TotalMinutes, answer.StatusCode, errorCode, answer.ElapsedMs, sessionId);
                return LoginResult.Rejected(errorCode, answer.StatusCode, fromMemory: false);
            }

            _logger.LogWarning("AIX login failed. StatusCode={StatusCode} ErrorCode={ErrorCode} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                answer.StatusCode, errorCode, answer.ElapsedMs, sessionId);
            return LoginResult.Unavailable(errorCode ?? $"Http{answer.StatusCode}", answer.StatusCode);
        }

        private LoginResult ReadSession(NavitaireAnswer answer, string? sessionId)
        {
            NavitaireTokenData? data;
            try
            {
                data = NavitaireTransport.ReadEnvelope<NavitaireTokenData>(answer.Body)?.Data;
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "AIX login answer could not be read. StatusCode={StatusCode} ElapsedMs={ElapsedMs} SessionId={SessionId}", answer.StatusCode, answer.ElapsedMs, sessionId);
                return LoginResult.Unavailable(LoginResult.UnreadableResponseCode, answer.StatusCode);
            }

            if (string.IsNullOrWhiteSpace(data?.Token))
            {
                _logger.LogWarning("AIX login answer has no token. StatusCode={StatusCode} ElapsedMs={ElapsedMs} SessionId={SessionId}", answer.StatusCode, answer.ElapsedMs, sessionId);
                return LoginResult.Unavailable(LoginResult.UnreadableResponseCode, answer.StatusCode);
            }

            var idleMinutes = data.IdleTimeoutInMinutes is > 0 ? data.IdleTimeoutInMinutes.Value : AirIndiaExpressConstants.DefaultIdleTimeoutMinutes;
            _logger.LogInformation("AIX login succeeded. StatusCode={StatusCode} IdleTimeoutMinutes={IdleTimeoutMinutes} ElapsedMs={ElapsedMs} SessionId={SessionId}",
                answer.StatusCode, idleMinutes, answer.ElapsedMs, sessionId);
            return LoginResult.Succeeded(new NavitaireSession(data.Token, TimeSpan.FromMinutes(idleMinutes), DateTimeOffset.UtcNow), answer.StatusCode);
        }

        /// <summary>A 4xx is a refusal of these credentials; 408 (timeout) and 429 (throttled) are only "try later".</summary>
        private static bool IsRefusal(int statusCode) =>
            statusCode is >= 400 and < 500 && statusCode != (int)HttpStatusCode.RequestTimeout && statusCode != (int)HttpStatusCode.TooManyRequests;

        private static NavitaireTokenRequest BuildTokenRequest(AirIndiaExpressAccount account) => new()
        {
            Credentials = new NavitaireCredentials
            {
                Username = account.UserName,
                Password = account.Password,
                Domain = account.DomainCode
            }
        };
    }
}
