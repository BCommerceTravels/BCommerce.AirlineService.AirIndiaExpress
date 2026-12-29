using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Providers
{
    public partial class AirIndiaExpressProvider
    {
        internal const string RepriceSearchAgainMessage = "This fare could not be confirmed with Air India Express. Please search again.";
        private const string RepriceOperation = "reprice";

        /// <summary>
        /// Reprice through <c>bookings/quote</c>, one quote per journey (design doc §6), then AIX's free baggage allowance for
        /// the sold journeys (trip/sell + baggageAllowances on the same session). The confirmed fare is returned with
        /// RAW supplier amounts; the reprice handler prices it and flags a price change by comparing totals. Anything that
        /// does not confirm exactly the cached journeys fails closed with "search again". It runs on the fare's kept token
        /// (design doc §4), or on a new login when that token does not serve; the confirmed fare carries the token used.
        /// The interface carries no cancellation token; each call has its own deadline. No booking is opened.
        /// </summary>
        public async Task<ApiResponseHandler> RePrice(SearchResult results)
        {
            string sessionId = LogSessionId();
            if (results?.Request == null || !AirIndiaExpressSellKey.TryParse(results.JourneySellKey, out var key))
            {
                _logger.LogWarning("AIX reprice: the cached result carries no AIX keys. FlightGuId={FlightGuId} SessionId={SessionId}", results?.FlightGuId, sessionId);
                return new ApiErrorResponse(RepriceSearchAgainMessage);
            }

            var journeys = AirIndiaExpressRepriceMapper.QuoteJourneys(results, key, out var reason);
            if (journeys == null)
            {
                return Refused(reason, results, sessionId);
            }

            var run = await RunOnFlightSessionAsync(RepriceOperation, results.JSessionId, sessionId,
                session => ConfirmAsync(session, results, key, journeys, sessionId), attempt => attempt.Repriced != null).ConfigureAwait(false);
            if (run.Session == null)
            {
                return new ApiErrorResponse(RepriceSearchAgainMessage);
            }

            if (run.Value.Repriced is not { } repriced)
            {
                return Refused(run.Value.Reason, results, sessionId);
            }

            // The token the fare was confirmed on (kept or new) is kept with it for the next step (§4).
            repriced.JSessionId = run.Session.Session.Token;
            repriced.JourneySellKey = results.JourneySellKey;
            // The booking pays against exactly this confirmed total (design doc §9); the API keeps this result in the session.
            repriced.TransactionIdentifier = new AirIndiaExpressSellKey
            {
                Journeys = key.Journeys,
                Total = repriced.Price.SupplierPrice,
                Currency = repriced.Price.SupplierCurrency
            }.Format();
            // AIX sells baggage, meals and seats (design doc §8); each extras call decides what is really on sale.
            repriced.IsBaggageIncluded = true;
            repriced.IsMealIncluded = true;
            repriced.IsSeatIncluded = true;
            _logger.LogInformation("AIX reprice confirmed. FlightGuId={FlightGuId} SupplierTotal={SupplierTotal} SupplierCurrency={SupplierCurrency} CachedTotal={CachedTotal} SessionId={SessionId}",
                results.FlightGuId, repriced.Price.SupplierPrice, repriced.Price.SupplierCurrency, results.Price?.SupplierPrice, sessionId);
            return new ApiOkResponse(repriced);
        }

        /// <summary>
        /// One attempt on one session: clear a kept token's earlier journeys, quote, build the fare, add a tier's bundles and
        /// read the baggage allowance (its trip/sell needs the cleared draft). The fare, or the reason it was not confirmed.
        /// </summary>
        private async Task<RepriceAttempt> ConfirmAsync(DotRezSession session, SearchResult results, AirIndiaExpressSellKey key, List<QuoteJourney> journeys,
            string sessionId)
        {
            if (!await ReadyToSellAsync(session, sessionId).ConfigureAwait(false))
            {
                return RepriceAttempt.Failed("the kept AIX token's earlier journeys could not be cleared");
            }

            var context = RepriceContextFor(results.Request, session.Settings, journeys.Count);
            var quoted = await QuoteJourneysAsync(session, journeys, results, context, sessionId).ConfigureAwait(false);
            if (quoted.Journeys == null)
            {
                return RepriceAttempt.Failed(quoted.Reason);
            }

            var repriced = AirIndiaExpressRepriceMapper.Build(quoted.Journeys, results, context);
            if (repriced == null)
            {
                return RepriceAttempt.Failed("the quoted journeys could not be built into a result");
            }

            // A FareOffers tier: the quote prices the fare only, so the tier's bundles are added as it offered them (§12).
            if (key.Journeys.Any(j => j.HasBundle))
            {
                if (!AirIndiaExpressBundleMapper.TryAddBundles(repriced, key, context.Pricing, out var bundleReason))
                {
                    return RepriceAttempt.Failed(bundleReason);
                }

                AirIndiaExpressBundleMapper.CopyLabels(results, repriced);
            }

            await AddBaggageAllowanceAsync(session, key, repriced, sessionId).ConfigureAwait(false);
            return new RepriceAttempt(repriced, string.Empty);
        }

        /// <summary>The confirmed fare of one attempt, or null and the reason it was not confirmed.</summary>
        private sealed record RepriceAttempt(SearchResult? Repriced, string Reason)
        {
            internal static RepriceAttempt Failed(string reason) => new(null, reason);
        }

        /// <summary>The search's passengers and currency; a round trip is a result with two journeys (as search builds it).</summary>
        private RepriceContext RepriceContextFor(SearchRequest request, AirIndiaExpressSearchSettings settings, int journeyCount)
        {
            var pricing = PricingFor(request, journeyCount);
            var mappingContext = new SearchMappingContext(request, settings, settings.Currency, providerSessionData?.AgentCurrency, ResolveAirport);
            return new RepriceContext(mappingContext, pricing, Math.Max(0, request.InfantCount));
        }

        /// <summary>One quote per journey, in trip order; stops at the first journey the quote does not confirm.</summary>
        private async Task<(List<QuotedJourney>? Journeys, string Reason)> QuoteJourneysAsync(DotRezSession session, List<QuoteJourney> journeys, SearchResult cached,
            RepriceContext context, string sessionId)
        {
            var passengers = AirIndiaExpressSearchRequestMapper.PassengerTypes(context.Mapping.Request);
            var quoted = new List<QuotedJourney>();
            for (int index = 0; index < journeys.Count; index++)
            {
                var request = AirIndiaExpressInfantQuote.BuildRequest(journeys[index], context.Infants, passengers, session.Settings);
                var answer = await session.Client.QuoteAsync(session.Account.BaseUrl, session.Session, request, AirIndiaExpressClient.RepriceQuoteOperation, sessionId,
                    CancellationToken.None).ConfigureAwait(false);
                var journey = AirIndiaExpressRepriceMapper.ReadJourney(answer, index, journeys[index], cached.Flights[index].Length, context, out var reason);
                if (journey == null)
                {
                    return (null, $"journey {index}: {reason}");
                }

                quoted.Add(journey);
            }

            return (quoted, string.Empty);
        }

        private ApiErrorResponse Refused(string reason, SearchResult results, string sessionId)
        {
            _logger.LogWarning("AIX reprice refused. Reason={Reason} FlightGuId={FlightGuId} SessionId={SessionId}", reason, results.FlightGuId, sessionId);
            return new ApiErrorResponse(RepriceSearchAgainMessage);
        }
    }
}
