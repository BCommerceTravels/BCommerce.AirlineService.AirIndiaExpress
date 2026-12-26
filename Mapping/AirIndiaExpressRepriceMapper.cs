using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>What a reprice is checked and built against: the search's mapping context, its passengers and infants.</summary>
    internal sealed record RepriceContext(SearchMappingContext Mapping, PricingContext Pricing, int Infants);

    /// <summary>One journey as the quote confirmed it, and its infants' price (null when no infant travels).</summary>
    internal sealed record QuotedJourney(PricedJourney Journey, PricedPassengers? Infants);

    /// <summary>
    /// Reprice through <c>bookings/quote</c> (design doc §6): one quote per journey of the cached result, each read with the
    /// search's charge rules and checked against the quote's own total, then built into a result of exactly the search's
    /// shape. Anything that does not confirm exactly the journey asked for fails closed.
    /// </summary>
    internal static class AirIndiaExpressRepriceMapper
    {
        /// <summary>
        /// The journeys to quote: the sell key's dotREZ keys with the first flight of the matching cached flight group.
        /// Null when the key and the result do not describe the same journeys.
        /// </summary>
        internal static List<QuoteJourney>? QuoteJourneys(SearchResult cached, AirIndiaExpressSellKey key, out string reason)
        {
            var groups = cached.Flights;
            if (groups == null || groups.Length != key.Journeys.Count)
            {
                reason = $"the sell key has {key.Journeys.Count} journeys, the result {groups?.Length ?? 0} flight groups";
                return null;
            }

            var journeys = new List<QuoteJourney>();
            for (int index = 0; index < groups.Length; index++)
            {
                var first = groups[index]?.FirstOrDefault(f => f != null);
                if (first == null)
                {
                    reason = $"flight group {index} is empty";
                    return null;
                }

                var flight = new QuoteFlight(first.FlightNumber, first.Airline, first.Origin?.AirportCode, first.Destination?.AirportCode, first.DepartureTime);
                journeys.Add(new QuoteJourney(key.Journeys[index].JourneyKey, key.Journeys[index].FareAvailabilityKey, flight));
            }

            reason = string.Empty;
            return journeys;
        }

        /// <summary>The quoted journey priced per passenger type, or null with the reason it cannot be trusted.</summary>
        internal static QuotedJourney? ReadJourney(NavitaireQuoteData? quote, int tripIndex, QuoteJourney requested, int segmentCount, RepriceContext context, out string reason)
        {
            var journey = EchoedJourney(quote, requested.JourneyKey, segmentCount, out reason);
            if (journey == null)
            {
                return null;
            }

            var segmentFares = journey.Segments!.Select(s => s.Fares?.FirstOrDefault(f => f != null)).ToList();
            if (segmentFares.Any(f => f == null))
            {
                reason = "a segment has no fare";
                return null;
            }

            var fares = segmentFares.Select(f => f!).ToList();
            reason = AirIndiaExpressJourneyPricer.Ineligible(fares, context.Pricing) ?? OtherCurrency(fares, context.Mapping.Settings.Currency) ?? string.Empty;
            if (reason.Length > 0)
            {
                return null;
            }

            var passengers = PricePassengers(fares, context.Pricing, out reason);
            if (passengers == null)
            {
                return null;
            }

            PricedPassengers? infants = null;
            if (context.Infants > 0 && (infants = AirIndiaExpressInfantQuote.Read(quote, context.Infants)) == null)
            {
                reason = $"the quote does not price {context.Infants} infants";
                return null;
            }

            reason = Unbalanced(quote!.Breakdown?.TotalAmount, passengers.Sum(p => p.Total) + (infants?.Total ?? 0m)) ?? string.Empty;
            return reason.Length > 0
                ? null
                : new QuotedJourney(new PricedJourney(tripIndex, journey, journey.Segments!, requested.FareAvailabilityKey, fares, passengers), infants);
        }

        /// <summary>
        /// The repriced result: the quoted journeys built by the search mapper (RAW supplier amounts), with the cached
        /// result's identity kept so the Airline API replaces the cached fare in place.
        /// </summary>
        internal static SearchResult? Build(IReadOnlyList<QuotedJourney> quoted, SearchResult cached, RepriceContext context)
        {
            var trips = quoted.Select(q => (IReadOnlyList<PricedJourney>)new[] { q.Journey }).ToList();
            var repriced = AirIndiaExpressSearchResultMapper.BuildResults(trips, quoted.Select(q => q.Infants).ToList(), context.Mapping).SingleOrDefault();
            if (repriced == null)
            {
                return null;
            }

            repriced.Request = cached.Request;
            repriced.FlightGuId = cached.FlightGuId;
            repriced.SessionId = cached.SessionId;
            repriced.ResultId = cached.ResultId;
            repriced.JSessionId = cached.JSessionId;
            repriced.UniqueNumber = cached.UniqueNumber;
            repriced.SolutionId = cached.SolutionId;
            return repriced;
        }

        /// <summary>The only journey of the answer, when it is the one asked for with the expected number of segments.</summary>
        private static NavitaireJourney? EchoedJourney(NavitaireQuoteData? quote, string journeyKey, int segmentCount, out string reason)
        {
            var journeys = quote?.Journeys?.Where(j => j != null).ToList();
            if (journeys is not { Count: 1 } || !string.Equals(journeys[0].JourneyKey, journeyKey, StringComparison.Ordinal))
            {
                reason = $"the quote did not answer exactly the journey asked for ({journeys?.Count ?? 0} journeys)";
                return null;
            }

            var segments = journeys[0].Segments?.Where(s => s != null).ToList();
            if (segments == null || segments.Count != segmentCount || segments.Count != journeys[0].Segments!.Count)
            {
                reason = $"the quote has {segments?.Count ?? 0} segments, the result {segmentCount}";
                return null;
            }

            reason = string.Empty;
            return journeys[0];
        }

        /// <summary>
        /// Totals per seated passenger type over the segment fares. The quote's amounts are per passenger (it sends no
        /// fareAmount or multiplier), so the count comes from the search; the breakdown total check stands in for fareAmount.
        /// </summary>
        private static List<PricedPassengers>? PricePassengers(IReadOnlyList<NavitaireFare> fares, PricingContext context, out string reason)
        {
            var rows = new List<PricedPassengers>();
            foreach (var (type, code, count) in AirIndiaExpressJourneyPricer.SeatedTypes(context))
            {
                decimal baseTotal = 0, taxTotal = 0;
                foreach (var fare in fares)
                {
                    var paxFare = fare.PassengerFares?.FirstOrDefault(p => string.Equals(p?.PassengerType, code, StringComparison.OrdinalIgnoreCase));
                    if (paxFare?.ServiceCharges is not { Count: > 0 })
                    {
                        reason = $"{code}: no fare for this passenger type";
                        return null;
                    }

                    var (perBase, perTax) = AirIndiaExpressJourneyPricer.SplitCharges(paxFare.ServiceCharges);
                    if (perBase <= 0)
                    {
                        reason = $"{code}: no base fare";
                        return null;
                    }

                    baseTotal += perBase * count;
                    taxTotal += perTax * count;
                }

                rows.Add(new PricedPassengers(type, count, baseTotal, taxTotal));
            }

            reason = string.Empty;
            return rows;
        }

        /// <summary>A reason when a charge is in another currency than the one quoted; null when all agree.</summary>
        private static string? OtherCurrency(IEnumerable<NavitaireFare> fares, string currency)
        {
            var other = fares.SelectMany(f => f.PassengerFares ?? new List<NavitairePassengerFare>())
                .SelectMany(p => p?.ServiceCharges ?? new List<NavitaireServiceCharge>())
                .Select(c => c?.CurrencyCode?.Trim())
                .FirstOrDefault(code => !string.IsNullOrEmpty(code) && !string.Equals(code, currency, StringComparison.OrdinalIgnoreCase));
            return other == null ? null : $"a charge is in {other}, the quote in {currency}";
        }

        /// <summary>A reason when the priced amounts do not add up to the quote's own total; null when they do.</summary>
        private static string? Unbalanced(decimal? quoteTotal, decimal priced)
        {
            if (quoteTotal is not { } total)
            {
                return "the quote has no total";
            }

            return Math.Abs(total - priced) > AirIndiaExpressJourneyPricer.Tolerance
                ? $"the priced amounts ({priced}) do not add up to the quote total ({total})"
                : null;
        }
    }
}
