using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        /// <summary>A dotREZ session for one operation after search: the fare's kept token, or a fresh login.</summary>
        private sealed record DotRezSession(AirIndiaExpressAccount Account, AirIndiaExpressSearchSettings Settings, NavitaireSession Session, AirIndiaExpressClient Client);

        /// <summary>
        /// Account, settings and a session: the fare's kept token when one is given (no login), otherwise a fresh login.
        /// Null (logged) when any is missing or refused, and then nothing else is sent.
        /// </summary>
        private async Task<DotRezSession?> OpenSessionAsync(string operation, string sessionId, CancellationToken cancellationToken, string? keptToken = null)
        {
            var resolution = AirIndiaExpressAccountResolver.Resolve(providerSessionData);
            if (resolution.Account == null)
            {
                _logger.LogError("AIX {Operation} not sent: supplier configuration incomplete. Missing={Missing} SessionId={SessionId}",
                    operation, string.Join(",", resolution.MissingSettings), sessionId);
                return null;
            }

            var settings = AirIndiaExpressSearchSettings.From(providerSessionData);
            if (settings == null)
            {
                _logger.LogError("AIX {Operation} not sent: no supplier currency is configured. SessionId={SessionId}", operation, sessionId);
                return null;
            }

            var transport = CreateTransport();
            var client = new AirIndiaExpressClient(transport, _logger);
            if (!string.IsNullOrWhiteSpace(keptToken))
            {
                _logger.LogInformation("AIX {Operation}: using the flight session's AIX token, no login. SessionId={SessionId}", operation, sessionId);
                return new DotRezSession(resolution.Account, settings, NavitaireSession.Kept(keptToken), client);
            }

            var login = await new AirIndiaExpressAuthClient(transport, _memoryCache, _logger).LoginAsync(resolution.Account, sessionId, cancellationToken).ConfigureAwait(false);
            return login.Outcome == LoginOutcome.Succeeded
                ? new DotRezSession(resolution.Account, settings, login.Session!, client)
                : null;
        }

        /// <summary>
        /// Runs <paramref name="step"/> on the fare's kept token (design doc §4: one login per flight session). When the step
        /// is not <paramref name="served"/> there (the token expired after 15 min idle, a call was refused or got no answer),
        /// it logs in once and runs the step again on the new session, so the worst case is the old behaviour plus one call.
        /// Returns the step's value and the session it ended on (null when no session could be opened); the caller stores
        /// that session's token with the fare it returns.
        /// </summary>
        private async Task<(T Value, DotRezSession? Session)> RunOnFlightSessionAsync<T>(string operation, string? keptToken, string sessionId,
            Func<DotRezSession, Task<T>> step, Func<T, bool> served)
        {
            var session = await OpenSessionAsync(operation, sessionId, CancellationToken.None, keptToken).ConfigureAwait(false);
            if (session == null)
            {
                return (default!, null);
            }

            var value = await step(session).ConfigureAwait(false);
            if (served(value) || !session.Session.IsKept)
            {
                return (value, session);
            }

            _logger.LogInformation("AIX {Operation}: the kept AIX token did not serve the step; logging in again. SessionId={SessionId}", operation, sessionId);
            var fresh = await OpenSessionAsync(operation, sessionId, CancellationToken.None).ConfigureAwait(false);
            return fresh == null ? (default!, null) : (await step(fresh).ConfigureAwait(false), fresh);
        }

        /// <summary>
        /// Before a trip/sell: a kept token's draft may hold journeys an earlier step sold (and their held seats), so they are
        /// removed first. A fresh login's draft is empty. False when the clear was refused: the step then fails on this token.
        /// </summary>
        private static Task<bool> ReadyToSellAsync(DotRezSession session, string sessionId) =>
            session.Session.IsKept
                ? session.Client.ClearJourneysAsync(session.Account.BaseUrl, session.Session, sessionId, CancellationToken.None)
                : Task.FromResult(true);
    }
}
