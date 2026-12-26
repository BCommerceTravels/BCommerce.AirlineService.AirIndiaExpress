using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        /// <summary>
        /// Reprice step (design doc §6): trip/sell of the repriced journeys on the reprice session, then GET baggageAllowances,
        /// whose check-in and cabin allowance replace the configured estimate on <paramref name="repriced"/>. Baggage is shown
        /// information only: any failure keeps the search's values, is logged, and never fails the reprice. Reads take no
        /// client token, so CancellationToken.None with each call's own deadline.
        /// </summary>
        private async Task AddBaggageAllowanceAsync(DotRezSession session, AirIndiaExpressSellKey key, SearchResult repriced, string sessionId)
        {
            var sale = AirIndiaExpressTripSell.BuildRequest(key, repriced.Request, session.Settings);
            var booking = await session.Client.TripSellAsync(session.Account.BaseUrl, session.Session, sale, sessionId, CancellationToken.None).ConfigureAwait(false);
            string? adultKey = AirIndiaExpressBaggageAllowanceMapper.AdultKey(booking);
            if (adultKey == null)
            {
                LogBaggageKept("trip/sell holds no adult", repriced, sessionId);
                return;
            }

            var data = await session.Client.BaggageAllowancesAsync(session.Account.BaseUrl, session.Session, sessionId, CancellationToken.None).ConfigureAwait(false);
            var baggage = AirIndiaExpressBaggageAllowanceMapper.ForJourneys(data, adultKey, key, out var reason);
            if (baggage == null)
            {
                LogBaggageKept(reason, repriced, sessionId);
                return;
            }

            AirIndiaExpressBaggageAllowanceMapper.Apply(repriced, baggage);
            _logger.LogInformation("AIX reprice: baggage allowance confirmed. CheckIn={CheckIn} FlightGuId={FlightGuId} SessionId={SessionId}",
                repriced.BaggageIncludedInFare, repriced.FlightGuId, sessionId);
        }

        private void LogBaggageKept(string reason, SearchResult repriced, string sessionId) =>
            _logger.LogWarning("AIX reprice: baggage allowance not read, the search value is kept. Reason={Reason} FlightGuId={FlightGuId} SessionId={SessionId}",
                reason, repriced.FlightGuId, sessionId);
    }
}
