using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BundleTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class BundleMapperTests
    {
        private static readonly PricingContext OneAdult = new(1, 0, false);
        private static readonly PricingContext TwoAdultsOneChild = new(2, 1, false);

        private static List<BundleOffer> Offers(string json, PricingContext pricing, List<string> leftOut) =>
            AirIndiaExpressBundleMapper.Offers(ParseBundles(json), "J314", pricing, leftOut);

        [Fact]
        public void A_priced_bundle_is_labelled_by_its_code_and_lists_the_other_ssrs()
        {
            var leftOut = new List<string>();

            var offer = Assert.Single(Offers(BundleAvailability(NoBundle("J314"), XtraPack("J314")), OneAdult, leftOut));

            Assert.Equal(("VLPL", "VLPL", 900m), (offer.Code, offer.Name, offer.Prices["ADT"]));
            Assert.Equal("VLPL includes:\n\n• Priority Baggage\n• Sandwich + Coffee\n", offer.Contents);
            Assert.Contains(leftOut, r => r.StartsWith("DEL: not on sale", StringComparison.Ordinal));
        }

        [Fact]
        public void A_meal_named_marker_ssr_is_never_the_label()
        {
            // AIX test system 2026-12-29: bundle NCOC's own SSR is named after a meal.
            var meal = Bundle("NCOC", "J314", new[] { ("NCOC", "Cheddar Chives Omelette with Filter Coffee"), ("HCFI", "Filter Coffee") }, ("ADT", 3m));

            var offer = Assert.Single(Offers(BundleAvailability(meal), OneAdult, new List<string>()));

            Assert.Equal("NCOC", offer.Name);
            Assert.Equal("NCOC includes:\n\n• Filter Coffee\n", offer.Contents);
            Assert.DoesNotContain("Omelette", offer.Contents);
        }

        [Fact]
        public void The_code_is_upper_cased_and_trimmed_and_a_bundle_with_nothing_named_has_no_contents()
        {
            var bare = Bundle(" vlpx ", "J314", Array.Empty<(string, string)>(), ("ADT", 100m));

            var offer = Assert.Single(Offers(BundleAvailability(bare), OneAdult, new List<string>()));

            Assert.Equal(("VLPX", "VLPX", (string?)null), (offer.Code, offer.Name, offer.Contents));
        }

        [Fact]
        public void A_bundle_without_a_price_for_a_searched_child_is_left_out()
        {
            var leftOut = new List<string>();

            Assert.Empty(Offers(BundleAvailability(XtraPack("J314")), TwoAdultsOneChild, leftOut));
            Assert.Contains("VLPL: CHD: no price above zero", leftOut);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-50)]
        public void A_bundle_with_no_price_above_zero_is_left_out(int price)
        {
            var leftOut = new List<string>();

            Assert.Empty(Offers(BundleAvailability(XtraPack("J314", price)), OneAdult, leftOut));
            Assert.Single(leftOut);
        }

        [Fact]
        public void A_bundle_priced_for_another_journey_or_offered_twice_is_left_out()
        {
            var leftOut = new List<string>();

            var offer = Assert.Single(Offers(BundleAvailability(XtraPack("J999"), XpressBiz("J314"), XpressBiz("J314")), OneAdult, leftOut));

            Assert.Equal("VLPR", offer.Code);
            Assert.Equal(new[] { "VLPL: no prices for this journey", "VLPR: offered twice" }, leftOut);
        }

        [Fact]
        public void No_answer_gives_no_offers()
        {
            Assert.Empty(AirIndiaExpressBundleMapper.Offers(null, "J314", OneAdult, new List<string>()));
            Assert.Empty(AirIndiaExpressBundleMapper.Offers(new List<NavitaireBundleOffer?> { null }, "J314", OneAdult, new List<string>()));
        }

        [Fact]
        public void The_availability_request_asks_for_every_bundle_of_the_journey()
        {
            var request = AirIndiaExpressBundleMapper.AvailabilityRequest("J314", new[] { "P1", "P2" }, "INR");

            Assert.Equal(("", "INR", "J314", "IN", true), (request.BundleCode, request.CurrencyCode, request.JourneyKey, request.ResidentCountry, request.FilterBundles));
            Assert.Equal(new[] { "P1", "P2" }, request.PassengerKeys);
        }

        [Fact]
        public void Bundle_prices_are_added_per_passenger_and_count_as_base_fare()
        {
            var result = Result();
            var key = KeyWith(("VLPL", new Dictionary<string, decimal> { ["ADT"] = 900, ["CHD"] = 800 }));

            Assert.True(AirIndiaExpressBundleMapper.TryAddBundles(result, key, TwoAdultsOneChild, out _));

            var adult = result.FareBreakdown[0];
            var child = result.FareBreakdown[1];
            Assert.Equal((10000d + 1800, 12000d + 1800, 12000d + 1800, 10000d + 1800, 2000d), (adult.BaseFare, adult.TotalFare, adult.SupplierFare, adult.SupBaseFare, adult.SupplierTax));
            Assert.Equal((4000d + 800, 5000d + 800), (child.BaseFare, child.TotalFare));
            Assert.Equal((14000d + 2600, 17000d + 2600), (result.BaseFare, result.TotalFare));
            Assert.Equal((17000m + 2600, 14000m + 2600, 14000m + 2600, 14000m + 2600, 3000m),
                (result.Price.SupplierPrice, result.Price.BaseFare, result.Price.PublishedFare, result.Price.SupBaseFare, result.Price.Tax));
        }

        [Fact]
        public void A_missing_bundle_price_changes_nothing()
        {
            var result = Result();
            var key = KeyWith(("VLPL", new Dictionary<string, decimal> { ["ADT"] = 900 }));

            Assert.False(AirIndiaExpressBundleMapper.TryAddBundles(result, key, TwoAdultsOneChild, out var reason));

            Assert.Equal("bundle VLPL: no price for CHD", reason);
            Assert.Equal((17000m, 12000d), (result.Price.SupplierPrice, result.FareBreakdown[0].TotalFare));
        }

        [Fact]
        public void A_result_without_the_searched_type_row_changes_nothing()
        {
            var result = Result();
            result.FareBreakdown = new[] { result.FareBreakdown[0] };
            var key = KeyWith(("VLPL", new Dictionary<string, decimal> { ["ADT"] = 900, ["CHD"] = 900 }));

            Assert.False(AirIndiaExpressBundleMapper.TryAddBundles(result, key, TwoAdultsOneChild, out var reason));
            Assert.Equal("no CHD fare row", reason);
            Assert.Equal(17000m, result.Price.SupplierPrice);
        }

        [Fact]
        public void A_one_way_gives_one_tier_per_bundle_with_its_key_and_labels()
        {
            var searched = Result();
            var key = KeyWith((null, null));
            var offers = new[] { (IReadOnlyList<BundleOffer>)new[] { Offer("VLPL", "Xtra Pack", 900), Offer("VLPR", "Xpress Biz", 2500) } };

            var tiers = AirIndiaExpressBundleMapper.Tiers(searched, key, offers, new PricingContext(2, 1, false));

            Assert.Equal(new[] { "Xtra Pack", "Xpress Biz" }, tiers.Select(t => t.FareType));
            Assert.All(tiers, t => Assert.NotEqual(searched.FlightGuId, t.FlightGuId));
            Assert.Equal(2, tiers.Select(t => t.FlightGuId).Distinct().Count());
            var first = tiers[0];
            Assert.Equal(("Xtra Pack", "Xtra Pack includes:\n\n• Priority Baggage\n"), (first.Flights[0][0].SegmentFareType, first.Flights[0][0].UapiSegmentRefKey));
            Assert.Equal(17000m + 900 * 3, first.Price.SupplierPrice);
            Assert.True(AirIndiaExpressSellKey.TryParse(first.JourneySellKey, out var tierKey));
            Assert.Equal(("VLPL", 900m, "F-EP"), (tierKey.Journeys[0].BundleCode, tierKey.Journeys[0].BundlePrices!["CHD"], tierKey.Journeys[0].FareAvailabilityKey));
            // The searched result is never changed: each tier is a deep copy.
            Assert.Equal(("Value", (string?)null, 17000m), (searched.Flights[0][0].SegmentFareType, searched.Flights[0][0].UapiSegmentRefKey, searched.Price.SupplierPrice));
            Assert.Equal(12000d, searched.FareBreakdown[0].TotalFare);
        }

        [Fact]
        public void A_round_trip_gives_every_bundle_pair_except_none_on_both()
        {
            var searched = Result(roundTrip: true);
            var key = new AirIndiaExpressSellKey
            {
                Journeys = new List<AirIndiaExpressJourneySellKey>
                {
                    new() { JourneyKey = "J314", FareAvailabilityKey = "F-EP" },
                    new() { JourneyKey = "J317", FareAvailabilityKey = "F-RT" }
                }
            };
            var offers = new[]
            {
                (IReadOnlyList<BundleOffer>)new[] { Offer("VLPL", "Xtra Pack", 900), Offer("VLPR", "Xpress Biz", 2500) },
                new[] { Offer("VLPL", "Xtra Pack", 700) }
            };

            var tiers = AirIndiaExpressBundleMapper.Tiers(searched, key, offers, new PricingContext(2, 1, true));

            Assert.Equal(new[] { "Value-Xtra Pack", "Xtra Pack-Value", "Xtra Pack-Xtra Pack", "Xpress Biz-Value", "Xpress Biz-Xtra Pack" }, tiers.Select(t => t.FareType));
            var both = tiers[2];
            Assert.Equal(17000m + (900 + 700) * 3, both.Price.SupplierPrice);
            Assert.Equal(("Xtra Pack", "Xtra Pack"), (both.Flights[0][0].SegmentFareType, both.Flights[1][0].SegmentFareType));
            var returnOnly = tiers[0];
            Assert.True(AirIndiaExpressSellKey.TryParse(returnOnly.JourneySellKey, out var returnKey));
            Assert.Equal(((string?)null, "VLPL"), (returnKey.Journeys[0].BundleCode, returnKey.Journeys[1].BundleCode));
            Assert.DoesNotContain("\"b\"", returnKey.Format().Split("J317")[0]);
        }

        [Fact]
        public void No_offers_give_no_tiers()
        {
            var tiers = AirIndiaExpressBundleMapper.Tiers(Result(), KeyWith((null, null)), new[] { (IReadOnlyList<BundleOffer>)Array.Empty<BundleOffer>() }, OneAdult);

            Assert.Empty(tiers);
        }

        [Fact]
        public void Offers_that_do_not_match_the_journeys_give_no_tiers()
        {
            var offers = new[] { (IReadOnlyList<BundleOffer>)new[] { Offer("VLPL", "Xtra Pack", 900) }, new[] { Offer("VLPL", "Xtra Pack", 900) } };

            Assert.Empty(AirIndiaExpressBundleMapper.Tiers(Result(), KeyWith((null, null)), offers, OneAdult));
        }

        [Fact]
        public void A_repriced_tier_keeps_the_tier_labels()
        {
            var tier = Result();
            tier.FareType = "Xtra Pack";
            tier.Flights[0][0].SegmentFareType = "Xtra Pack";
            tier.Flights[0][0].UapiSegmentRefKey = "Xtra Pack includes:";
            tier.Flights[0][0].Inclusions = "Fare: VLPL, Other services: Priority Baggage";
            var repriced = Result();

            AirIndiaExpressBundleMapper.CopyLabels(tier, repriced);

            Assert.Equal(("Xtra Pack", "Xtra Pack", "Xtra Pack includes:"), (repriced.FareType, repriced.Flights[0][0].SegmentFareType, repriced.Flights[0][0].UapiSegmentRefKey));
            Assert.Equal("Fare: VLPL, Other services: Priority Baggage", repriced.Flights[0][0].Inclusions);
        }

        [Fact]
        public void A_bundle_offer_carries_the_standard_inclusions_line_without_its_marker_ssr()
        {
            var meal = Bundle("NCOC", "J314", new[] { ("NCOC", "Cheddar Chives Omelette with Filter Coffee"), ("HCFI", "Filter Coffee"), ("PRBG", "Priority Baggage") }, ("ADT", 3m));

            var offer = Assert.Single(Offers(BundleAvailability(meal), OneAdult, new List<string>()));

            Assert.Equal("Fare: NCOC, Other services: Filter Coffee; Priority Baggage", offer.Inclusions);
        }

        [Fact]
        public void A_bundle_with_nothing_named_states_only_its_fare()
        {
            var bare = Bundle("VLPX", "J314", Array.Empty<(string, string)>(), ("ADT", 100m));

            var offer = Assert.Single(Offers(BundleAvailability(bare), OneAdult, new List<string>()));

            Assert.Equal("Fare: VLPX", offer.Inclusions);
        }

        [Fact]
        public void A_tier_writes_its_bundle_inclusions_on_each_segment_and_leaves_the_searched_result_as_it_was()
        {
            var searched = Result();
            searched.Flights[0][0].Inclusions = "Fare: Economy Sale Fare";
            var offer = Offer("VLPL", "VLPL", 900) with { Inclusions = "Fare: VLPL, Other services: Priority Baggage" };

            var tiers = AirIndiaExpressBundleMapper.Tiers(searched, KeyWith((null, null)), new[] { (IReadOnlyList<BundleOffer>)new[] { offer } }, OneAdult);

            Assert.Equal("Fare: VLPL, Other services: Priority Baggage", Assert.Single(tiers).Flights[0][0].Inclusions);
            Assert.Equal("Fare: Economy Sale Fare", searched.Flights[0][0].Inclusions);
        }

        [Fact]
        public void A_sell_key_with_bundles_round_trips_and_a_plain_key_carries_none()
        {
            var key = KeyWith(("VLPL", new Dictionary<string, decimal> { ["ADT"] = 900 }));

            Assert.True(AirIndiaExpressSellKey.TryParse(key.Format(), out var parsed));
            Assert.Equal(("VLPL", 900m, true), (parsed.Journeys[0].BundleCode, parsed.Journeys[0].BundlePrices!["ADT"], parsed.Journeys[0].HasBundle));
            var plain = KeyWith((null, null)).Format();
            Assert.DoesNotContain("\"b\"", plain);
            Assert.DoesNotContain("\"bp\"", plain);
        }

        private static BundleOffer Offer(string code, string name, decimal price) =>
            new(code, name, $"{name} includes:\n\n• Priority Baggage\n", new Dictionary<string, decimal> { ["ADT"] = price, ["CHD"] = price });

        private static AirIndiaExpressSellKey KeyWith((string? Code, Dictionary<string, decimal>? Prices) bundle) => new()
        {
            Journeys = new List<AirIndiaExpressJourneySellKey> { new() { JourneyKey = "J314", FareAvailabilityKey = "F-EP", BundleCode = bundle.Code, BundlePrices = bundle.Prices } }
        };

        /// <summary>Two adults (10000 + 2000 tax) and a child (4000 + 1000 tax): 17000 in all.</summary>
        private static SearchResult Result(bool roundTrip = false) => new()
        {
            FlightGuId = "searched",
            // As every AIX search result: SearchResult's computed AliasAirlineCode reads it while the tier is copied.
            Airline = AirIndiaExpressConstants.CarrierCode,
            ValidatingAirline = AirIndiaExpressConstants.CarrierCode,
            FareType = roundTrip ? "Value-Value" : "Value",
            Flights = roundTrip
                ? new[] { new[] { Flight("314") }, new[] { Flight("317") } }
                : new[] { new[] { Flight("314") } },
            FareBreakdown = new[] { Row(PassengerType.Adult, 2, 10000, 2000), Row(PassengerType.Child, 1, 4000, 1000) },
            BaseFare = 14000,
            Tax = 3000,
            TotalFare = 17000,
            Price = new PriceAccounts { SupplierPrice = 17000, BaseFare = 14000, Tax = 3000, PublishedFare = 14000, SupBaseFare = 14000, SupBaseTax = 3000, SupplierCurrency = "INR" }
        };

        private static FlightInfo Flight(string number) => new() { FlightNumber = number, SegmentFareType = "Value" };

        private static Fare Row(PassengerType type, int count, double baseTotal, double tax) => new()
        {
            PassengerType = type,
            PassengerCount = count,
            BaseFare = baseTotal,
            TotalFare = baseTotal + tax,
            SupplierFare = baseTotal + tax,
            SupplierTax = tax,
            SupBaseFare = baseTotal,
            SupBaseTax = tax
        };
    }
}
