using System.Globalization;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using FareRule = BCommerce.Shared.FareRule;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>What the result mapper needs besides the priced journeys.</summary>
    internal sealed record SearchMappingContext(
        SearchRequest Request,
        AirIndiaExpressSearchSettings Settings,
        string SupplierCurrency,
        string? AgentCurrency,
        Func<string?, Airport> ResolveAirport);

    /// <summary>The priced journeys of each direction (0 outbound, 1 return), and the journeys left out and why.</summary>
    internal sealed record TripPricing(IReadOnlyList<IReadOnlyList<PricedJourney>> Trips, List<string> Skipped);

    /// <summary>
    /// Maps a dotREZ availability answer to platform <see cref="SearchResult"/>s (design doc §5), mirroring CoreFares:
    /// RAW supplier-currency amounts with the <c>Sup*</c> stamps set (the central pricer converts them once), one flight
    /// group per direction, the dotREZ keys in <c>JourneySellKey</c>, and one fare per flight.
    /// </summary>
    internal static class AirIndiaExpressSearchResultMapper
    {
        internal const string PublishedFareType = "PUB";
        internal const string EconomyCabin = "Economy";
        private const string NoAllowance = "0";
        private const string FareTypeSeparator = "-";

        /// <summary>Prices every journey of the first <paramref name="tripCount"/> trips.</summary>
        internal static TripPricing PriceTrips(NavitaireAvailabilityData data, int tripCount, PricingContext context, bool directOnly)
        {
            var skipped = new List<string>();
            var faresAvailable = (IReadOnlyDictionary<string, NavitaireFareAvailability>?)data.FaresAvailable
                ?? new Dictionary<string, NavitaireFareAvailability>();
            // dotREZ answers one result per direction (samples 1.2.2 and the corporate round trip), each with its trip.
            var answerTrips = (data.Results ?? new List<NavitaireAvailabilityResult>())
                .Where(r => r?.Trips != null)
                .SelectMany(r => r.Trips!)
                .ToList();

            var trips = new List<IReadOnlyList<PricedJourney>>();
            for (int t = 0; t < tripCount; t++)
            {
                var journeys = t < answerTrips.Count ? JourneysOf(answerTrips[t]) : new List<NavitaireJourney>();
                var priced = new List<PricedJourney>();
                foreach (var journey in journeys)
                {
                    if (directOnly && (journey.Segments?.Count ?? 0) > 1)
                    {
                        skipped.Add($"trip {t}: a connection, and the search asked for direct flights only");
                        continue;
                    }

                    var pricedJourney = AirIndiaExpressJourneyPricer.Price(t, journey, faresAvailable, context, skipped);
                    if (pricedJourney != null)
                    {
                        priced.Add(pricedJourney);
                    }
                }

                trips.Add(priced);
            }

            return new TripPricing(trips, skipped);
        }

        /// <summary>
        /// One result per journey (one-way) or per outbound × return pair (round trip, as OneAPI). <paramref name="infants"/>
        /// holds each direction's infant price (null entries when no infant was searched).
        /// </summary>
        internal static List<SearchResult> BuildResults(IReadOnlyList<IReadOnlyList<PricedJourney>> trips, IReadOnlyList<PricedPassengers?> infants, SearchMappingContext context)
        {
            var results = new List<SearchResult>();
            if (trips.Count == 0 || trips.Any(t => t.Count == 0))
            {
                return results;
            }

            foreach (var combination in Combinations(trips))
            {
                results.Add(BuildResult(combination, infants, context, results.Count + 1));
            }

            return results;
        }

        private static IEnumerable<IReadOnlyList<PricedJourney>> Combinations(IReadOnlyList<IReadOnlyList<PricedJourney>> trips)
        {
            IEnumerable<IReadOnlyList<PricedJourney>> combinations = trips[0].Select(j => (IReadOnlyList<PricedJourney>)new[] { j });
            for (int t = 1; t < trips.Count; t++)
            {
                var next = trips[t];
                combinations = combinations.SelectMany(chosen => next.Select(j => (IReadOnlyList<PricedJourney>)chosen.Append(j).ToArray()));
            }

            return combinations;
        }

        private static SearchResult BuildResult(IReadOnlyList<PricedJourney> journeys, IReadOnlyList<PricedPassengers?> infants, SearchMappingContext context, int number)
        {
            var breakdown = BuildFareBreakdown(journeys, infants);
            double baseFare = breakdown.Sum(f => f.SupBaseFare);
            double totalFare = breakdown.Sum(f => f.SupplierFare);
            double tax = totalFare - baseFare;

            // FareInfoKey numbers the segments 1.. over the whole result, as CoreFares does.
            int position = 0;
            var flights = new FlightInfo[journeys.Count][];
            for (int group = 0; group < journeys.Count; group++)
            {
                flights[group] = BuildGroup(journeys[group], group, context.ResolveAirport, ref position);
            }

            return new SearchResult
            {
                Request = context.Request,
                FlightGuId = Guid.NewGuid().ToString(),
                ResultBookingSource = AirIndiaExpressConstants.Source,
                SourceName = AirIndiaExpressConstants.Source.ToString(),
                JourneySellKey = SellKey(journeys).Format(),
                SolutionId = number.ToString(CultureInfo.InvariantCulture),
                Flights = flights,
                Airline = AirIndiaExpressConstants.CarrierCode,
                ValidatingAirline = AirIndiaExpressConstants.CarrierCode,
                IsLCC = true,
                // Search carries no refund rule (fare rules come later), so the fare is not presented as refundable.
                NonRefundable = true,
                EticketEligible = true,
                FareType = string.Join(FareTypeSeparator, journeys.Select(j => AirIndiaExpressProductClasses.Name(j.SegmentFares[0].ProductClass))),
                FareRules = new List<FareRule>(),
                FareBreakdown = breakdown.ToArray(),
                BaseFare = baseFare,
                Tax = tax,
                TotalFare = totalFare,
                Currency = context.AgentCurrency,
                BaggageIncludedInFare = BaggageList(journeys, context.Settings.BaggageByProductClass),
                Price = new PriceAccounts
                {
                    AccPriceType = PriceType.PublishedFare,
                    // RAW supplier-currency amounts; the central pricer sets the real rate and converts.
                    RateOfExchange = 1m,
                    Currency = context.AgentCurrency,
                    SupplierCurrency = context.SupplierCurrency,
                    SupplierPrice = (decimal)totalFare,
                    BaseFare = (decimal)baseFare,
                    Tax = (decimal)tax,
                    PublishedFare = (decimal)baseFare,
                    SupBaseFare = (decimal)baseFare,
                    SupBaseTax = (decimal)tax,
                    TaxBreakups = new List<TaxBreakup>()
                }
            };
        }

        /// <summary>One row per passenger type, summed over the journeys; infants per direction.</summary>
        internal static List<Fare> BuildFareBreakdown(IReadOnlyList<PricedJourney> journeys, IReadOnlyList<PricedPassengers?> infants)
        {
            var shares = journeys.SelectMany(j => j.Passengers)
                .Concat(infants.Take(journeys.Count).Where(i => i != null).Select(i => i!));

            return shares
                .GroupBy(share => share.Type)
                .OrderBy(group => group.Key)
                .Select(group => Row(group.Key, group.First().Count, group.Sum(s => s.BaseTotal), group.Sum(s => s.TaxTotal)))
                .ToList();
        }

        private static Fare Row(PassengerType type, int count, decimal baseTotal, decimal taxTotal) => new()
        {
            PassengerType = type,
            PassengerCount = count,
            BaseFare = (double)baseTotal,
            TotalFare = (double)(baseTotal + taxTotal),
            SupplierFare = (double)(baseTotal + taxTotal),
            SupplierTax = (double)taxTotal,
            SupBaseFare = (double)baseTotal,
            SupBaseTax = (double)taxTotal,
            FareType = PublishedFareType
        };

        private static FlightInfo[] BuildGroup(PricedJourney journey, int group, Func<string?, Airport> resolveAirport, ref int position)
        {
            var flights = new FlightInfo[journey.Segments.Count];
            for (int i = 0; i < flights.Length; i++)
            {
                position++;
                flights[i] = BuildFlight(journey.Segments[i], journey.SegmentFares[i], group, i, position, resolveAirport);
                flights[i].Stops = flights.Length - 1;
                flights[i].StopOver = i < flights.Length - 1;
            }

            return flights;
        }

        private static FlightInfo BuildFlight(NavitaireSegment segment, NavitaireFare fare, int group, int index, int position, Func<string?, Airport> resolveAirport)
        {
            var legs = segment.Legs?.Where(l => l != null).ToList() ?? new List<NavitaireLeg>();
            var firstLeg = legs.FirstOrDefault()?.LegInfo;
            var lastLeg = legs.LastOrDefault()?.LegInfo;
            string carrier = AirIndiaExpressSearchRequestMapper.Code(segment.Identifier?.CarrierCode) is { Length: > 0 } code ? code : AirIndiaExpressConstants.CarrierCode;
            var duration = Duration(firstLeg?.DepartureTimeUtc, lastLeg?.ArrivalTimeUtc);

            return new FlightInfo
            {
                Group = group,
                SegmentId = index,
                FareInfoKey = position.ToString(CultureInfo.InvariantCulture),
                Airline = carrier,
                OperatingCarrier = AirIndiaExpressSearchRequestMapper.Code(firstLeg?.OperatingCarrier) is { Length: > 0 } operating ? operating : carrier,
                FlightNumber = (segment.Identifier?.Identifier ?? string.Empty).Trim(),
                Origin = resolveAirport(segment.Designator?.Origin),
                Destination = resolveAirport(segment.Designator?.Destination),
                DepartureTime = segment.Designator?.Departure ?? default,
                ArrivalTime = segment.Designator?.Arrival ?? default,
                Duration = duration,
                AccumulatedDuration = duration,
                BookingClass = fare.ClassOfService ?? string.Empty,
                CabinClass = EconomyCabin,
                SegmentFareType = AirIndiaExpressProductClasses.Name(fare.ProductClass),
                DepTerminal = firstLeg?.DepartureTerminal ?? string.Empty,
                ArrTerminal = lastLeg?.ArrivalTerminal ?? string.Empty,
                Craft = (firstLeg?.EquipmentType ?? string.Empty).Trim(),
                // Search states only the fare (product class); a FareOffers bundle replaces this line with its contents.
                Inclusions = FlightInclusionsLine.Build(new FlightInclusionsParts { Fare = AirIndiaExpressProductClasses.Name(fare.ProductClass) }),
                ETicketEligible = true,
                FlightStatus = FlightStatus.Confirmed
            };
        }

        /// <summary>Flying time from the legs' UTC times; zero when dotREZ did not send them.</summary>
        internal static TimeSpan Duration(DateTimeOffset? departureUtc, DateTimeOffset? arrivalUtc) =>
            departureUtc is { } departure && arrivalUtc is { } arrival && arrival > departure ? arrival - departure : TimeSpan.Zero;

        /// <summary>
        /// The check-in allowance of each segment, as the API's BuildBaggageCodes reads it for an LCC: journeys split by "|",
        /// the segments of one journey by "," ("0" when the product class has no configured allowance: shown "As Per Airline
        /// Policy"). Reprice replaces it with AIX's confirmed allowance (baggageAllowances).
        /// </summary>
        internal static string BaggageList(IReadOnlyList<PricedJourney> journeys, IReadOnlyDictionary<string, string> allowances) =>
            string.Join(AirIndiaExpressBaggageAllowanceMapper.JourneySeparator, journeys.Select(j => string.Join(AirIndiaExpressBaggageAllowanceMapper.SegmentSeparator,
                j.SegmentFares.Select(f => allowances.TryGetValue((f.ProductClass ?? string.Empty).Trim(), out var allowance) ? allowance : NoAllowance))));

        private static AirIndiaExpressSellKey SellKey(IReadOnlyList<PricedJourney> journeys) => new()
        {
            Journeys = journeys.Select(j => new AirIndiaExpressJourneySellKey
            {
                JourneyKey = j.JourneyKey,
                FareAvailabilityKey = j.FareAvailabilityKey,
                ProductClass = AirIndiaExpressProductClasses.CodeOf(j.SegmentFares[0].ProductClass)
            }).ToList()
        };

        /// <summary>Every journey of a trip, over all its markets (nearby airports give more than one).</summary>
        private static List<NavitaireJourney> JourneysOf(NavitaireTrip trip) =>
            trip.JourneysAvailableByMarket?.Values.Where(list => list != null).SelectMany(list => list!).Where(j => j != null).ToList()
            ?? new List<NavitaireJourney>();
    }
}
