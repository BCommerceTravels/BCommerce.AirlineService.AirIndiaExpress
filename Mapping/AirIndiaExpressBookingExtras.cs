using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>One SSR to sell: for whom, which, with this session's key, at AIX's price now (with GST).</summary>
    internal sealed record SsrSale(string PassengerKey, string Code, string SsrKey, decimal Price);

    /// <summary>One seat to assign: for whom, on which journey, with this session's unit key, at AIX's fee now.</summary>
    internal sealed record SeatSale(string PassengerKey, string JourneyKey, string Designator, string UnitKey, decimal Price);

    /// <summary>
    /// Matches each passenger's chosen extras to what AIX sells in the booking session (design doc §9 step 6). Keys from
    /// the passenger page are never used: every item is looked up again by code or seat number. Anything no longer on sale
    /// refuses the booking before payment.
    /// </summary>
    internal static class AirIndiaExpressBookingExtras
    {
        internal const string ExtraNotOnSale = "A chosen extra is no longer available on this flight. Please choose the extras again.";
        internal const string SeatNotOnSale = "A chosen seat is no longer available. Please choose the seats again.";
        internal const string ExitRowRefused = "Exit-row seats cannot be given to a child or to an adult travelling with an infant.";
        internal const string PaidSpecialRequestRefused =
            "This special request has a charge at Air India Express and cannot be booked online yet. Please remove it or contact support.";

        /// <summary>
        /// Every SSR to sell, in passenger order: the bag per journey (type 3), the meal per leg (type 2) and the special
        /// requests per segment (type 0); null (with the reason) when one is not on sale for that passenger.
        /// </summary>
        internal static List<SsrSale>? Ssrs(NavitaireSsrAvailabilityData? data, BookingPlan plan, IReadOnlyList<string> seatedKeys, out string problem)
        {
            var sales = new List<SsrSale>();
            var segments = plan.Segments;
            for (int p = 0; p < plan.Seated.Count; p++)
            {
                var extras = plan.Seated[p].Extras;
                string passengerKey = seatedKeys[p];
                for (int j = 0; j < extras.BagPerJourney.Count; j++)
                {
                    string? bag = extras.BagPerJourney[j];
                    var journey = data?.JourneySsrs?.FirstOrDefault(x => string.Equals(x?.JourneyKey, plan.Key.Journeys[j].JourneyKey, StringComparison.Ordinal));
                    if (bag != null && !TryAdd(sales, journey?.Ssrs, bag, passengerKey, AirIndiaExpressExtrasMapper.IsBaggage, paid: true))
                    {
                        problem = ExtraNotOnSale;
                        return null;
                    }
                }

                for (int s = 0; s < extras.MealPerSegment.Count; s++)
                {
                    string? meal = extras.MealPerSegment[s];
                    var leg = data?.LegSsrs?.FirstOrDefault(l => l != null && AirIndiaExpressExtrasMapper.SameFlight(segments[s], l.LegDetails));
                    if (meal != null && !TryAdd(sales, leg?.Ssrs, meal, passengerKey, o => o.SsrType == AirIndiaExpressExtrasMapper.MealSsrType, paid: false))
                    {
                        problem = ExtraNotOnSale;
                        return null;
                    }
                }

                problem = AddSpecials(sales, data, segments, extras.SpecialPerSegment, passengerKey);
                if (problem.Length > 0)
                {
                    return null;
                }
            }

            problem = string.Empty;
            return sales;
        }

        /// <summary>
        /// Each segment's special requests, matched to the segment's own SSRs (<c>segmentSsrs</c>, type 0). Only a free one is
        /// sold: the Airline API does not price special requests yet, so a paid one would be paid to AIX from the agency deposit
        /// without being charged to the agent (design doc §9). Empty when all are added, else the reason.
        /// </summary>
        private static string AddSpecials(List<SsrSale> sales, NavitaireSsrAvailabilityData? data, IReadOnlyList<FlightInfo> segments,
            IReadOnlyList<IReadOnlyList<string>> specialPerSegment, string passengerKey)
        {
            for (int s = 0; s < specialPerSegment.Count; s++)
            {
                if (specialPerSegment[s].Count == 0)
                {
                    continue;
                }

                var segment = data?.SegmentSsrs?.FirstOrDefault(x => x != null && AirIndiaExpressExtrasMapper.SameFlight(segments[s], x.SegmentDetails));
                foreach (var code in specialPerSegment[s])
                {
                    if (!TryAdd(sales, segment?.Ssrs, code, passengerKey, o => o.SsrType == AirIndiaExpressExtrasMapper.SpecialSsrType, paid: false))
                    {
                        return ExtraNotOnSale;
                    }

                    if (sales[^1].Price > 0)
                    {
                        sales.RemoveAt(sales.Count - 1);
                        return PaidSpecialRequestRefused;
                    }
                }
            }

            return string.Empty;
        }

        private static bool TryAdd(List<SsrSale> sales, List<NavitaireSsrOffer?>? offers, string code, string passengerKey, Func<NavitaireSsrOffer, bool> kind, bool paid)
        {
            var offer = offers?.FirstOrDefault(o => o != null && string.Equals(o.SsrCode?.Trim(), code, StringComparison.OrdinalIgnoreCase) && kind(o));
            if (offer == null || offer.Available == 0 || offer.PassengersAvailability == null
                || !offer.PassengersAvailability.TryGetValue(passengerKey, out var priced) || priced?.Price is not { } price
                || string.IsNullOrWhiteSpace(priced.SsrKey) || price < 0 || (paid && price == 0))
            {
                return false;
            }

            sales.Add(new SsrSale(passengerKey, offer.SsrCode!.Trim(), priced.SsrKey, price));
            return true;
        }

        /// <summary>
        /// The seat with this designator on this segment's map, for this passenger; null (with the reason) when it is not on
        /// sale, has no fee for the passenger, or is an exit-row seat the passenger may not have (spec 4.9).
        /// </summary>
        internal static SeatSale? Seat(NavitaireSeatMapEntry? entry, string designator, string passengerKey, string journeyKey, bool exitRowClosed, out string problem)
        {
            var unit = entry == null ? null : AirIndiaExpressSeatMapMapper.SeatUnits(entry)
                .FirstOrDefault(u => string.Equals(u.Designator!.Trim(), designator, StringComparison.OrdinalIgnoreCase));
            var price = unit == null ? null : AirIndiaExpressSeatMapMapper.Price(entry!.Fees, unit.Group, new[] { passengerKey });
            if (unit == null || !AirIndiaExpressSeatMapMapper.IsOnSale(unit) || string.IsNullOrWhiteSpace(unit.UnitKey) || price == null)
            {
                problem = SeatNotOnSale;
                return null;
            }

            if (exitRowClosed && AirIndiaExpressSeatMapMapper.IsExitRow(unit))
            {
                problem = ExitRowRefused;
                return null;
            }

            problem = string.Empty;
            return new SeatSale(passengerKey, journeyKey, designator, unit.UnitKey, price.Value);
        }

        /// <summary>True when a seated passenger may not sit in an exit row: a child, or one of the adults carrying an infant.</summary>
        internal static bool ExitRowClosed(BookingPlan plan, int seatedIndex) =>
            plan.Seated[seatedIndex].TypeCode != AirIndiaExpressSearchRequestMapper.AdultType || seatedIndex < plan.Infants.Count;

        /// <summary>The journey index and segment of each chosen seat of one passenger.</summary>
        internal static IEnumerable<(int Journey, FlightInfo Segment, string Designator)> ChosenSeats(BookingPlan plan, int seatedIndex)
        {
            var seats = plan.Seated[seatedIndex].Extras.SeatPerSegment;
            int position = 0;
            for (int j = 0; j < plan.Journeys.Count; j++)
            {
                foreach (var segment in plan.Journeys[j])
                {
                    if (seats[position] is { } designator)
                    {
                        yield return (j, segment, designator);
                    }

                    position++;
                }
            }
        }
    }
}
