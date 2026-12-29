using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.Shared;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ExtrasMapperTests
    {
        /// <summary>Out: 775 DEL-BOM + 501 BOM-BLR (segments 1, 2) on journey J-OUT; back: 502 BLR-DEL (segment 3) on J-BACK.</summary>
        private static ExtrasContext Context(params string[] passengers)
        {
            var cached = new SearchResult
            {
                Request = OneWay(),
                Flights = new[]
                {
                    new[] { Flight("1", "775", "DEL", "BOM"), Flight("2", "501", "BOM", "BLR") },
                    new[] { Flight("3", "502", "BLR", "DEL") }
                }
            };
            var key = new AirIndiaExpressSellKey
            {
                Journeys = new List<AirIndiaExpressJourneySellKey>
                {
                    new() { JourneyKey = "J-OUT", FareAvailabilityKey = "F-OUT" },
                    new() { JourneyKey = "J-BACK", FareAvailabilityKey = "F-BACK" }
                }
            };
            return new ExtrasContext(cached, key, passengers.Length == 0 ? new[] { Adult1 } : passengers, "INR");
        }

        private static FlightInfo Flight(string fareInfoKey, string number, string origin, string destination) => new()
        {
            FareInfoKey = fareInfoKey,
            FlightNumber = number,
            Airline = "I5",
            Origin = Airport(origin),
            Destination = Airport(destination),
            DepartureTime = Outbound.AddHours(6)
        };

        private static NavitaireSsrAvailabilityData Ssrs(object[] journeys, object[]? legs = null) => ParseSsrs(SsrAvailability(journeys, legs ?? Array.Empty<object>()));

        [Fact]
        public void Baggage_is_priced_per_journey_on_its_first_segment_with_the_journeys_stations()
        {
            var data = Ssrs(new[]
            {
                JourneySsrs("J-OUT", Offer("PBAB", 0, "+ 5 kg Check-in Baggage", null, (Adult1, 2000m))),
                JourneySsrs("J-BACK", Offer("PBAD", 0, "Checked baggage 15kg", null, (Adult1, 4500m)))
            });

            var rows = AirIndiaExpressExtrasMapper.Baggage(data, Context()).Rows;

            Assert.Collection(rows,
                bag =>
                {
                    Assert.Equal(("PBAB", "PBAB", "+ 5 kg Check-in Baggage", "5 KG", 2000m, "INR"), (bag.BaggageCode, bag.AncillaryKey, bag.BaggageDescription, bag.BaggageWeight, bag.BaggageCharge, bag.CurrencyCode));
                    Assert.Equal((1, "DEL", "BLR", 1L, "PBAB:2000"), (bag.SegmentId, bag.Departure, bag.Arrival, bag.AncillaryType, bag.BagaggeDropdownKey));
                    Assert.Null(bag.PassengerType);
                },
                bag => Assert.Equal(("PBAD", 3, "BLR", "DEL", "15 KG"), (bag.BaggageCode, bag.SegmentId, bag.Departure, bag.Arrival, bag.BaggageWeight)));
        }

        [Fact]
        public void Only_paid_initial_booking_bags_on_sale_for_a_known_journey_are_offered()
        {
            var data = Ssrs(new[]
            {
                JourneySsrs("J-OUT",
                    Offer("PBAC", 0, "+ 10 kg Check-in Baggage", null, (Adult1, 3000m)),
                    Offer("PBAC", 0, "+ 10 kg Check-in Baggage", null, (Adult1, 3000m)),
                    Offer("PBLB", 0, "Late baggage", null, (Adult1, 3500m)),
                    Offer("PBCA", 0, "Cabin baggage", null, (Adult1, 1000m)),
                    Offer("YPTA", 0, "Young Passenger Travelling Alone (YPTA)", null, (Adult1, 0m)),
                    Offer("PBAD", 0, "+ 15 kg", null, (Adult1, 0m)),
                    Offer("PBAF", 0, "+ 25 kg", 0, (Adult1, 7000m))),
                JourneySsrs("J-OTHER", Offer("PBAB", 0, "+ 5 kg", null, (Adult1, 2000m)))
            });

            var baggage = AirIndiaExpressExtrasMapper.Baggage(data, Context());

            var bag = Assert.Single(baggage.Rows);
            Assert.Equal(("PBAC", 1), (bag.BaggageCode, bag.SegmentId));
            Assert.Contains(baggage.LeftOut, r => r.StartsWith("PBAD") && r.Contains("no price"));
            Assert.Contains(baggage.LeftOut, r => r.StartsWith("PBAF") && r.Contains("sold out"));
            Assert.Contains(baggage.LeftOut, r => r.StartsWith("journey 1"));
        }

        [Fact]
        public void A_bag_priced_differently_or_missing_for_a_passenger_is_not_offered()
        {
            var data = Ssrs(new[]
            {
                JourneySsrs("J-OUT",
                    Offer("PBAB", 0, "+ 5 kg", null, (Adult1, 2000m), (Child1, 1500m)),
                    Offer("PBAC", 0, "+ 10 kg", null, (Adult1, 3000m)),
                    Offer("PBAD", 0, "+ 15 kg", null, (Adult1, 4500m), (Child1, 4500m)))
            });

            var baggage = AirIndiaExpressExtrasMapper.Baggage(data, Context(Adult1, Child1));

            Assert.Equal("PBAD", Assert.Single(baggage.Rows).BaggageCode);
            Assert.Contains(baggage.LeftOut, r => r.StartsWith("PBAB") && r.Contains("differently"));
            Assert.Contains(baggage.LeftOut, r => r.StartsWith("PBAC") && r.Contains("every passenger"));
        }

        [Fact]
        public void Meals_are_priced_per_leg_on_the_matching_segment_and_a_free_meal_stays()
        {
            var data = Ssrs(Array.Empty<object>(), new[]
            {
                LegSsrs("775", "DEL", "BOM",
                    Offer("SICB", 2, "Sandwich + Coffee", 1500, (Adult1, 350m)),
                    Offer("JCAI", 2, "Juice", null, (Adult1, 0m)),
                    Offer("MMAI", 2, "Muffin", 0, (Adult1, 149m)),
                    Offer("WCHR", 0, "Wheelchair", null, (Adult1, 0m))),
                LegSsrs("502", "BLR", "DEL", Offer("SICB", 2, "Sandwich + Coffee", 1500, (Adult1, 350m))),
                LegSsrs("999", "AAA", "BBB", Offer("SICB", 2, "Sandwich + Coffee", null, (Adult1, 350m)))
            });

            var meals = AirIndiaExpressExtrasMapper.Meals(data, Context());

            Assert.Equal(new[] { ("SICB", 1, 350m), ("JCAI", 1, 0m), ("SICB", 3, 350m) }, meals.Rows.Select(m => (m.MealCode, m.SegmentId, m.MealCharge)));
            Assert.All(meals.Rows, m => Assert.Equal("INR", m.CurrencyCode));
            Assert.Equal("Sandwich + Coffee", meals.Rows[0].MealDescription);
            Assert.Contains(meals.LeftOut, r => r.StartsWith("MMAI"));
            Assert.Contains(meals.LeftOut, r => r.StartsWith("leg AAA-BBB"));
        }

        [Fact]
        public void No_answer_gives_no_rows()
        {
            Assert.Empty(AirIndiaExpressExtrasMapper.Baggage(null, Context()).Rows);
            Assert.Empty(AirIndiaExpressExtrasMapper.Meals(null, Context()).Rows);
        }

        [Theory]
        [InlineData("+ 5 kg Check-in Baggage", "5 KG")]
        [InlineData("Checked baggage 20kg", "20 KG")]
        [InlineData("Extra 15 KG", "15 KG")]
        [InlineData("Excess baggage", "")]
        [InlineData(null, "")]
        public void Weight_is_read_from_the_name(string? name, string weight) => Assert.Equal(weight, AirIndiaExpressExtrasMapper.Weight(name));

        [Fact]
        public void Trip_sell_holds_every_journey_with_the_searched_passengers()
        {
            var key = Context().Key;

            var request = AirIndiaExpressTripSell.BuildRequest(key, OneWay(adults: 2, children: 1, infants: 1), Settings(promo: "AIX10"));

            Assert.Equal(new[] { ("J-OUT", "F-OUT", "HoldSpace"), ("J-BACK", "F-BACK", "HoldSpace") },
                request.Keys.Select(k => (k.JourneyKey, k.FareAvailabilityKey, k.InventoryControl)));
            Assert.Equal(new[] { ("ADT", 2), ("CHD", 1) }, request.Passengers.Types.Select(t => (t.Type, t.Count)));
            Assert.Equal(("INR", "AIX10", true, true), (request.CurrencyCode, request.PromotionCode, request.PreventOverlap, request.SuppressPassengerAgeValidation));
            // The infant is not sold: AIX refuses an INF passenger type for the agent (AuthorizationPaxPriceTypeNotAllowed).
            Assert.DoesNotContain("infant", NavitaireTransport.Serialize(request), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Passenger_keys_must_match_the_seated_passengers()
        {
            var booking = new NavitaireBookingData
            {
                Passengers = new Dictionary<string, NavitaireBookingPassenger?>
                {
                    [Adult2] = new() { PassengerKey = Adult2, PassengerTypeCode = "ADT" },
                    [Adult1] = new() { PassengerKey = Adult1, PassengerTypeCode = "ADT" }
                }
            };

            Assert.Equal(new[] { Adult1, Adult2 }, AirIndiaExpressTripSell.PassengerKeys(booking, 2));
            Assert.Null(AirIndiaExpressTripSell.PassengerKeys(booking, 3));
            Assert.Null(AirIndiaExpressTripSell.PassengerKeys(new NavitaireBookingData(), 1));
            Assert.Null(AirIndiaExpressTripSell.PassengerKeys(null, 1));
        }

        [Fact]
        public void Ssr_availability_asks_for_every_flight_of_the_result()
        {
            var context = Context();

            var request = AirIndiaExpressTripSell.SsrAvailabilityRequest(context.Cached, context.PassengerKeys, "INR");

            Assert.Equal(new (string?, string?, string, string, string)[] { ("775", "I5", "DEL", "BOM", "2026-04-14"), ("501", "I5", "BOM", "BLR", "2026-04-14"), ("502", "I5", "BLR", "DEL", "2026-04-14") },
                request.Trips.Select(t => (t.Identifier.Identifier, t.Identifier.CarrierCode, t.Origin, t.Destination, t.DepartureDate)));
            Assert.Equal(new[] { Adult1 }, request.PassengerKeys);
            Assert.Equal("INR", request.CurrencyCode);
        }
    }
}
