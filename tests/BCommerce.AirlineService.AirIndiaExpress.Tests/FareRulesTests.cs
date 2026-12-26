using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class FareRulesTests
    {
        private static string Read(string dataJson)
        {
            using var document = JsonDocument.Parse(dataJson);
            return AirIndiaExpressFareRulesReader.ReadText(document.RootElement);
        }

        [Theory]
        [InlineData("\"Cancellation: INR 3000 before 2 hours.\"")]
        [InlineData("[\"Cancellation: INR 3000 before 2 hours.\"]")]
        [InlineData("{\"fareRuleText\":\"Cancellation: INR 3000 before 2 hours.\"}")]
        [InlineData("{\"fareRules\":[{\"fareKey\":\"MH5LRn4g\",\"ruleNumber\":\"INDM\",\"description\":\"Cancellation: INR 3000 before 2 hours.\"}]}")]
        [InlineData("{\"rules\":[\"Cancellation: INR 3000 before 2 hours.\"]}")]
        public void Rule_text_is_found_in_each_likely_shape(string data)
        {
            Assert.Equal("Cancellation: INR 3000 before 2 hours.", Read(data));
        }

        [Fact]
        public void Keys_codes_and_other_values_are_not_rule_text()
        {
            Assert.Equal(string.Empty, Read("{\"fareKey\":\"MH5LRn4g\",\"ruleCode\":\"INDM\",\"ruleNumber\":\"INDM\",\"fareBasisCode\":\"KF1M15\",\"carrierCode\":\"I5\",\"amount\":10}"));
        }

        [Fact]
        public void Several_parts_are_kept_once_each_in_order()
        {
            Assert.Equal("Change: INR 2250\n\nCancellation: INR 3000", Read("{\"ruleText\":[\"Change: INR 2250\",\"Cancellation: INR 3000\",\"Change: INR 2250\"]}"));
        }

        [Fact]
        public void Html_is_reduced_to_plain_text()
        {
            Assert.Equal("Change fee\nINR 2,250 & GST", Read("\"<p><b>Change fee</b></p>INR 2,250 &amp; GST<br/>\""));
        }

        [Fact]
        public void Empty_answers_hold_no_text()
        {
            Assert.Equal(string.Empty, Read("{}"));
            Assert.Equal(string.Empty, Read("[]"));
            Assert.Equal(string.Empty, Read("\"   \""));
        }

        [Fact]
        public void The_rule_is_drawn_for_the_journey_with_every_value_encoded()
        {
            var group = new[]
            {
                new FlightInfo { Origin = Airport("DEL"), Destination = Airport("PNQ"), SegmentFareType = "Economy Regular" },
                new FlightInfo { Origin = Airport("PNQ"), Destination = Airport("BLR") }
            };

            var rule = AirIndiaExpressFareRulesMapper.Map(group, "Fee <b>3000</b> & GST");

            Assert.Equal(("DEL", "BLR", "I5"), (rule.Origin, rule.Destination, rule.Airline));
            Assert.Contains("DEL-BLR", rule.FareRuleDetail);
            Assert.Contains("Economy Regular", rule.FareRuleDetail);
            Assert.Contains("Fee &lt;b&gt;3000&lt;/b&gt; &amp; GST", rule.FareRuleDetail);
            Assert.DoesNotContain("<b>3000", rule.FareRuleDetail);
        }
    }
}
