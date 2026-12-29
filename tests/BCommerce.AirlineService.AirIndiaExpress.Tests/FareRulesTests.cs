using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class FareRulesTests
    {
        private static string Read(string? data, string? name = "EP") =>
            AirIndiaExpressFareRulesReader.ReadText(new NavitaireResourceSetting { Name = name, Data = data });

        [Fact]
        public void The_sample_answer_text_is_read_with_its_line_breaks()
        {
            var text = Read("Corporate Value (Product Class - SM)  \r\n____\r\n\r\nHand Baggage: 7 Kg\r\nInfant Check-In Baggage: 10 Kg\r\n", "SM");

            Assert.Equal("Corporate Value (Product Class - SM)  \n____\n\nHand Baggage: 7 Kg\nInfant Check-In Baggage: 10 Kg", text);
        }

        [Fact]
        public void Runs_of_blank_lines_become_one_paragraph_break()
        {
            Assert.Equal("Change: INR 2250\n\nCancellation: INR 3000", Read("Change: INR 2250\r\n\r\n\r\n\r\nCancellation: INR 3000"));
        }

        [Fact]
        public void Html_is_reduced_to_plain_text()
        {
            Assert.Equal("Change fee\nINR 2,250 & GST", Read("<p><b>Change fee</b></p>INR 2,250 &amp; GST<br/>"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\r\n\r\n")]
        public void Empty_answers_hold_no_text(string? data)
        {
            Assert.Equal(string.Empty, Read(data));
        }

        [Fact]
        public void No_answer_holds_no_text()
        {
            Assert.Equal(string.Empty, AirIndiaExpressFareRulesReader.ReadText(null));
        }

        [Theory]
        [InlineData("EP", "EP")]
        [InlineData(" ep ", "EP")]
        [InlineData("SM", "SM")]
        [InlineData("CL", "CL")]
        [InlineData("AB12", "AB12")]
        [InlineData("ABCDE", null)]
        [InlineData("E/P", null)]
        [InlineData("E P", null)]
        [InlineData("../EP", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        [InlineData("Économie", null)]
        public void Only_a_short_letter_or_digit_class_is_a_code(string? productClass, string? expected)
        {
            Assert.Equal(expected, AirIndiaExpressProductClasses.CodeOf(productClass));
        }

        [Theory]
        [InlineData("Economy Sale Fare", "EP")]
        [InlineData("economy regular", "EC")]
        [InlineData("SME", "SM")]
        [InlineData("Economy Friends & Family", "FM")]
        [InlineData("CL", "CL")]
        [InlineData("Xtra Pack", null)]
        [InlineData("Value Pack", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void A_shown_fare_type_reads_back_to_its_class(string? shown, string? expected)
        {
            Assert.Equal(expected, AirIndiaExpressProductClasses.CodeOfName(shown));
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
