using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        /// <summary>A logged-in dotREZ session for one operation after search (reprice, fare rules).</summary>
        private sealed record DotRezSession(AirIndiaExpressAccount Account, AirIndiaExpressSearchSettings Settings, NavitaireSession Session, AirIndiaExpressClient Client);

        /// <summary>
        /// Account, settings and a fresh login; null (logged) when any is missing or refused, and then nothing else is sent.
        /// The token is not kept: these calls change no booking state (spec §5), and it expires on its own (design doc §11).
        /// </summary>
        private async Task<DotRezSession?> OpenSessionAsync(string operation, string sessionId, CancellationToken cancellationToken)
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
            var login = await new AirIndiaExpressAuthClient(transport, _memoryCache, _logger).LoginAsync(resolution.Account, sessionId, cancellationToken).ConfigureAwait(false);
            return login.Outcome == LoginOutcome.Succeeded
                ? new DotRezSession(resolution.Account, settings, login.Session!, new AirIndiaExpressClient(transport, _logger))
                : null;
        }
    }
}
