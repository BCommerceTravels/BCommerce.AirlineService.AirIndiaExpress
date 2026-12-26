using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class InfantQuoteTests
    {
        private static IReadOnlyList<PricedJourney> PricedTrip()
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
                new Dictionary<string, object> { ["F-EP"] = FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 2, 4426, 343, 226))) });
            return AirIndiaExpressSearchResultMapper.PriceTrips(Parse(json), 1, new PricingContext(2, 0, false), false).Trips[0];
        }

        [Fact]
        public void A_direct_journey_is_quoted_when_the_direction_has_one()
        {
            Assert.Equal("J314", AirIndiaExpressInfantQuote.Representative(PricedTrip()).JourneyKey);
            Assert.Equal("VIA-PNQ", AirIndiaExpressInfantQuote.Representative(PricedTrip().Take(1).ToList()).JourneyKey);
        }

        [Fact]
        public void The_quote_asks_one_INFT_per_infant_on_the_journey_and_fare_searched()
        {
            var journey = AirIndiaExpressInfantQuote.Representative(PricedTrip());
            var passengers = new[] { new NavitairePassengerCount { Type = "ADT", Count = 2 } };

            var request = AirIndiaExpressInfantQuote.BuildRequest(journey, 2, passengers, Settings(promo: "CRPPROMO"));

            var key = Assert.Single(request.Keys);
            Assert.Equal(("J314", "F-EP", "HoldSpace"), (key.JourneyKey, key.FareAvailabilityKey, key.InventoryControl));
            Assert.Equal(("INR", "CRPPROMO"), (request.CurrencyCode, request.PromotionCode));
            var market = Assert.Single(request.Ssrs!);
            Assert.Equal(("314", "I5", "DEL", "BOM", "2026-04-14"),
                (market.Market.Identifier.Identifier, market.Market.Identifier.CarrierCode, market.Market.Origin, market.Market.Destination, market.Market.DepartureDate));
            Assert.Equal(2, market.Items.Count);
            Assert.All(market.Items, item =>
            {
                Assert.Equal("ADT", item.PassengerType);
                var ssr = Assert.Single(item.Ssrs);
                Assert.Equal(("INFT", 1, "DEL", "BOM"), (ssr.SsrCode, ssr.Count, ssr.Designator.Origin, ssr.Designator.Destination));
            });
        }

        [Fact]
        public void The_infant_price_is_each_infant_fee_and_tax()
        {
            var quote = NavitaireTransport.ReadEnvelope<NavitaireQuoteData>(InfantQuote(2))!.Data;

            var infants = AirIndiaExpressInfantQuote.Read(quote, 2);

            Assert.Equal((PassengerType.Infant, 2, 2284m, 116m), (infants!.Type, infants.Count, infants.BaseTotal, infants.TaxTotal));
        }

        [Fact]
        public void A_quote_that_does_not_price_every_infant_is_not_used()
        {
            var quote = NavitaireTransport.ReadEnvelope<NavitaireQuoteData>(InfantQuote(1))!.Data;
            var free = NavitaireTransport.ReadEnvelope<NavitaireQuoteData>(InfantQuote(1, fee: 0))!.Data;

            Assert.Null(AirIndiaExpressInfantQuote.Read(quote, 2));
            Assert.Null(AirIndiaExpressInfantQuote.Read(free, 1));
            Assert.Null(AirIndiaExpressInfantQuote.Read(null, 1));
            Assert.Null(AirIndiaExpressInfantQuote.Read(new NavitaireQuoteData(), 1));
        }
    }
}
