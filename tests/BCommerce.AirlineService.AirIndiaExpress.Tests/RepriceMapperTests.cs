using System.Text.Json.Nodes;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class RepriceMapperTests
    {
        private static readonly DateTime Departure = Outbound.AddHours(5.75);
        private static readonly QuoteJourney Direct = new("J314", "F-FS", new QuoteFlight("314", "I5", "DEL", "BOM", Departure));

        private static RepriceContext Context(SearchRequest request, bool roundTrip = false, string? promo = null) => new(
            new SearchMappingContext(request, Settings(promo), "INR", "AED", Airport),
            new PricingContext(Math.Max(1, request.AdultCount), request.ChildCount, roundTrip),
            request.InfantCount);

        /// <summary>The corporate sample's outbound: FS 2470 − 247 promo + 355 fees + 114 GST = 2692 per seat.</summary>
        private static object CorporateFare() => Fare("FS", "KF", PaxFare("ADT", 2, 2470, 355, 114, promo: 247), PaxFare("CHD", 2, 2470, 355, 114, promo: 247));

        private static string CorporateQuote(decimal total = 13768) =>
            Quote("J314", new[] { QuoteSegment("314", "DEL", "BOM", Departure, 130, CorporateFare()) }, total, infants: 2, infantFee: 1428, infantTaxes: 72);

        [Fact]
        public void Corporate_sample_is_priced_per_passenger_type_and_adds_up_to_the_quote_total()
        {
            var quoted = AirIndiaExpressRepriceMapper.ReadJourney(ParseQuote(CorporateQuote()), 0, Direct, 1, Context(OneWay(2, 2, 2)), out var reason);

            Assert.NotNull(quoted);
            Assert.Equal(string.Empty, reason);
            Assert.Equal(new[] { (PassengerType.Adult, 2, 4446m, 938m), (PassengerType.Child, 2, 4446m, 938m) },
                quoted!.Journey.Passengers.Select(p => (p.Type, p.Count, p.BaseTotal, p.TaxTotal)));
            Assert.Equal((PassengerType.Infant, 2, 2856m, 144m), (quoted.Infants!.Type, quoted.Infants.Count, quoted.Infants.BaseTotal, quoted.Infants.TaxTotal));
            Assert.Equal("F-FS", quoted.Journey.FareAvailabilityKey);
        }

        [Fact]
        public void A_connection_sums_its_sector_fares()
        {
            // Sample 1.5.4: DEL-PNQ EC 5015 + PNQ-BLR EP 2405 + infant 1500 = 8920.
            var segments = new[]
            {
                QuoteSegment("735", "DEL", "PNQ", Departure, 120, Fare("EC", "A", PaxFare("ADT", 1, 4275, 402, 338))),
                QuoteSegment("536", "PNQ", "BLR", Departure.AddHours(4), 95, Fare("EP", "Z", new { passengerType = "ADT", serviceCharges = new[] { Charge(0, 2405) } }))
            };
            var quote = ParseQuote(Quote("J735", segments, 8920, infants: 1, infantFee: 1428, infantTaxes: 72));

            var quoted = AirIndiaExpressRepriceMapper.ReadJourney(quote, 0, Direct with { JourneyKey = "J735" }, 2, Context(OneWay(1, 0, 1)), out _);

            Assert.Equal(7420m, Assert.Single(quoted!.Journey.Passengers).Total);
            Assert.Equal(new[] { "EC", "EP" }, quoted.Journey.SegmentFares.Select(f => f.ProductClass));
        }

        public static IEnumerable<object[]> Untrusted() => new[]
        {
            new object[] { CorporateQuote(13767), "do not add up" },
            new object[] { CorporateQuote().Replace("\"totalAmount\":13768,", string.Empty), "no total" },
            new object[] { CorporateQuote().Replace("\"journeyKey\":\"J314\"", "\"journeyKey\":\"J999\""), "exactly the journey" },
            new object[] { CorporateQuote().Replace("\"journeys\":[", "\"journeys\":[{\"journeyKey\":\"J314\",\"segments\":[]},"), "exactly the journey" },
            new object[] { CorporateQuote().Replace("\"passengerType\":\"CHD\"", "\"passengerType\":\"XXX\""), "CHD" },
            new object[] { CorporateQuote().Replace("\"currencyCode\":\"INR\"", "\"currencyCode\":\"USD\""), "USD" },
            new object[] { CorporateQuote().Replace("\"P1\":{\"passengerKey\":\"P1\",\"infant\":{\"total\":1428,\"taxes\":72}}", "\"P1\":{\"passengerKey\":\"P1\",\"infant\":null}"), "infants" }
        };

        [Theory]
        [MemberData(nameof(Untrusted))]
        public void A_quote_that_cannot_be_trusted_is_refused(string quoteJson, string expectedReason)
        {
            var quoted = AirIndiaExpressRepriceMapper.ReadJourney(ParseQuote(quoteJson), 0, Direct, 1, Context(OneWay(2, 2, 2)), out var reason);

            Assert.Null(quoted);
            Assert.Contains(expectedReason, reason);
        }

        [Fact]
        public void A_segment_without_a_fare_is_refused()
        {
            var segment = (JsonObject)QuoteSegment("314", "DEL", "BOM", Departure, 130, CorporateFare());
            segment["fares"] = new JsonArray();

            Assert.Null(AirIndiaExpressRepriceMapper.ReadJourney(ParseQuote(Quote("J314", new object[] { segment }, 13768, 2, 1428, 72)), 0, Direct, 1,
                Context(OneWay(2, 2, 2)), out var reason));
            Assert.Contains("no fare", reason);
        }

        [Fact]
        public void A_segment_count_other_than_the_cached_one_is_refused()
        {
            Assert.Null(AirIndiaExpressRepriceMapper.ReadJourney(ParseQuote(CorporateQuote()), 0, Direct, 2, Context(OneWay(2, 2, 2)), out var reason));
            Assert.Contains("segments", reason);
        }

        [Fact]
        public void No_answer_is_refused()
        {
            Assert.Null(AirIndiaExpressRepriceMapper.ReadJourney(null, 0, Direct, 1, Context(OneWay()), out _));
        }

        [Fact]
        public void A_family_fare_for_one_passenger_is_refused()
        {
            var segments = new[] { QuoteSegment("314", "DEL", "BOM", Departure, 130, Fare("FM", "F", PaxFare("ADT", 1, 4000, 300, 200))) };

            Assert.Null(AirIndiaExpressRepriceMapper.ReadJourney(ParseQuote(Quote("J314", segments, 4500)), 0, Direct, 1, Context(OneWay()), out var reason));
            Assert.Contains("family", reason);
        }

        [Fact]
        public void Quote_journeys_take_the_first_flight_of_each_cached_group()
        {
            var cached = new SearchResult { Flights = new[] { new[] { Flight("314", "DEL", "BOM") }, new[] { Flight("317", "BOM", "DEL"), Flight("318", "DEL", "BLR") } } };
            var key = new AirIndiaExpressSellKey { Journeys = { new() { JourneyKey = "J1", FareAvailabilityKey = "F1" }, new() { JourneyKey = "J2", FareAvailabilityKey = "F2" } } };

            var journeys = AirIndiaExpressRepriceMapper.QuoteJourneys(cached, key, out _);

            Assert.Equal(new (string, string, string?, string?)[] { ("J1", "F1", "314", "DEL"), ("J2", "F2", "317", "BOM") },
                journeys!.Select(j => (j.JourneyKey, j.FareAvailabilityKey, j.FirstFlight.FlightNumber, j.FirstFlight.Origin)));
        }

        [Fact]
        public void A_key_that_does_not_match_the_flight_groups_is_refused()
        {
            var cached = new SearchResult { Flights = new[] { new[] { Flight("314", "DEL", "BOM") } } };
            var key = new AirIndiaExpressSellKey { Journeys = { new() { JourneyKey = "J1", FareAvailabilityKey = "F1" }, new() { JourneyKey = "J2", FareAvailabilityKey = "F2" } } };

            Assert.Null(AirIndiaExpressRepriceMapper.QuoteJourneys(cached, key, out var reason));
            Assert.Contains("2 journeys", reason);
        }

        [Fact]
        public void The_built_result_has_the_quoted_price_and_the_cached_identity()
        {
            var context = Context(OneWay(2, 2, 2));
            var quoted = AirIndiaExpressRepriceMapper.ReadJourney(ParseQuote(CorporateQuote()), 0, Direct, 1, context, out _)!;
            var cached = new SearchResult { FlightGuId = "guid-1", SessionId = "session-1", SolutionId = "7", Request = context.Mapping.Request };

            var repriced = AirIndiaExpressRepriceMapper.Build(new[] { quoted }, cached, context)!;

            Assert.Equal(("guid-1", "session-1", "7"), (repriced.FlightGuId, repriced.SessionId, repriced.SolutionId));
            Assert.Same(cached.Request, repriced.Request);
            Assert.Equal(13768d, repriced.TotalFare);
            Assert.Equal(13768m, repriced.Price.SupplierPrice);
            Assert.Equal("INR", repriced.Price.SupplierCurrency);
            Assert.Equal(new[] { PassengerType.Adult, PassengerType.Child, PassengerType.Infant }, repriced.FareBreakdown.Select(f => f.PassengerType));
            Assert.True(AirIndiaExpressSellKey.TryParse(repriced.JourneySellKey, out var key));
            Assert.Equal(("J314", "F-FS"), (key.Journeys[0].JourneyKey, key.Journeys[0].FareAvailabilityKey));
        }

        [Fact]
        public void No_infant_means_no_infant_item_is_sent()
        {
            var request = AirIndiaExpressInfantQuote.BuildRequest(Direct, 0, new List<BCommerce.AirlineService.AirIndiaExpress.Models.NavitairePassengerCount>(), Settings());

            Assert.Null(request.Ssrs);
            Assert.DoesNotContain("ssrs", BCommerce.AirlineService.AirIndiaExpress.Http.NavitaireTransport.Serialize(request));
        }

        private static FlightInfo Flight(string number, string origin, string destination) => new()
        {
            FlightNumber = number,
            Airline = "I5",
            Origin = Airport(origin),
            Destination = Airport(destination),
            DepartureTime = Departure
        };
    }
}
