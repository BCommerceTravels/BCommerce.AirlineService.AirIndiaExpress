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
        /// does not confirm exactly the cached journeys fails closed with "search again".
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

            var session = await OpenSessionAsync(RepriceOperation, sessionId, CancellationToken.None).ConfigureAwait(false);
            if (session == null)
            {
                return new ApiErrorResponse(RepriceSearchAgainMessage);
            }

            var context = RepriceContextFor(results.Request, session.Settings, journeys.Count);
            var quoted = await QuoteJourneysAsync(session, journeys, results, context, sessionId).ConfigureAwait(false);
            if (quoted.Journeys == null)
            {
                return Refused(quoted.Reason, results, sessionId);
            }

            var repriced = AirIndiaExpressRepriceMapper.Build(quoted.Journeys, results, context);
            if (repriced == null)
            {
                return Refused("the quoted journeys could not be built into a result", results, sessionId);
            }

            // A FareOffers tier: the quote prices the fare only, so the tier's bundles are added as it offered them (§12).
            if (key.Journeys.Any(j => j.HasBundle))
            {
                if (!AirIndiaExpressBundleMapper.TryAddBundles(repriced, key, context.Pricing, out var bundleReason))
                {
                    return Refused(bundleReason, results, sessionId);
                }

                AirIndiaExpressBundleMapper.CopyLabels(results, repriced);
            }

            await AddBaggageAllowanceAsync(session, key, repriced, sessionId).ConfigureAwait(false);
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
