using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class SearchRequestMapperTests
    {
        [Fact]
        public void One_way_maps_route_date_passengers_codes_and_filters()
        {
            var mapping = AirIndiaExpressSearchRequestMapper.Map(OneWay(adults: 2), Settings(promo: "CRPPROMO"));

            var request = mapping.Request!;
            Assert.False(mapping.IsRoundTrip);
            Assert.Equal(("DEL", "BOM", "2026-04-14", (string?)null), (request.Origin, request.Destination, request.BeginDate, request.EndDate));
            var adult = Assert.Single(request.Passengers.Types);
            Assert.Equal(("ADT", 2), (adult.Type, adult.Count));
            Assert.Equal(("INR", "CRPPROMO"), (request.Codes.CurrencyCode, request.Codes.PromotionCode));
            Assert.Equal(new[] { "R" }, request.Filters.FareTypes);
            Assert.Equal(new[] { "EC", "EP" }, request.Filters.ProductClasses);
            Assert.Equal(("CompressByProductClass", "Taxes"), (request.Filters.CompressionType, request.TaxesAndFees));
        }

        [Fact]
        public void Round_trip_is_one_call_with_an_end_date()
        {
            var mapping = AirIndiaExpressSearchRequestMapper.Map(Return(), Settings());

            Assert.True(mapping.IsRoundTrip);
            Assert.Equal("2026-04-20", mapping.Request!.EndDate);
        }

        [Fact]
        public void Children_are_sent_and_infants_are_not()
        {
            var types = AirIndiaExpressSearchRequestMapper.Map(OneWay(adults: 2, children: 1, infants: 2), Settings()).Request!.Passengers.Types;

            Assert.Equal(new[] { ("ADT", 2), ("CHD", 1) }, types.Select(t => (t.Type, t.Count)));
        }

        [Fact]
        public void Empty_optional_values_are_not_sent()
        {
            var json = NavitaireTransport.Serialize(AirIndiaExpressSearchRequestMapper.Map(OneWay(), Settings()).Request);

            using var document = JsonDocument.Parse(json);
            Assert.False(document.RootElement.TryGetProperty("endDate", out _));
            Assert.False(document.RootElement.GetProperty("codes").TryGetProperty("promotionCode", out _));
            Assert.Equal("DEL", document.RootElement.GetProperty("origin").GetString());
        }

        [Theory]
        [InlineData(CabinClass.Economy, true)]
        [InlineData(CabinClass.All, true)]
        [InlineData(CabinClass.NoCabin, true)]
        [InlineData(CabinClass.PremiumEconomy, false)]
        [InlineData(CabinClass.Business, false)]
        [InlineData(CabinClass.First, false)]
        public void Only_economy_is_searched(CabinClass cabin, bool searched)
        {
            Assert.Equal(searched, AirIndiaExpressSearchRequestMapper.Map(OneWay(cabin: cabin), Settings()).Request != null);
        }

        [Theory]
        [InlineData(9, 0, true)]
        [InlineData(5, 4, true)]
        [InlineData(5, 5, false)]
        [InlineData(10, 0, false)]
        public void At_most_nine_adults_and_children(int adults, int children, bool searched)
        {
            Assert.Equal(searched, AirIndiaExpressSearchRequestMapper.Map(OneWay(adults, children), Settings()).Request != null);
        }

        [Fact]
        public void Multi_city_is_not_searched()
        {
            var openJaw = new SearchRequest
            {
                Type = SearchType.Return,
                AdultCount = 1,
                Segments = new[] { Segment("DEL", "BOM", Outbound), Segment("BOM", "BLR", Inbound) }
            };
            var markedMultiCity = Return();
            markedMultiCity.Type = SearchType.MultiWay;
            var threeLegs = new SearchRequest
            {
                Type = SearchType.MultiWay,
                AdultCount = 1,
                Segments = new[] { Segment("DEL", "BOM", Outbound), Segment("BOM", "BLR", Inbound), Segment("BLR", "DEL", Inbound.AddDays(2)) }
            };

            Assert.All(new[] { openJaw, markedMultiCity, threeLegs }, request =>
            {
                var mapping = AirIndiaExpressSearchRequestMapper.Map(request, Settings());
                Assert.Null(mapping.Request);
                Assert.Contains("multi-city", mapping.NotSearchedReason);
            });
        }

        [Theory]
        [InlineData(new[] { "6E" }, false)]
        [InlineData(new[] { "6E", "i5" }, true)]
        [InlineData(new[] { " " }, true)]
        public void Preferred_airlines_must_include_I5(string[] preferred, bool searched)
        {
            var request = OneWay();
            request.Segments[0].PreferredAirlines = preferred;

            Assert.Equal(searched, AirIndiaExpressSearchRequestMapper.Map(request, Settings()).Request != null);
        }

        [Fact]
        public void A_request_without_segments_is_not_searched()
        {
            Assert.Null(AirIndiaExpressSearchRequestMapper.Map(null, Settings()).Request);
            Assert.Null(AirIndiaExpressSearchRequestMapper.Map(new SearchRequest { AdultCount = 1, Segments = Array.Empty<FlightSegment>() }, Settings()).Request);
        }
    }
}
