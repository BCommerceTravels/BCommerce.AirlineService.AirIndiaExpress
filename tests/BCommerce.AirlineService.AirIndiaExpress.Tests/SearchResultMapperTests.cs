using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class SearchResultMapperTests
    {
        private static SearchMappingContext Context(SearchRequest request, string baggage = "") =>
            new(request, Settings(baggage: baggage), "INR", "AED", Airport);

        private static List<SearchResult> Map(string json, SearchRequest request, PricingContext pricing, int trips = 1, string baggage = "",
            IReadOnlyList<PricedPassengers?>? infants = null, bool directOnly = false)
        {
            var pricedTrips = AirIndiaExpressSearchResultMapper.PriceTrips(Parse(json), trips, pricing, directOnly);
            return AirIndiaExpressSearchResultMapper.BuildResults(pricedTrips.Trips, infants ?? new PricedPassengers?[trips], Context(request, baggage));
        }

        /// <summary>Outbound 314 (EP 4995) and 316 (EC 5525); return 315 (EC 5525).</summary>
        private static string RoundTripAnswer() => Availability(
            new[]
            {
                new[]
                {
                    Journey("OUT-314", new[] { Segment("314", "DEL", "BOM", Outbound.AddHours(6), 130) }, ("F-EP", 9)),
                    Journey("OUT-316", new[] { Segment("316", "DEL", "BOM", Outbound.AddHours(12), 130) }, ("F-EC", 9))
                },
                new[] { Journey("BACK-315", new[] { Segment("315", "BOM", "DEL", Inbound.AddHours(9), 135) }, ("F-EC", 9)) }
            },
            new Dictionary<string, object>
            {
                ["F-EC"] = FareAvailability(false, Fare("EC", "A", PaxFare("ADT", 1, 4875, 402, 248))),
                ["F-EP"] = FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226)))
            });

        [Fact]
        public void One_way_result_carries_raw_supplier_amounts_and_the_platform_fields()
        {
            var result = Assert.Single(Map(DirectOneWay(), OneWay(), new PricingContext(1, 0, false)));

            Assert.Equal((4995d, 4426d, 569d), (result.TotalFare, result.BaseFare, result.Tax));
            Assert.Equal(("INR", 4995m, 4426m, 569m, 1m), (result.Price.SupplierCurrency, result.Price.SupplierPrice, result.Price.SupBaseFare, result.Price.SupBaseTax, result.Price.RateOfExchange));
            Assert.Equal("AED", result.Currency);
            Assert.Equal((BookingSource.AirIndiaExpress, "AirIndiaExpress", "I5", "I5"), (result.ResultBookingSource, result.SourceName, result.Airline, result.ValidatingAirline));
            Assert.True(result.IsLCC);
            Assert.True(result.NonRefundable);
            Assert.Equal("Economy Sale Fare", result.FareType);
            var row = Assert.Single(result.FareBreakdown);
            Assert.Equal((PassengerType.Adult, 1, 4995d, 569d), (row.PassengerType, row.PassengerCount, row.SupplierFare, row.SupBaseTax));
        }

        [Fact]
        public void Flight_fields_come_from_the_segment_legs_and_fare()
        {
            var flight = Assert.Single(Map(DirectOneWay(), OneWay(), new PricingContext(1, 0, false))[0].Flights[0]);

            Assert.Equal(("I5", "I5", "314", "DEL", "BOM"), (flight.Airline, flight.OperatingCarrier, flight.FlightNumber, flight.Origin.AirportCode, flight.Destination.AirportCode));
            Assert.Equal(Outbound.AddHours(5.75), flight.DepartureTime);
            Assert.Equal(TimeSpan.FromMinutes(130), flight.Duration);
            Assert.Equal(("Z", "Economy", "Economy Sale Fare", "1"), (flight.BookingClass, flight.CabinClass, flight.SegmentFareType, flight.FareInfoKey));
            Assert.Equal(("3", "1", "320"), (flight.DepTerminal, flight.ArrTerminal, flight.Craft));
            Assert.Equal((0, false), (flight.Stops, flight.StopOver));
            // Search states only the fare; the configured baggage estimate is not a supplier fact, so it is not in the line.
            Assert.Equal("Fare: Economy Sale Fare", flight.Inclusions);
        }

        [Fact]
        public void Search_results_carry_no_mini_rules()
        {
            var result = Assert.Single(Map(DirectOneWay(), OneWay(), new PricingContext(1, 0, false), baggage: "EP:15"));

            Assert.Empty(result.FareRules);
            Assert.Equal("Fare: Economy Sale Fare", result.Flights[0][0].Inclusions);
        }

        [Fact]
        public void The_sell_key_holds_the_dotREZ_journey_and_fare_keys()
        {
            var result = Map(DirectOneWay(), OneWay(), new PricingContext(1, 0, false))[0];

            Assert.True(AirIndiaExpressSellKey.TryParse(result.JourneySellKey, out var key));
            var journey = Assert.Single(key.Journeys);
            Assert.Equal(("J314", "F-EP"), (journey.JourneyKey, journey.FareAvailabilityKey));
        }

        [Fact]
        public void Round_trip_gives_every_outbound_and_return_pair()
        {
            var results = Map(RoundTripAnswer(), Return(), new PricingContext(1, 0, true), trips: 2);

            Assert.Equal(2, results.Count);
            Assert.Equal(new[] { 10520d, 11050d }, results.Select(r => r.TotalFare));
            Assert.Equal("Economy Sale Fare-Economy Regular", results[0].FareType);
            Assert.Equal(new[] { "314", "315" }, results[0].Flights.Select(group => group[0].FlightNumber));
            Assert.Equal(new[] { "1", "2" }, results[0].Flights.SelectMany(group => group).Select(f => f.FareInfoKey));
            Assert.Equal(new[] { 0, 1 }, results[0].Flights.Select(group => group[0].Group));
            Assert.True(AirIndiaExpressSellKey.TryParse(results[1].JourneySellKey, out var key));
            Assert.Equal(new[] { "OUT-316", "BACK-315" }, key.Journeys.Select(j => j.JourneyKey));
            var adult = Assert.Single(results[0].FareBreakdown);
            Assert.Equal((1, 10520d), (adult.PassengerCount, adult.SupplierFare));
        }

        [Fact]
        public void A_direction_without_a_priced_journey_gives_no_result()
        {
            var noReturnFare = RoundTripAnswer().Replace("\"fareAvailabilityKey\":\"F-EC\",\"details\":[{\"availableCount\":9", "\"fareAvailabilityKey\":\"F-EC\",\"details\":[{\"availableCount\":0");

            Assert.Empty(Map(noReturnFare, Return(), new PricingContext(1, 0, true), trips: 2));
        }

        [Fact]
        public void Infant_rows_are_added_per_direction()
        {
            var infants = new PricedPassengers?[]
            {
                new(PassengerType.Infant, 2, 2284, 116),
                new(PassengerType.Infant, 2, 2284, 116)
            };

            var result = Map(RoundTripAnswer(), Return(infants: 2), new PricingContext(1, 0, true), trips: 2, infants: infants)[0];

            Assert.Equal(new[] { PassengerType.Adult, PassengerType.Infant }, result.FareBreakdown.Select(f => f.PassengerType));
            var infant = result.FareBreakdown[1];
            Assert.Equal((2, 4568d, 232d, 4800d), (infant.PassengerCount, infant.SupBaseFare, infant.SupBaseTax, infant.SupplierFare));
            Assert.Equal(10520d + 4800d, result.TotalFare);
        }

        [Fact]
        public void Baggage_comes_per_segment_from_the_product_class_setting()
        {
            var results = Map(RoundTripAnswer(), Return(), new PricingContext(1, 0, true), trips: 2, baggage: "EP:15,EC:20 Kg");

            // Journeys split by "|": the API's BuildBaggageCodes reads an LCC's one-segment journeys as Split('|')[journey].
            Assert.Equal("15|20 Kg", results[0].BaggageIncludedInFare);
            Assert.Equal("0|0", Map(RoundTripAnswer(), Return(), new PricingContext(1, 0, true), trips: 2)[0].BaggageIncludedInFare);
        }

        [Fact]
        public void A_connection_marks_its_stops_and_is_dropped_on_a_direct_only_search()
        {
            var json = Availability(
                new[]
                {
                    new[]
                    {
                        Journey("VIA-PNQ", new[] { Segment("735", "DEL", "PNQ", Outbound.AddHours(6), 120), Segment("1425", "PNQ", "BOM", Outbound.AddHours(10), 60) }, ("F-EP", 9)),
                        Journey("J314", new[] { Segment("314", "DEL", "BOM", Outbound.AddHours(6), 130) }, ("F-EP", 9))
                    }
                },
                new Dictionary<string, object> { ["F-EP"] = FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226))) });

            var all = Map(json, OneWay(), new PricingContext(1, 0, false));
            var direct = Map(json, OneWay(maxStops: "0"), new PricingContext(1, 0, false), directOnly: true);

            Assert.Equal(2, all.Count);
            Assert.Equal(new[] { (1, true), (1, false) }, all[0].Flights[0].Select(f => (f.Stops, f.StopOver)));
            Assert.Equal(new[] { "1", "2" }, all[0].Flights[0].Select(f => f.FareInfoKey));
            Assert.Equal("314", Assert.Single(Assert.Single(direct).Flights[0]).FlightNumber);
        }

        [Fact]
        public void Missing_leg_times_give_a_zero_duration()
        {
            Assert.Equal(TimeSpan.Zero, AirIndiaExpressSearchResultMapper.Duration(null, DateTimeOffset.UtcNow));
            Assert.Equal(TimeSpan.Zero, AirIndiaExpressSearchResultMapper.Duration(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(-1)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("{\"v\":2,\"j\":[{\"jk\":\"a\",\"fk\":\"b\"}]}")]
        [InlineData("{\"v\":1,\"j\":[]}")]
        [InlineData("{\"v\":1,\"j\":[{\"jk\":\"a\",\"fk\":\" \"}]}")]
        public void A_sell_key_that_is_not_a_complete_AIX_key_is_refused(string? value)
        {
            Assert.False(AirIndiaExpressSellKey.TryParse(value, out _));
        }
    }
}
