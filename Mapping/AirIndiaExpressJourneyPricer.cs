using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>One passenger type's share of a fare: totals for all passengers of that type.</summary>
    internal sealed record PricedPassengers(PassengerType Type, int Count, decimal BaseTotal, decimal TaxTotal)
    {
        internal decimal Total => BaseTotal + TaxTotal;
    }

    /// <summary>A journey with the fare chosen for it.</summary>
    internal sealed record PricedJourney(
        int TripIndex,
        NavitaireJourney Journey,
        IReadOnlyList<NavitaireSegment> Segments,
        string FareAvailabilityKey,
        IReadOnlyList<NavitaireFare> SegmentFares,
        IReadOnlyList<PricedPassengers> Passengers)
    {
        internal decimal Total => Passengers.Sum(p => p.Total);

        internal string JourneyKey => Journey.JourneyKey!;
    }

    /// <summary>What a fare is checked against: the passengers searched and the kind of trip.</summary>
    internal sealed record PricingContext(int Adults, int Children, bool IsRoundTrip)
    {
        internal int SeatedPassengers => Adults + Children;
    }

    /// <summary>
    /// Prices a dotREZ journey exactly (design doc §5): each alternative fare is checked and priced from its service
    /// charges, and the cheapest valid one is kept (one fare per flight). A fare that does not add up is never offered.
    /// </summary>
    internal static class AirIndiaExpressJourneyPricer
    {
        // Navitaire ChargeType values that matter for the price.
        private const int FarePrice = 0;
        private const int Discount = 1;
        private const int IncludedTravelFee = 2;
        private const int IncludedTax = 3;
        private const int PromotionDiscount = 7;
        internal const decimal Tolerance = 0.01m;

        /// <summary>The journey priced with its cheapest valid fare, or null with the reason in <paramref name="skipped"/>.</summary>
        internal static PricedJourney? Price(int tripIndex, NavitaireJourney journey, IReadOnlyDictionary<string, NavitaireFareAvailability> faresAvailable,
            PricingContext context, List<string> skipped)
        {
            var segments = journey.Segments?.Where(s => s != null).ToList();
            if (string.IsNullOrWhiteSpace(journey.JourneyKey) || segments is not { Count: > 0 })
            {
                skipped.Add($"trip {tripIndex}: a journey without key or segments");
                return null;
            }

            PricedJourney? cheapest = null;
            var reasons = new List<string>();
            foreach (var offer in journey.Fares ?? new List<NavitaireJourneyFare>())
            {
                var priced = PriceFare(tripIndex, journey, segments, offer, faresAvailable, context, out var reason);
                if (priced == null)
                {
                    reasons.Add(reason);
                }
                else if (cheapest == null || priced.Total < cheapest.Total)
                {
                    cheapest = priced;
                }
            }

            if (cheapest == null)
            {
                skipped.Add($"{Describe(segments)}: no usable fare ({(reasons.Count > 0 ? string.Join("; ", reasons) : "none offered")})");
            }

            return cheapest;
        }

        private static PricedJourney? PriceFare(int tripIndex, NavitaireJourney journey, List<NavitaireSegment> segments, NavitaireJourneyFare? offer,
            IReadOnlyDictionary<string, NavitaireFareAvailability> faresAvailable, PricingContext context, out string reason)
        {
            if (string.IsNullOrWhiteSpace(offer?.FareAvailabilityKey) || !faresAvailable.TryGetValue(offer.FareAvailabilityKey, out var availability))
            {
                reason = "fare key not in faresAvailable";
                return null;
            }

            if (offer.Details is not { Count: > 0 } || offer.Details.Any(d => d?.AvailableCount is not { } seats || seats < context.SeatedPassengers))
            {
                reason = "not enough seats";
                return null;
            }

            var segmentFares = SegmentFares(availability, segments.Count);
            if (segmentFares == null)
            {
                reason = "no fare per segment";
                return null;
            }

            reason = Ineligible(segmentFares, context) ?? string.Empty;
            if (reason.Length > 0)
            {
                return null;
            }

            var passengers = PricePassengers(availability.Fares!, context, out reason);
            return passengers == null
                ? null
                : new PricedJourney(tripIndex, journey, segments, offer.FareAvailabilityKey, segmentFares, passengers);
        }

        /// <summary>
        /// The fare that applies to each segment: one per segment for a sum of sectors, else the through fare on every
        /// segment. Null when a sum of sectors does not have one fare per segment.
        /// </summary>
        internal static IReadOnlyList<NavitaireFare>? SegmentFares(NavitaireFareAvailability availability, int segmentCount)
        {
            var fares = availability.Fares?.Where(f => f != null).ToList();
            if (fares is not { Count: > 0 })
            {
                return null;
            }

            if (availability.IsSumOfSector)
            {
                return fares.Count == segmentCount ? fares : null;
            }

            return Enumerable.Repeat(fares[0], segmentCount).ToList();
        }

        /// <summary>Spec 4.7 eligibility: Family needs 2+ passengers, Round Trip needs a round trip.</summary>
        internal static string? Ineligible(IReadOnlyList<NavitaireFare> segmentFares, PricingContext context)
        {
            var classes = segmentFares.Select(f => (f.ProductClass ?? string.Empty).Trim().ToUpperInvariant()).ToHashSet();
            if (classes.Contains(AirIndiaExpressProductClasses.Family) && context.SeatedPassengers < AirIndiaExpressProductClasses.FamilyMinimumPassengers)
            {
                return "family fare needs 2 or more passengers";
            }

            return classes.Contains(AirIndiaExpressProductClasses.RoundTrip) && !context.IsRoundTrip
                ? "round trip fare on a one-way search"
                : null;
        }

        /// <summary>Totals per passenger type over every fare of the journey (one, or one per sector).</summary>
        private static List<PricedPassengers>? PricePassengers(List<NavitaireFare> fares, PricingContext context, out string reason)
        {
            var rows = new List<PricedPassengers>();
            foreach (var (type, code, count) in SeatedTypes(context))
            {
                decimal baseTotal = 0, taxTotal = 0;
                foreach (var fare in fares.Where(f => f != null))
                {
                    var paxFare = fare.PassengerFares?.FirstOrDefault(p => string.Equals(p?.PassengerType, code, StringComparison.OrdinalIgnoreCase));
                    if (!TryPricePerPassenger(paxFare, count, out var perBase, out var perTax, out reason))
                    {
                        reason = $"{code}: {reason}";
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

        /// <summary>The seated passenger types priced from the fare: adults always, children when searched.</summary>
        internal static IReadOnlyList<(PassengerType Type, string Code, int Count)> SeatedTypes(PricingContext context)
        {
            var types = new List<(PassengerType Type, string Code, int Count)> { (PassengerType.Adult, AirIndiaExpressSearchRequestMapper.AdultType, context.Adults) };
            if (context.Children > 0)
            {
                types.Add((PassengerType.Child, AirIndiaExpressSearchRequestMapper.ChildType, context.Children));
            }

            return types;
        }

        /// <summary>
        /// One passenger's base and tax: base = fare price − discounts; tax = every other charge except the "included"
        /// ones. They must add up to fareAmount, and the fare must be for exactly the passengers searched.
        /// </summary>
        internal static bool TryPricePerPassenger(NavitairePassengerFare? paxFare, int count, out decimal baseFare, out decimal tax, out string reason)
        {
            baseFare = 0;
            tax = 0;
            if (paxFare?.ServiceCharges is not { Count: > 0 })
            {
                reason = "no fare for this passenger type";
                return false;
            }

            if (paxFare.Multiplier != count)
            {
                reason = $"priced for {paxFare.Multiplier} passengers, {count} searched";
                return false;
            }

            (baseFare, tax) = SplitCharges(paxFare.ServiceCharges);
            if (baseFare <= 0 || Math.Abs(baseFare + tax - paxFare.FareAmount) > Tolerance)
            {
                reason = $"charges ({baseFare + tax}) do not add up to fareAmount ({paxFare.FareAmount})";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        /// <summary>
        /// One passenger's charges split into base (fare price − discounts) and tax (every other charge except the
        /// "included" ones, which are already inside the fare price).
        /// </summary>
        internal static (decimal BaseFare, decimal Tax) SplitCharges(IEnumerable<NavitaireServiceCharge?> charges)
        {
            decimal baseFare = 0, tax = 0;
            foreach (var charge in charges.Where(c => c != null))
            {
                switch (charge!.Type)
                {
                    case FarePrice:
                        baseFare += charge.Amount;
                        break;
                    case Discount or PromotionDiscount:
                        baseFare -= charge.Amount;
                        break;
                    case IncludedTravelFee or IncludedTax:
                        break;
                    default:
                        tax += charge.Amount;
                        break;
                }
            }

            return (baseFare, tax);
        }

        private static string Describe(List<NavitaireSegment> segments) =>
            string.Join("+", segments.Select(s => $"{s.Identifier?.CarrierCode}{s.Identifier?.Identifier}"));
    }
}
