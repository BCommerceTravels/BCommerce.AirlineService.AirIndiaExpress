using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.Shared.DTOs;
using Xunit;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class AccountResolverTests
    {
        private const string BaseUrl = "https://dotrezapi.test.I5.navitaire.com";

        private static ProviderSessionData Session(string? baseUrl = BaseUrl, string? domain = "TOP", string? user = "APIUSER", string? password = "pw-1",
            string? legacyUser = null, string? legacyPassword = null)
        {
            var endpoints = new Dictionary<string, string>();
            if (baseUrl != null) endpoints["BaseUrl"] = baseUrl;
            var config = new Dictionary<string, string>();
            if (domain != null) config["DomainCode"] = domain;
            if (user != null) config["UserName"] = user;
            if (password != null) config["Password"] = password;
            return new ProviderSessionData { SuppEndPoints = endpoints, SuppConfigList = config, UserName = legacyUser!, Password = legacyPassword! };
        }

        [Fact]
        public void Complete_settings_give_an_account_with_trimmed_values()
        {
            var resolution = AirIndiaExpressAccountResolver.Resolve(Session(baseUrl: " " + BaseUrl + "/ ", domain: " TOP ", user: " APIUSER "));

            Assert.Empty(resolution.MissingSettings);
            Assert.NotNull(resolution.Account);
            Assert.Equal(BaseUrl, resolution.Account!.BaseUrl);
            Assert.Equal("TOP", resolution.Account.DomainCode);
            Assert.Equal("APIUSER", resolution.Account.UserName);
            Assert.Equal("pw-1", resolution.Account.Password);
        }

        [Theory]
        [InlineData("BaseUrl")]
        [InlineData("DomainCode")]
        [InlineData("UserName")]
        [InlineData("Password")]
        public void A_missing_setting_gives_no_account_and_is_named(string setting)
        {
            var session = Session(
                baseUrl: setting == "BaseUrl" ? " " : BaseUrl,
                domain: setting == "DomainCode" ? null : "TOP",
                user: setting == "UserName" ? "" : "APIUSER",
                password: setting == "Password" ? "" : "pw-1");

            var resolution = AirIndiaExpressAccountResolver.Resolve(session);

            Assert.Null(resolution.Account);
            Assert.Equal(new[] { setting }, resolution.MissingSettings);
        }

        [Fact]
        public void No_session_data_names_every_setting()
        {
            var resolution = AirIndiaExpressAccountResolver.Resolve(null);

            Assert.Null(resolution.Account);
            Assert.Equal(new[] { "BaseUrl", "DomainCode", "UserName", "Password" }, resolution.MissingSettings);
        }

        [Fact]
        public void Config_list_login_wins_over_legacy_columns_and_legacy_is_the_fallback()
        {
            var fromConfig = AirIndiaExpressAccountResolver.Resolve(Session(user: "CFG", password: "cfg-pw", legacyUser: "OLD", legacyPassword: "old-pw")).Account!;
            var fromLegacy = AirIndiaExpressAccountResolver.Resolve(Session(user: null, password: null, legacyUser: "OLD", legacyPassword: "old-pw")).Account!;

            Assert.Equal(("CFG", "cfg-pw"), (fromConfig.UserName, fromConfig.Password));
            Assert.Equal(("OLD", "old-pw"), (fromLegacy.UserName, fromLegacy.Password));
        }

        [Fact]
        public void A_password_with_spaces_is_kept_exactly()
        {
            var account = AirIndiaExpressAccountResolver.Resolve(Session(password: " p w ")).Account!;

            Assert.Equal(" p w ", account.Password);
        }

        [Fact]
        public void Account_text_and_memory_key_hold_no_credential()
        {
            var account = new AirIndiaExpressAccount(BaseUrl, "TOP", "APIUSER", "pw-secret");

            Assert.DoesNotContain("pw-secret", account.ToString());
            Assert.DoesNotContain("APIUSER", account.ToString());
            Assert.DoesNotContain("pw-secret", account.RejectedLoginKey);
            Assert.DoesNotContain("APIUSER", account.RejectedLoginKey);
            Assert.NotEqual(account.RejectedLoginKey, new AirIndiaExpressAccount(BaseUrl, "TOP", "APIUSER", "pw-other").RejectedLoginKey);
            Assert.NotEqual(account.RejectedLoginKey, new AirIndiaExpressAccount(BaseUrl, "EXT", "APIUSER", "pw-secret").RejectedLoginKey);
        }
    }
}
