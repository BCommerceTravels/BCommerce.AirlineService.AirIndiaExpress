using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BaggageAllowanceTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class BaggageAllowanceMapperTests
    {
        private static readonly AirIndiaExpressSellKey RoundTripKey = new()
        {
            Journeys = new List<AirIndiaExpressJourneySellKey> { new() { JourneyKey = "J314", FareAvailabilityKey = "F-EP" }, new() { JourneyKey = "J317", FareAvailabilityKey = "F-RT" } }
        };

        private static Dictionary<string, List<NavitaireBaggageAllowance?>?> Parse(string json) =>
            NavitaireTransport.ReadEnvelope<Dictionary<string, List<NavitaireBaggageAllowance?>?>>(json)!.Data!;

        private static string RoundTrip(decimal outbound = 20, decimal inbound = 30) => Allowances((Adult1, new[]
        {
            Row("J314", Adult1, "STND", outbound), Row("J314", Adult1, "CBAG", 7),
            Row("J317", Adult1, "CBAG", 7), Row("J317", Adult1, "STND", inbound)
        }));

        [Fact]
        public void Check_in_and_cabin_are_read_per_journey_in_trip_order()
        {
            var baggage = AirIndiaExpressBaggageAllowanceMapper.ForJourneys(Parse(RoundTrip()), Adult1, RoundTripKey, out _);

            Assert.Equal(new[] { new JourneyBaggage("20 Kg", "7 Kg"), new JourneyBaggage("30 Kg", "7 Kg") }, baggage);
        }

        [Fact]
        public void A_fractional_weight_keeps_its_decimals_and_zero_is_shown_as_zero()
        {
            var json = Allowances((Adult1, new[] { Row("J314", Adult1, "STND", 0), Row("J317", Adult1, "STND", 7.5m) }));

            var baggage = AirIndiaExpressBaggageAllowanceMapper.ForJourneys(Parse(json), Adult1, RoundTripKey, out _);

            Assert.Equal(new[] { new JourneyBaggage("0 Kg", null), new JourneyBaggage("7.5 Kg", null) }, baggage);
        }

        [Fact]
        public void A_journey_without_a_check_in_row_changes_nothing()
        {
            var json = Allowances((Adult1, new[] { Row("J314", Adult1, "STND", 20), Row("J317", Adult1, "CBAG", 7) }));

            Assert.Null(AirIndiaExpressBaggageAllowanceMapper.ForJourneys(Parse(json), Adult1, RoundTripKey, out var reason));
            Assert.Equal("journey 1: no check-in allowance in kilograms", reason);
        }

        [Fact]
        public void An_allowance_in_pounds_is_not_shown_as_kilograms()
        {
            var json = Allowances((Adult1, new[] { Row("J314", Adult1, "STND", 44, weightType: 1), Row("J317", Adult1, "STND", 20) }));

            Assert.Null(AirIndiaExpressBaggageAllowanceMapper.ForJourneys(Parse(json), Adult1, RoundTripKey, out _));
        }

        [Fact]
        public void Another_passengers_rows_or_no_answer_give_nothing()
        {
            Assert.Null(AirIndiaExpressBaggageAllowanceMapper.ForJourneys(Parse(RoundTrip()), Adult2, RoundTripKey, out var reason));
            Assert.Equal("no allowance rows for the passenger", reason);
            Assert.Null(AirIndiaExpressBaggageAllowanceMapper.ForJourneys(null, Adult1, RoundTripKey, out _));
        }

        [Fact]
        public void The_first_sold_adult_is_used()
        {
            var booking = NavitaireTransport.ReadEnvelope<NavitaireBookingData>(TripSell((Child1, "CHD"), (Adult2, "ADT"), (Adult1, "ADT")))!.Data;

            Assert.Equal(Adult1, AirIndiaExpressBaggageAllowanceMapper.AdultKey(booking));
            Assert.Null(AirIndiaExpressBaggageAllowanceMapper.AdultKey(NavitaireTransport.ReadEnvelope<NavitaireBookingData>(TripSell((Child1, "CHD")))!.Data));
            Assert.Null(AirIndiaExpressBaggageAllowanceMapper.AdultKey(null));
        }

        [Fact]
        public void Apply_writes_journeys_by_bar_and_segments_by_comma_and_each_segment()
        {
            var result = new SearchResult
            {
                Flights = new[] { new[] { new FlightInfo(), new FlightInfo() }, new[] { new FlightInfo { CarryOnBaggage = "7" } } },
                BaggageIncludedInFare = "15,15|15"
            };

            AirIndiaExpressBaggageAllowanceMapper.Apply(result, new[] { new JourneyBaggage("20 Kg", "7 Kg"), new JourneyBaggage("30 Kg", null) });

            Assert.Equal("20 Kg,20 Kg|30 Kg", result.BaggageIncludedInFare);
            Assert.All(result.Flights[0], f => Assert.Equal(("20 Kg", "7 Kg"), (f.DefaultBaggage, f.CarryOnBaggage)));
            // No cabin row: the value already there is kept.
            Assert.Equal(("30 Kg", "7"), (result.Flights[1][0].DefaultBaggage, result.Flights[1][0].CarryOnBaggage));
        }
    }
}
