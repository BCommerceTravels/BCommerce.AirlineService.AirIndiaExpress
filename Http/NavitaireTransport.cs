using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BCommerce.AirlineService.AirIndiaExpress.Auth;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Http
{
    /// <summary>A dotREZ answer: its HTTP status and body, and how long it took.</summary>
    internal sealed record NavitaireAnswer(int StatusCode, string Body, long ElapsedMs)
    {
        internal bool IsSuccess => StatusCode is >= 200 and < 300;
    }

    /// <summary>
    /// Sends one dotREZ call: its own deadline, the masked request / answer archived ("{operation}Request" /
    /// "{operation}Response"), and no answer reported as <c>null</c>. A cancellation by the caller is passed on.
    /// </summary>
    internal sealed class NavitaireTransport
    {
        private const string JsonMediaType = "application/json";

        /// <summary>camelCase, case-insensitive reads; nulls are not sent (dotREZ treats a sent null as a value).</summary>
        internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private readonly HttpClient _httpClient;
        private readonly ILogger _logger;
        private readonly Func<string, string, Task> _archive;

        /// <param name="httpClient">The named client <see cref="AirIndiaExpressConstants.HttpClientName"/>.</param>
        /// <param name="logger">Structured log; never receives a token or a password.</param>
        /// <param name="archive">Writes an already-masked archive file: (name, content).</param>
        internal NavitaireTransport(HttpClient httpClient, ILogger logger, Func<string, string, Task> archive)
        {
            _httpClient = httpClient;
            _logger = logger;
            _archive = archive;
        }

        /// <summary>POSTs <paramref name="body"/> as JSON. Returns the answer, or null when none arrived by the deadline.</summary>
        internal async Task<NavitaireAnswer?> PostAsync(NavitaireCall call, string body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, call.Url)
            {
                Content = new StringContent(body, Encoding.UTF8, JsonMediaType)
            };
            return await SendAsync(request, call, body, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>PUTs <paramref name="body"/> as JSON (dotREZ updates a passenger with PUT). Null when no answer arrived.</summary>
        internal async Task<NavitaireAnswer?> PutAsync(NavitaireCall call, string body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, call.Url)
            {
                Content = new StringContent(body, Encoding.UTF8, JsonMediaType)
            };
            return await SendAsync(request, call, body, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>DELETEs with a JSON body (dotREZ's journey delete takes <c>{}</c>). Null when no answer arrived.</summary>
        internal async Task<NavitaireAnswer?> DeleteAsync(NavitaireCall call, string body, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, call.Url)
            {
                Content = new StringContent(body, Encoding.UTF8, JsonMediaType)
            };
            return await SendAsync(request, call, body, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>GETs <see cref="NavitaireCall.Url"/>. Returns the answer, or null when none arrived by the deadline.</summary>
        internal async Task<NavitaireAnswer?> GetAsync(NavitaireCall call, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, call.Url);
            return await SendAsync(request, call, null, cancellationToken).ConfigureAwait(false);
        }

        private async Task<NavitaireAnswer?> SendAsync(HttpRequestMessage request, NavitaireCall call, string? body, CancellationToken cancellationToken)
        {
            call.Session?.Authorize(request);
            await ArchiveAsync(call.Operation + "Request", AirIndiaExpressLogEntry.Request(request, body), call.SessionId).ConfigureAwait(false);

            var stopwatch = Stopwatch.StartNew();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(call.Timeout);
            try
            {
                using var response = await _httpClient.SendAsync(request, deadline.Token).ConfigureAwait(false);
                var responseBody = await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
                var elapsedMs = stopwatch.ElapsedMilliseconds;
                await ArchiveAsync(call.Operation + "Response", AirIndiaExpressLogEntry.Response(response, responseBody, elapsedMs), call.SessionId).ConfigureAwait(false);
                return new NavitaireAnswer((int)response.StatusCode, responseBody, elapsedMs);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                var elapsedMs = stopwatch.ElapsedMilliseconds;
                await ArchiveAsync(call.Operation + "Response", AirIndiaExpressLogEntry.NoResponse(request, ex, elapsedMs), call.SessionId).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    _logger.LogInformation("AIX {Operation} cancelled by the caller. ElapsedMs={ElapsedMs} SessionId={SessionId}", call.Operation, elapsedMs, call.SessionId);
                    throw;
                }

                _logger.LogWarning(ex, "AIX {Operation} got no answer. ElapsedMs={ElapsedMs} SessionId={SessionId}", call.Operation, elapsedMs, call.SessionId);
                return null;
            }
        }

        internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

        /// <summary>Reads a dotREZ envelope; throws <see cref="JsonException"/> on a body that is not one.</summary>
        internal static NavitaireEnvelope<T>? ReadEnvelope<T>(string body) => JsonSerializer.Deserialize<NavitaireEnvelope<T>>(body, JsonOptions);

        /// <summary>The first dotREZ error code in the answer, or null when there is none or the body is not JSON.</summary>
        internal static string? ReadErrorCode(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            try
            {
                var errors = ReadEnvelope<JsonElement>(body)?.Errors;
                return errors?.Select(error => error.Code).FirstOrDefault(code => !string.IsNullOrWhiteSpace(code));
            }
            catch (JsonException)
            {
                // An HTML error page or a proxy's text: there is no dotREZ code to report.
                return null;
            }
        }

        /// <summary>Best effort: a failed archive write is logged and never changes the call's outcome.</summary>
        private async Task ArchiveAsync(string name, string content, string? sessionId)
        {
            try
            {
                await _archive(name, content).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Boundary: the archive is an external store; whatever it throws must not change the call's outcome.
                _logger.LogWarning(ex, "AIX archive write failed. Name={Name} SessionId={SessionId}", name, sessionId);
            }
        }
    }

    /// <summary>What one dotREZ call is: where, with which session (none for login), under which name, and its deadline.</summary>
    internal sealed record NavitaireCall(string Url, NavitaireSession? Session, string Operation, TimeSpan Timeout, string? SessionId);
}
