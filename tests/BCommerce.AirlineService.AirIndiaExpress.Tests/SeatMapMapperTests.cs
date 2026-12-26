using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class SeatMapMapperTests
    {
        private static readonly FlightInfo Flight = new()
        {
            FareInfoKey = "1",
            FlightNumber = "314",
            Origin = Airport("DEL"),
            Destination = Airport("BOM"),
            DepartureTime = Outbound.AddHours(5.75),
            ArrivalTime = Outbound.AddHours(8)
        };

        /// <summary>The sample's fee groups: 21 = 381 + 10 + 10, 22 = 334 + 8 + 8, 90 = free.</summary>
        private static readonly Dictionary<int, object[]> SampleGroups = new()
        {
            [21] = SeatFee(381, 10),
            [22] = SeatFee(334, 8),
            [90] = SeatFee(0, 0)
        };

        private static SegmentSeats Map(object[] units, bool exitRowsClosed = false, string[]? passengers = null, Dictionary<string, Dictionary<int, object[]>>? fees = null)
        {
            passengers ??= new[] { Adult1 };
            var entry = ParseSeatMap(SeatMap(SeatMapEntry("DEL", "BOM", units, fees ?? SameFees(passengers, SampleGroups))))[0]!;
            return AirIndiaExpressSeatMapMapper.Map(entry, new SeatMapContext(Flight, passengers, exitRowsClosed, "INR"));
        }

        private static SeatInfoDetails SeatOf(SegmentSeats segment, string seatNo) => Assert.Single(segment.SeatInfoDetails, s => s.SeatNo == seatNo);

        [Fact]
        public void An_open_seat_is_priced_with_its_gst_and_described()
        {
            var segment = Map(new[] { Unit("1A", 21, properties: new[] { "WINDOW", "LEGROOM", "BULKHEAD" }), Unit("3C", 22, properties: new[] { "AISLE" }), Unit("3B", 90) });

            var window = SeatOf(segment, "1A");
            Assert.Equal(("Open", true, 401m, 0m, "INR"), (window.AvailablityType, window.Available, window.Price, window.TAX, window.CurrencyCode));
            Assert.Equal((1, "A", "Window", "21", "Y", "1"), (window.RowNo, window.Column, window.SeatType, window.SeatPriceGroup, window.Compartment, window.Deck));
            Assert.Contains(window.SeatProperty, p => p.PropName == "LEGROOM" && p.PropValue == "True");
            Assert.Equal(("Aisle", 350m), (SeatOf(segment, "3C").SeatType, SeatOf(segment, "3C").Price));
            Assert.Equal(("Middle", 0m, true), (SeatOf(segment, "3B").SeatType, SeatOf(segment, "3B").Price, SeatOf(segment, "3B").Available));
        }

        [Fact]
        public void The_segment_carries_the_cached_flight_and_seat_counts()
        {
            var segment = Map(new[] { Unit("1A", 21), Unit("1B", 21, availability: 1), Unit("LAV1", 0, type: 2) });

            Assert.Equal(("1", "DEL", "BOM", "314", Flight.DepartureTime, Flight.ArrivalTime), (segment.SegmntID, segment.Origin, segment.Destination, segment.FlightNo, segment.STD, segment.STA));
            Assert.Equal(("Airbus 320@180 (Y180)-I5", "1", "2"), (segment.AircraftName, segment.NoOfSeatsAvailable, segment.TotalSeats));
        }

        [Theory]
        [InlineData(13, true)]
        [InlineData(0, true)]
        [InlineData(5, false)]
        public void A_seat_not_on_sale_is_occupied_at_no_price(int availability, bool assignable)
        {
            var seat = SeatOf(Map(new[] { Unit("4A", 21, availability, assignable) }), "4A");

            Assert.Equal(("Occupied", false, 0m), (seat.AvailablityType, seat.Available, seat.Price));
        }

        [Fact]
        public void A_seat_without_a_fee_for_its_group_cannot_be_picked()
        {
            var seat = SeatOf(Map(new[] { Unit("5A", 26) }), "5A");

            Assert.Equal(("Occupied", false), (seat.AvailablityType, seat.Available));
        }

        [Fact]
        public void A_seat_priced_differently_per_passenger_cannot_be_picked()
        {
            var fees = new Dictionary<string, Dictionary<int, object[]>>
            {
                [Adult1] = new() { [21] = SeatFee(381, 10), [22] = SeatFee(334, 8) },
                [Child1] = new() { [21] = SeatFee(300, 8), [22] = SeatFee(334, 8) }
            };

            var segment = Map(new[] { Unit("1A", 21), Unit("2A", 22) }, passengers: new[] { Adult1, Child1 }, fees: fees);

            Assert.False(SeatOf(segment, "1A").Available);
            Assert.Equal((true, 350m), (SeatOf(segment, "2A").Available, SeatOf(segment, "2A").Price));
        }

        [Fact]
        public void Exit_rows_close_when_a_child_or_infant_travels()
        {
            var units = new[] { Unit("12A", 26, properties: new[] { "EXITROW", "WINDOW" }), Unit("13A", 22) };
            var groups = new Dictionary<int, object[]> { [26] = SeatFee(190, 5), [22] = SeatFee(334, 8) };

            var adultsOnly = Map(units, fees: SameFees(new[] { Adult1 }, groups));
            var withChild = Map(units, exitRowsClosed: true, fees: SameFees(new[] { Adult1 }, groups));

            Assert.Equal((true, 200m), (SeatOf(adultsOnly, "12A").Available, SeatOf(adultsOnly, "12A").Price));
            Assert.Equal(("Occupied", false), (SeatOf(withChild, "12A").AvailablityType, SeatOf(withChild, "12A").Available));
            Assert.True(SeatOf(withChild, "13A").Available);
        }

        [Fact]
        public void Seats_are_ordered_by_row_then_column_and_listed_once()
        {
            var segment = Map(new[] { Unit("10A", 22), Unit("2C", 22), Unit("2A", 22), Unit("2A", 22) });

            Assert.Equal(new[] { "2A", "2C", "10A" }, segment.SeatInfoDetails.Select(s => s.SeatNo));
        }

        [Fact]
        public void The_entry_is_chosen_by_the_flights_stations()
        {
            var entries = ParseSeatMap(SeatMap(
                SeatMapEntry("DEL", "BOM", new[] { Unit("1A", 21) }, SameFees(new[] { Adult1 }, SampleGroups)),
                SeatMapEntry("BOM", "BLR", new[] { Unit("1A", 21) }, SameFees(new[] { Adult1 }, SampleGroups))));
            var second = new FlightInfo { Origin = Airport("BOM"), Destination = Airport("BLR") };

            Assert.Same(entries[1], AirIndiaExpressSeatMapMapper.EntryFor(entries, second));
            Assert.Null(AirIndiaExpressSeatMapMapper.EntryFor(entries, new FlightInfo { Origin = Airport("BLR"), Destination = Airport("DEL") }));
            Assert.Null(AirIndiaExpressSeatMapMapper.EntryFor(null, second));
        }

        [Theory]
        [InlineData("12A", 12, "A")]
        [InlineData("1F", 1, "F")]
        [InlineData("A", 0, "A")]
        [InlineData("99999999999A", 0, "A")]
        public void A_designator_splits_into_row_and_column(string designator, int row, string column) =>
            Assert.Equal((row, column), AirIndiaExpressSeatMapMapper.SplitDesignator(designator));
    }
}
