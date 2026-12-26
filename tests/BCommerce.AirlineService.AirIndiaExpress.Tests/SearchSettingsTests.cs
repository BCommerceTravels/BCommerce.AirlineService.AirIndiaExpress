using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared.DTOs;
using Xunit;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class SearchSettingsTests
    {
        private static ProviderSessionData Session(string? currency = "inr", Dictionary<string, string>? config = null) =>
            new() { SupplierCurrency = currency!, SuppConfigList = config ?? new Dictionary<string, string>() };

        [Fact]
        public void No_supplier_currency_means_no_settings()
        {
            Assert.Null(AirIndiaExpressSearchSettings.From(Session(currency: " ")));
            Assert.Null(AirIndiaExpressSearchSettings.From(null));
        }

        [Fact]
        public void Defaults_are_the_retail_fares_of_spec_4_6_2()
        {
            var settings = AirIndiaExpressSearchSettings.From(Session())!;

            Assert.Equal("INR", settings.Currency);
            Assert.Equal(new[] { "R" }, settings.FareTypes);
            Assert.Equal(new[] { "EC", "EP", "NT", "FM", "BT" }, settings.ProductClasses);
            Assert.Null(settings.PromoCode);
            Assert.Empty(settings.BaggageByProductClass);
            Assert.Null(settings.ResultCount);
        }

        [Fact]
        public void Configured_values_are_read()
        {
            var settings = AirIndiaExpressSearchSettings.From(Session(config: new Dictionary<string, string>
            {
                ["FareTypes"] = " mc, R ,,R",
                ["ProductClasses"] = "fs,EC",
                ["PromoCode"] = " CRPPROMO ",
                ["BaggageByProductClass"] = "EC:15, lt : 0 Kg, bad, :7, HF:",
                ["showresultcount"] = "25"
            }))!;

            Assert.Equal(new[] { "MC", "R" }, settings.FareTypes);
            Assert.Equal(new[] { "FS", "EC" }, settings.ProductClasses);
            Assert.Equal("CRPPROMO", settings.PromoCode);
            Assert.Equal(2, settings.BaggageByProductClass.Count);
            Assert.Equal("15", settings.BaggageByProductClass["EC"]);
            Assert.Equal("0 Kg", settings.BaggageByProductClass["LT"]);
            Assert.Equal(25, settings.ResultCount);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-3")]
        [InlineData("ten")]
        public void A_result_count_that_is_not_positive_keeps_every_result(string value)
        {
            var settings = AirIndiaExpressSearchSettings.From(Session(config: new Dictionary<string, string> { ["showresultcount"] = value }))!;

            Assert.Null(settings.ResultCount);
        }

        [Theory]
        [InlineData("EC", "Economy Regular")]
        [InlineData("lt", "Economy Lite")]
        [InlineData("FM", "Economy Friends & Family")]
        [InlineData("HF", "Premium Flex")]
        [InlineData("CL", "CL")]
        [InlineData(null, "")]
        public void Product_class_names_come_from_spec_4_7(string? code, string name)
        {
            Assert.Equal(name, AirIndiaExpressProductClasses.Name(code));
        }
    }
}
