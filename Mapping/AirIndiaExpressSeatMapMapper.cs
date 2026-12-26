using System.Globalization;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>What one segment's seats are mapped for: the cached flight, the sold passengers and whether exit rows are closed.</summary>
    internal sealed record SeatMapContext(FlightInfo Flight, IReadOnlyList<string> PassengerKeys, bool ExitRowsClosed, string Currency);

    /// <summary>
    /// One segment of a dotREZ journey seat map into the platform's <see cref="SegmentSeats"/> (design doc §8). A seat is
    /// "Open" only when AIX sells it now and every passenger pays the same fee; any other seat is shown "Occupied".
    /// </summary>
    internal static class AirIndiaExpressSeatMapMapper
    {
        internal const string OpenSeat = "Open";
        internal const string OccupiedSeat = "Occupied";
        internal const string ExitRowProperty = "EXITROW";

        /// <summary>dotREZ unit type of a seat.</summary>
        private const int SeatUnitType = 1;

        /// <summary>dotREZ availability of a seat on sale.</summary>
        private const int OpenAvailability = 5;

        private const string WindowProperty = "WINDOW";
        private const string AisleProperty = "AISLE";
        private const string WindowSeat = "Window";
        private const string AisleSeat = "Aisle";
        private const string MiddleSeat = "Middle";

        /// <summary>The seat map entry of the flight's own stations, or null.</summary>
        internal static NavitaireSeatMapEntry? EntryFor(IEnumerable<NavitaireSeatMapEntry?>? entries, FlightInfo flight) =>
            entries?.FirstOrDefault(e => e?.SeatMap != null
                && string.Equals(e.SeatMap.DepartureStation?.Trim(), flight.Origin?.AirportCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.SeatMap.ArrivalStation?.Trim(), flight.Destination?.AirportCode, StringComparison.OrdinalIgnoreCase));

        internal static SegmentSeats Map(NavitaireSeatMapEntry entry, SeatMapContext context)
        {
            var seats = new List<SeatInfoDetails>();
            foreach (var deck in (entry.SeatMap?.Decks?.Values ?? Enumerable.Empty<NavitaireDeck?>()).Where(d => d != null))
            {
                foreach (var compartment in (deck!.Compartments?.Values ?? Enumerable.Empty<NavitaireCompartment?>()).Where(c => c != null))
                {
                    seats.AddRange((compartment!.Units ?? new List<NavitaireSeatUnit?>())
                        .Where(u => u is { Type: SeatUnitType } && !string.IsNullOrWhiteSpace(u.Designator))
                        .Select(u => Seat(u!, compartment.Designator, deck.Number, entry.Fees, context)));
                }
            }

            seats = seats.GroupBy(s => s.SeatNo, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .OrderBy(s => s.RowNo).ThenBy(s => s.Column, StringComparer.Ordinal).ToList();
            return new SegmentSeats
            {
                SegmntID = context.Flight.FareInfoKey,
                Origin = context.Flight.Origin?.AirportCode,
                Destination = context.Flight.Destination?.AirportCode,
                STD = context.Flight.DepartureTime,
                STA = context.Flight.ArrivalTime,
                FlightNo = context.Flight.FlightNumber,
                AircraftName = entry.SeatMap?.Name ?? string.Empty,
                NoOfSeatsAvailable = seats.Count(s => s.Available).ToString(CultureInfo.InvariantCulture),
                TotalSeats = seats.Count.ToString(CultureInfo.InvariantCulture),
                SeatInfoDetails = seats
            };
        }

        private static SeatInfoDetails Seat(NavitaireSeatUnit unit, string? compartment, int deck, Dictionary<string, NavitaireSeatPassengerFees?>? fees, SeatMapContext context)
        {
            string designator = unit.Designator!.Trim().ToUpperInvariant();
            var (row, column) = SplitDesignator(designator);
            var properties = (unit.Properties ?? new List<NavitaireUnitProperty?>())
                .Where(p => !string.IsNullOrWhiteSpace(p?.Code))
                .Select(p => new SeatProperty { PropName = p!.Code!.Trim().ToUpperInvariant(), PropValue = p.Value ?? string.Empty })
                .ToList();
            var price = Price(fees, unit.Group, context.PassengerKeys);
            bool open = unit.Availability == OpenAvailability && unit.Assignable && price != null
                && !(context.ExitRowsClosed && IsSet(properties, ExitRowProperty));

            return new SeatInfoDetails
            {
                RowNo = row,
                Column = column,
                SeatNo = designator,
                Code = designator,
                Description = designator,
                SeatType = SeatType(properties),
                Compartment = compartment ?? string.Empty,
                Deck = deck.ToString(CultureInfo.InvariantCulture),
                SeatPriceGroup = unit.Group.ToString(CultureInfo.InvariantCulture),
                AvailablityType = open ? OpenSeat : OccupiedSeat,
                Available = open,
                // AIX's seat fee already holds its GST (SEAT + CGST + SGST), so it is all Price; the API prices Price only.
                Price = open ? price!.Value : 0,
                TAX = 0,
                CurrencyCode = context.Currency,
                SeatProperty = properties
            };
        }

        /// <summary>
        /// The fee group's total (all charges, the §5 rules) when every passenger pays the same; null when a passenger has
        /// no fee for the group or the fees differ.
        /// </summary>
        internal static decimal? Price(Dictionary<string, NavitaireSeatPassengerFees?>? fees, int group, IReadOnlyList<string> passengerKeys)
        {
            string groupKey = group.ToString(CultureInfo.InvariantCulture);
            var prices = new List<decimal>();
            foreach (var passengerKey in passengerKeys)
            {
                if (fees == null || !fees.TryGetValue(passengerKey, out var passenger) || passenger?.Groups == null
                    || !passenger.Groups.TryGetValue(groupKey, out var feeGroup) || feeGroup?.Fees is not { Count: > 0 } groupFees)
                {
                    return null;
                }

                var (baseFare, tax) = AirIndiaExpressJourneyPricer.SplitCharges(groupFees.Where(f => f != null).SelectMany(f => f!.ServiceCharges ?? new List<NavitaireServiceCharge?>()));
                prices.Add(baseFare + tax);
            }

            return prices.Count > 0 && prices.Distinct().Count() == 1 && prices[0] >= 0 ? prices[0] : null;
        }

        /// <summary>"12A" → (12, "A"); a designator without a leading row number gives row 0.</summary>
        internal static (int Row, string Column) SplitDesignator(string designator)
        {
            int digits = 0;
            while (digits < designator.Length && char.IsAsciiDigit(designator[digits]))
            {
                digits++;
            }

            int row = int.TryParse(designator[..digits], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            return (row, designator[digits..]);
        }

        private static string SeatType(List<SeatProperty> properties)
        {
            if (IsSet(properties, WindowProperty))
            {
                return WindowSeat;
            }

            return IsSet(properties, AisleProperty) ? AisleSeat : MiddleSeat;
        }

        /// <summary>The seat units of a seat map entry, every deck and compartment.</summary>
        internal static IEnumerable<NavitaireSeatUnit> SeatUnits(NavitaireSeatMapEntry entry) =>
            (entry.SeatMap?.Decks?.Values ?? Enumerable.Empty<NavitaireDeck?>()).Where(d => d != null)
                .SelectMany(d => (d!.Compartments?.Values ?? Enumerable.Empty<NavitaireCompartment?>()).Where(c => c != null))
                .SelectMany(c => c!.Units ?? new List<NavitaireSeatUnit?>())
                .Where(u => u is { Type: SeatUnitType } && !string.IsNullOrWhiteSpace(u.Designator))
                .Select(u => u!);

        /// <summary>On sale now: open and assignable.</summary>
        internal static bool IsOnSale(NavitaireSeatUnit unit) => unit.Availability == OpenAvailability && unit.Assignable;

        internal static bool IsExitRow(NavitaireSeatUnit unit) =>
            (unit.Properties ?? new List<NavitaireUnitProperty?>()).Any(p => string.Equals(p?.Code?.Trim(), ExitRowProperty, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(p!.Value?.Trim(), bool.FalseString, StringComparison.OrdinalIgnoreCase));

        private static bool IsSet(List<SeatProperty> properties, string code) =>
            properties.Any(p => p.PropName == code && !string.Equals(p.PropValue, bool.FalseString, StringComparison.OrdinalIgnoreCase));
    }
}
