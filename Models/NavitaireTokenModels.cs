using System.Text.Json.Serialization;

namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    /// <summary>Body of <c>POST api/nsk/v1/token</c>.</summary>
    internal sealed class NavitaireTokenRequest
    {
        [JsonPropertyName("credentials")]
        public NavitaireCredentials Credentials { get; init; } = new();
    }

    internal sealed class NavitaireCredentials
    {
        [JsonPropertyName("username")]
        public string Username { get; init; } = string.Empty;

        [JsonPropertyName("password")]
        public string Password { get; init; } = string.Empty;

        [JsonPropertyName("domain")]
        public string Domain { get; init; } = string.Empty;
    }

    /// <summary>dotREZ wraps every answer in <c>{ "data": ..., "errors": [...] }</c>.</summary>
    internal sealed class NavitaireEnvelope<T>
    {
        [JsonPropertyName("data")]
        public T? Data { get; init; }

        [JsonPropertyName("errors")]
        public List<NavitaireError>? Errors { get; init; }
    }

    internal sealed class NavitaireTokenData
    {
        [JsonPropertyName("token")]
        public string? Token { get; init; }

        [JsonPropertyName("idleTimeoutInMinutes")]
        public int? IdleTimeoutInMinutes { get; init; }
    }

    /// <summary>
    /// One dotREZ error, e.g. <c>nsk-server:Credentials:Failed</c>. Only <c>code</c> and <c>message</c> are read:
    /// <c>rawMessage</c> / <c>exception</c> exist on the test system only (debug mode).
    /// </summary>
    internal sealed class NavitaireError
    {
        [JsonPropertyName("code")]
        public string? Code { get; init; }

        [JsonPropertyName("message")]
        public string? Message { get; init; }
    }
}
