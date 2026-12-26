using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class JourneyPricerTests
    {
        private static readonly PricingContext OneAdult = new(1, 0, false);

        private static (PricedJourney? Priced, List<string> Skipped) PriceFirst(string availabilityJson, PricingContext context)
        {
            var data = Parse(availabilityJson);
            var skipped = new List<string>();
            var journey = data.Results![0].Trips![0].JourneysAvailableByMarket!.Values.First()![0];            return (AirIndiaExpressJourneyPricer.Price(0, journey, data.FaresAvailable!, context, skipped), skipped);
        }

        private static string OneFare(object fareAvailability, int seats = 30, int segments = 1)
        {
            var legs = Enumerable.Range(0, segments)
                .Select(i => Segment((314 + i).ToString(), i == 0 ? "DEL" : "PNQ", i == segments - 1 ? "BOM" : "PNQ", Outbound.AddHours(6 + 3 * i), 120))
                .ToArray();
            return Availability(new[] { new[] { Journey("J1", legs, ("F1", seats)) } }, new Dictionary<string, object> { ["F1"] = fareAvailability });
        }

        [Fact]
        public void The_cheapest_valid_fare_of_a_journey_is_kept()
        {
            var (priced, skipped) = PriceFirst(DirectOneWay(), OneAdult);

            Assert.Empty(skipped);
            Assert.Equal("F-EP", priced!.FareAvailabilityKey);
            Assert.Equal(4995m, priced.Total);
            var adult = Assert.Single(priced.Passengers);
            Assert.Equal((PassengerType.Adult, 1, 4426m, 569m), (adult.Type, adult.Count, adult.BaseTotal, adult.TaxTotal));
        }

        [Fact]
        public void A_promotion_discount_lowers_the_base_fare()
        {
            // Corporate sample: 2370 published - 237 CRPO + 355 fees + 110 GST = 2598 per passenger, 2 adults.
            var (priced, _) = PriceFirst(OneFare(FareAvailability(false, Fare("FS", "K", PaxFare("ADT", 2, 2370, 355, 110, promo: 237)))), new PricingContext(2, 0, false));

            var adults = Assert.Single(priced!.Passengers);
            Assert.Equal((2, 4266m, 930m), (adults.Count, adults.BaseTotal, adults.TaxTotal));
            Assert.Equal(5196m, priced.Total);
        }

        [Fact]
        public void Included_fees_and_taxes_are_not_added_again()
        {
            var paxFare = new NavitairePassengerFare
            {
                PassengerType = "ADT",
                Multiplier = 1,
                FareAmount = 1100,
                ServiceCharges = new List<NavitaireServiceCharge>
                {
                    new() { Type = 0, Amount = 1000 },
                    new() { Type = 2, Amount = 40 },
                    new() { Type = 3, Amount = 60 },
                    new() { Type = 5, Amount = 100 }
                }
            };

            Assert.True(AirIndiaExpressJourneyPricer.TryPricePerPassenger(paxFare, 1, out var baseFare, out var tax, out _));
            Assert.Equal((1000m, 100m), (baseFare, tax));
        }

        [Fact]
        public void Children_are_priced_from_their_own_fare()
        {
            var fare = FareAvailability(false, Fare("EC", "A", PaxFare("ADT", 2, 4875, 402, 248), PaxFare("CHD", 1, 4000, 402, 200)));

            var (priced, _) = PriceFirst(OneFare(fare), new PricingContext(2, 1, false));

            Assert.Equal(new[] { (PassengerType.Adult, 2, 11050m), (PassengerType.Child, 1, 4602m) }, priced!.Passengers.Select(p => (p.Type, p.Count, p.Total)));
        }

        [Fact]
        public void A_sum_of_sectors_adds_one_fare_per_segment()
        {
            // Sample 1.5.2: DEL-PNQ EC/P 5015 + PNQ-BLR EP/O 2405 = 7420.
            var fare = FareAvailability(true, Fare("EC", "P", PaxFare("ADT", 1, 4275, 490, 250)), Fare("EP", "O", PaxFare("ADT", 1, 2005, 300, 100)));

            var (priced, _) = PriceFirst(OneFare(fare, segments: 2), OneAdult);

            Assert.Equal(7420m, priced!.Total);
            Assert.Equal(new[] { "EC", "EP" }, priced.SegmentFares.Select(f => f.ProductClass));
        }

        [Fact]
        public void A_through_fare_applies_to_every_segment()
        {
            var (priced, _) = PriceFirst(OneFare(FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226))), segments: 2), OneAdult);

            Assert.Equal(new[] { "Z", "Z" }, priced!.SegmentFares.Select(f => f.ClassOfService));
        }

        public static IEnumerable<object[]> UnusableFares() => new[]
        {
            new object[] { FareAvailability(false, Fare("EC", "A", PaxFare("ADT", 1, 4875, 402, 248, fareAmount: 5600))), "do not add up" },
            new object[] { FareAvailability(false, Fare("EC", "A", PaxFare("ADT", 2, 4875, 402, 248))), "priced for 2 passengers" },
            new object[] { FareAvailability(false, Fare("EC", "A")), "no fare for this passenger type" },
            new object[] { FareAvailability(true, Fare("EC", "A", PaxFare("ADT", 1, 4875, 402, 248))), "no fare per segment" },
            new object[] { FareAvailability(false), "no fare per segment" }
        };

        [Theory]
        [MemberData(nameof(UnusableFares))]
        public void A_fare_that_cannot_be_priced_exactly_is_never_offered(object fare, string reason)
        {
            var (priced, skipped) = PriceFirst(OneFare(fare, segments: 2), OneAdult);

            Assert.Null(priced);
            Assert.Contains(reason, Assert.Single(skipped));
        }

        [Theory]
        [InlineData(2, 2, true)]
        [InlineData(1, 2, false)]
        [InlineData(0, 1, false)]
        public void A_fare_needs_a_seat_for_every_adult_and_child(int seats, int passengers, bool priced)
        {
            var fare = FareAvailability(false, Fare("EC", "A", PaxFare("ADT", passengers, 4875, 402, 248)));

            Assert.Equal(priced, PriceFirst(OneFare(fare, seats), new PricingContext(passengers, 0, false)).Priced != null);
        }

        [Theory]
        [InlineData("FM", 1, false, false)]
        [InlineData("FM", 2, false, true)]
        [InlineData("NT", 1, false, false)]
        [InlineData("NT", 1, true, true)]
        public void Family_and_round_trip_fares_follow_spec_4_7(string productClass, int adults, bool roundTrip, bool priced)
        {
            var fare = FareAvailability(false, Fare(productClass, "A", PaxFare("ADT", adults, 4875, 402, 248)));

            Assert.Equal(priced, PriceFirst(OneFare(fare), new PricingContext(adults, 0, roundTrip)).Priced != null);
        }

        [Fact]
        public void A_fare_key_missing_from_faresAvailable_is_skipped()
        {
            var json = Availability(new[] { new[] { Journey("J1", new[] { Segment("314", "DEL", "BOM", Outbound, 120) }, ("NOT-THERE", 9)) } },
                new Dictionary<string, object>());

            var (priced, skipped) = PriceFirst(json, OneAdult);

            Assert.Null(priced);
            Assert.Contains("fare key not in faresAvailable", Assert.Single(skipped));
        }
    }
}
