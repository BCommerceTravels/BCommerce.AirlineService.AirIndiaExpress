using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using Xunit;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class SessionAndRedactionTests
    {
        private const string Token = "eyJ0ZXN0LXNlc3Npb24tdG9rZW4ifQ";

        [Fact]
        public void Authorize_sends_the_raw_token_and_replaces_an_earlier_value()
        {
            var session = new NavitaireSession(Token, TimeSpan.FromMinutes(15), DateTimeOffset.UtcNow);
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test/api/nsk/v1/booking");
            request.Headers.TryAddWithoutValidation("Authorization", "old");

            session.Authorize(request);

            Assert.Equal(new[] { Token }, request.Headers.GetValues("Authorization"));
        }

        [Fact]
        public void Session_text_hides_the_token()
        {
            var session = new NavitaireSession(Token, TimeSpan.FromMinutes(15), DateTimeOffset.UtcNow);

            Assert.DoesNotContain(Token, session.ToString());
        }

        [Theory]
        [InlineData("{\"credentials\":{\"username\":\"U\",\"password\":\"p\\\"w\",\"domain\":\"TOP\"}}", "{\"credentials\":{\"username\":\"U\",\"password\":\"***\",\"domain\":\"TOP\"}}")]
        [InlineData("{\"data\":{\"token\" : \"abc\",\"idleTimeoutInMinutes\":15}}", "{\"data\":{\"token\" : \"***\",\"idleTimeoutInMinutes\":15}}")]
        [InlineData("{\"Password\":\"x\",\"newPassword\":\"y\"}", "{\"Password\":\"***\",\"newPassword\":\"***\"}")]
        [InlineData("{\"errors\":[{\"code\":\"nsk-server:Credentials:Failed\"}]}", "{\"errors\":[{\"code\":\"nsk-server:Credentials:Failed\"}]}")]
        public void Json_credentials_are_masked_and_the_rest_kept(string json, string expected)
        {
            Assert.Equal(expected, SupplierLogRedactor.RedactJson(json));
        }

        [Theory]
        [InlineData("Authorization", "***")]
        [InlineData("cookie", "***")]
        [InlineData("Set-Cookie", "***")]
        [InlineData("Content-Type", "application/json")]
        public void Credential_headers_are_masked(string header, string expected)
        {
            Assert.Equal(expected, SupplierLogRedactor.MaskHeaderValue(header, new[] { header == "Content-Type" ? "application/json" : Token }));
        }
    }
}
