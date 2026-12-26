using System.Net;
using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class AuthClientTests
    {
        private const string BaseUrl = "https://dotrezapi.test.I5.navitaire.com";
        private const string UserName = "APIUSER";
        private const string Password = "s3cret-pw";
        private const string Token = "eyJ0ZXN0LXNlc3Npb24tdG9rZW4ifQ";
        private const string LoginOk = "{\"data\":{\"token\":\"" + Token + "\",\"idleTimeoutInMinutes\":15}}";

        private static string Refusal(string code) =>
            "{\"errors\":[{\"id\":\"a357be68\",\"code\":\"" + code + "\",\"message\":\"" + code + "\",\"type\":\"Error\",\"rawMessage\":\"raw\"}],\"data\":null}";

        private readonly FakeHttpHandler _handler = new();
        private readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private readonly RecordingLogger _logger = new();
        private readonly List<(string Name, string Content)> _archived = new();

        private AirIndiaExpressAuthClient Client(Func<string, string, Task>? archive = null) =>
            new(new NavitaireTransport(new HttpClient(_handler), _logger, archive ?? ((name, content) => { _archived.Add((name, content)); return Task.CompletedTask; })),
                _cache, _logger);

        private static AirIndiaExpressAccount Account(string password = Password) => new(BaseUrl + "/", "TOP", UserName, password);

        [Fact]
        public async Task Login_posts_credentials_and_returns_a_session()
        {
            _handler.Enqueue(HttpStatusCode.Created, LoginOk);

            var result = await Client().LoginAsync(Account(), "session-1", CancellationToken.None);

            Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
            Assert.Equal(Token, result.Session!.Token);
            Assert.Equal(TimeSpan.FromMinutes(15), result.Session.IdleTimeout);
            Assert.Null(result.ErrorCode);
            var sent = Assert.Single(_handler.Requests);
            Assert.Equal("POST", sent.Method);
            // Uri lower-cases the host (I5 -> i5); host names are case-insensitive, the path is not.
            Assert.Equal(BaseUrl + "/api/nsk/v1/token", sent.Uri, ignoreCase: true);
            Assert.EndsWith("/api/nsk/v1/token", sent.Uri, StringComparison.Ordinal);
            Assert.Equal("application/json", sent.MediaType);
            using var body = JsonDocument.Parse(sent.Body!);
            var credentials = body.RootElement.GetProperty("credentials");
            Assert.Equal(UserName, credentials.GetProperty("username").GetString());
            Assert.Equal(Password, credentials.GetProperty("password").GetString());
            Assert.Equal("TOP", credentials.GetProperty("domain").GetString());
        }

        [Theory]
        [InlineData("{\"data\":{\"token\":\"" + Token + "\"}}")]
        [InlineData("{\"data\":{\"token\":\"" + Token + "\",\"idleTimeoutInMinutes\":0}}")]
        public async Task Missing_idle_timeout_defaults_to_15_minutes(string answer)
        {
            _handler.Enqueue(HttpStatusCode.OK, answer);

            var result = await Client().LoginAsync(Account(), "session-1", CancellationToken.None);

            Assert.Equal(TimeSpan.FromMinutes(15), result.Session!.IdleTimeout);
        }

        [Fact]
        public async Task Every_login_opens_a_new_session()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, LoginOk);

            await Client().LoginAsync(Account(), "s-1", CancellationToken.None);
            await Client().LoginAsync(Account(), "s-2", CancellationToken.None);

            Assert.Equal(2, _handler.Requests.Count);
        }

        [Theory]
        [InlineData("nsk-server:Credentials:Failed")]
        [InlineData("nsk-server:AgentNotActive")]
        [InlineData("nsk-server:AgentNotFound")]
        public async Task A_refused_login_is_remembered_and_not_sent_again(string code)
        {
            _handler.Enqueue(HttpStatusCode.BadRequest, Refusal(code));

            var first = await Client().LoginAsync(Account(), "s-1", CancellationToken.None);
            var second = await Client().LoginAsync(Account(), "s-2", CancellationToken.None);

            Assert.Equal((LoginOutcome.Rejected, code, 400, false), (first.Outcome, first.ErrorCode, first.StatusCode, first.FromMemory));
            Assert.Equal((LoginOutcome.Rejected, code, (int?)null, true), (second.Outcome, second.ErrorCode, second.StatusCode, second.FromMemory));
            Assert.Single(_handler.Requests);
        }

        [Fact]
        public async Task A_corrected_password_is_tried_at_once()
        {
            _handler.Enqueue(HttpStatusCode.BadRequest, Refusal("nsk-server:Credentials:Failed")).Enqueue(HttpStatusCode.OK, LoginOk);

            await Client().LoginAsync(Account("old-pw"), "s-1", CancellationToken.None);
            var result = await Client().LoginAsync(Account("new-pw"), "s-2", CancellationToken.None);

            Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
            Assert.Equal(2, _handler.Requests.Count);
        }

        [Theory]
        [InlineData(HttpStatusCode.InternalServerError, "{\"errors\":[{\"code\":\"nsk-server:Unexpected\"}]}", "nsk-server:Unexpected")]
        [InlineData(HttpStatusCode.ServiceUnavailable, "", "Http503")]
        [InlineData(HttpStatusCode.TooManyRequests, "{\"errors\":[{\"code\":\"nsk:Throttled\"}]}", "nsk:Throttled")]
        [InlineData(HttpStatusCode.RequestTimeout, "{\"errors\":[{\"code\":\"nsk:Timeout\"}]}", "nsk:Timeout")]
        [InlineData(HttpStatusCode.BadRequest, "<html>gateway error</html>", "Http400")]
        [InlineData(HttpStatusCode.Forbidden, "{\"errors\":[]}", "Http403")]
        public async Task A_failure_that_is_not_a_refusal_is_unavailable_and_not_remembered(HttpStatusCode status, string body, string expectedCode)
        {
            _handler.Enqueue(status, body).Enqueue(HttpStatusCode.OK, LoginOk);

            var first = await Client().LoginAsync(Account(), "s-1", CancellationToken.None);
            var second = await Client().LoginAsync(Account(), "s-2", CancellationToken.None);

            Assert.Equal((LoginOutcome.Unavailable, expectedCode, (int?)(int)status), (first.Outcome, first.ErrorCode, first.StatusCode));
            Assert.Equal(LoginOutcome.Succeeded, second.Outcome);
            Assert.Equal(2, _handler.Requests.Count);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{\"data\":null}")]
        [InlineData("{\"data\":{\"token\":\" \"}}")]
        public async Task A_success_answer_without_a_readable_token_is_unavailable(string answer)
        {
            _handler.Enqueue(HttpStatusCode.OK, answer);

            var result = await Client().LoginAsync(Account(), "s-1", CancellationToken.None);

            Assert.Equal((LoginOutcome.Unavailable, LoginResult.UnreadableResponseCode), (result.Outcome, result.ErrorCode));
            Assert.Null(result.Session);
        }

        [Fact]
        public async Task No_answer_is_unavailable_and_archived_as_no_response()
        {
            _handler.EnqueueFailure(new HttpRequestException("connection reset"));

            var result = await Client().LoginAsync(Account(), "s-1", CancellationToken.None);

            Assert.Equal((LoginOutcome.Unavailable, LoginResult.NoResponseCode), (result.Outcome, result.ErrorCode));
            Assert.Contains("no response (HttpRequestException", _archived.Single(a => a.Name == "AuthResponse").Content);
        }

        [Fact]
        public async Task A_deadline_without_caller_cancellation_is_unavailable()
        {
            _handler.EnqueueFailure(new TaskCanceledException("deadline"));

            var result = await Client().LoginAsync(Account(), "s-1", CancellationToken.None);

            Assert.Equal((LoginOutcome.Unavailable, LoginResult.NoResponseCode), (result.Outcome, result.ErrorCode));
        }

        [Fact]
        public async Task Caller_cancellation_is_passed_on()
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client().LoginAsync(Account(), "s-1", cancelled.Token));
            Assert.Empty(_handler.Requests);
        }

        [Fact]
        public async Task Archive_copies_are_masked_and_the_logs_hold_no_secret()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk);

            await Client().LoginAsync(Account(), "s-1", CancellationToken.None);

            Assert.Equal(new[] { "AuthRequest", "AuthResponse" }, _archived.Select(a => a.Name));
            Assert.All(_archived, a =>
            {
                Assert.DoesNotContain(Password, a.Content);
                Assert.DoesNotContain(Token, a.Content);
            });
            Assert.Contains("\"password\":\"***\"", _archived[0].Content);
            Assert.Contains("\"token\":\"***\"", _archived[1].Content);
            Assert.All(_logger.Entries, e =>
            {
                Assert.DoesNotContain(Password, e.Message);
                Assert.DoesNotContain(Token, e.Message);
                Assert.DoesNotContain(UserName, e.Message);
            });
        }

        [Fact]
        public async Task A_failing_archive_never_fails_the_login()
        {
            _handler.Enqueue(HttpStatusCode.OK, LoginOk);

            var result = await Client((_, _) => throw new IOException("store down")).LoginAsync(Account(), "s-1", CancellationToken.None);

            Assert.Equal(LoginOutcome.Succeeded, result.Outcome);
            Assert.Equal(2, _logger.Entries.Count(e => e.Message.StartsWith("AIX archive write failed")));
        }
    }
}
