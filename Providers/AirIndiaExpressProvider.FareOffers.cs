using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    /// <summary>
    /// FareOffers: AIX bundles (design doc §12). Bundles are priced only for a booking in state, so this is the fare's kept
    /// token (or a login, §4) → trip/sell of the chosen result → one bundle availability call per journey. The tiers (one
    /// <see cref="SearchResult"/> per bundle choice) carry that token and are cached by the API to be repriced and booked.
    /// </summary>
    public partial class AirIndiaExpressProvider
    {
        internal const string BundlesSearchAgainMessage = "Bundles are not available for this fare. Please search again.";
        internal const string BundlesNotLoadedMessage = "Bundles could not be loaded for this flight. Please try again.";
        internal const string BundleNotAvailableMessage = "The chosen bundle is no longer available. Please search again.";

        private const string FareOffersOperation = "fare offers";

        /// <summary>
        /// The bundle tiers of the chosen search result, with RAW supplier-currency amounts (the API prices them); an empty
        /// list when AIX sells no bundle on it. The interface carries no cancellation token: every call has its own deadline.
        /// </summary>
        public async Task<ApiResponseHandler> GetFareOptions(SearchResult results)
        {
            string sessionId = LogSessionId();
            if (!HasExtrasKeys(results, out var key) || key.Journeys.Any(j => j.HasBundle))
            {
                _logger.LogWarning("AIX fare offers: the result carries no plain AIX fare keys. FlightGuId={FlightGuId} SessionId={SessionId}", results?.FlightGuId, sessionId);
                return new ApiErrorResponse(BundlesSearchAgainMessage);
            }

            var pricing = PricingFor(results.Request, key.Journeys.Count);
            var leftOut = new List<string>();
            var run = await RunOnFlightSessionAsync(FareOffersOperation, results.JSessionId, sessionId,
                session => SellAndReadOffersAsync(session, results, key, pricing, leftOut, sessionId), offers => offers != null).ConfigureAwait(false);
            if (run.Session == null || run.Value == null)
            {
                return new ApiErrorResponse(BundlesNotLoadedMessage);
            }

            var tiers = AirIndiaExpressBundleMapper.Tiers(results, key, run.Value, pricing);
            // The token the bundles were read on (kept or new) goes with each tier, so reprice uses the live one (§4).
            tiers.ForEach(tier => tier.JSessionId = run.Session.Session.Token);
            LogExtras(FareOffersOperation, tiers.Count, leftOut, results.FlightGuId, sessionId);
            return new ApiOkResponse(tiers);
        }

        /// <summary>One attempt on one session: trip/sell, then the bundles of each journey. Null when any step fails.</summary>
        private async Task<List<IReadOnlyList<BundleOffer>>?> SellAndReadOffersAsync(DotRezSession session, SearchResult results, AirIndiaExpressSellKey key,
            PricingContext pricing, List<string> leftOut, string sessionId)
        {
            // A second attempt starts again: what the first one left out is not reported twice.
            leftOut.Clear();
            var sold = await SellAsync(session, results, key, FareOffersOperation, sessionId).ConfigureAwait(false);
            return sold == null ? null : await ReadOffersAsync(sold, pricing, leftOut, sessionId).ConfigureAwait(false);
        }

        /// <summary>
        /// One bundle availability call per journey, in trip order, on the one session (dotREZ keeps the booking in state per
        /// session, so the calls are not run in parallel). Null (logged) when any call fails.
        /// </summary>
        private async Task<List<IReadOnlyList<BundleOffer>>?> ReadOffersAsync(SoldBooking sold, PricingContext pricing, List<string> leftOut, string sessionId)
        {
            var session = sold.Session;
            var offers = new List<IReadOnlyList<BundleOffer>>();
            foreach (var journey in sold.Context.Key.Journeys)
            {
                var request = AirIndiaExpressBundleMapper.AvailabilityRequest(journey.JourneyKey, sold.Context.PassengerKeys, sold.Context.Currency);
                var data = await session.Client.BundleAvailabilityAsync(session.Account.BaseUrl, session.Session, request, sessionId, CancellationToken.None).ConfigureAwait(false);
                if (data == null)
                {
                    _logger.LogWarning("AIX fare offers: bundle availability failed. Journey={Journey} FlightGuId={FlightGuId} SessionId={SessionId}",
                        offers.Count, sold.Context.Cached.FlightGuId, sessionId);
                    return null;
                }

                offers.Add(AirIndiaExpressBundleMapper.Offers(data, journey.JourneyKey, pricing, leftOut));
            }

            return offers;
        }

        /// <summary>
        /// Booking step after trip/sell: sells each chosen bundle on its journey for the seated passengers. A refusal stops
        /// the booking before payment; the balance check then proves AIX charges the bundle price the tier was repriced with.
        /// </summary>
        private async Task<string?> SellBundlesAsync(BookingRun run)
        {
            foreach (var journey in run.Plan.Key.Journeys.Where(j => j.HasBundle))
            {
                var request = new NavitaireSellBundleRequest { BundleCode = journey.BundleCode!, PassengerKeys = run.Keys.ToList(), CurrencyCode = run.Session.Settings.Currency };
                var sale = await run.Session.Client.SellBundleAsync(run.BaseUrl, run.Session.Session, journey.JourneyKey, request, run.SessionId).ConfigureAwait(false);
                if (!sale.Succeeded)
                {
                    _logger.LogWarning("AIX booking: the bundle sale was refused. Bundle={Bundle} Status={Status} Error={Error} SessionId={SessionId}",
                        journey.BundleCode, sale.StatusCode, sale.ErrorCode, run.SessionId);
                    return BundleNotAvailableMessage;
                }
            }

            return null;
        }

        /// <summary>The searched seated passengers; a round trip is a result with two journeys (as search builds it).</summary>
        private static PricingContext PricingFor(SearchRequest request, int journeyCount)
        {
            const int roundTripJourneys = 2;
            return new PricingContext(Math.Max(1, request.AdultCount), Math.Max(0, request.ChildCount), journeyCount == roundTripJourneys);
        }
    }
}
