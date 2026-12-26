using System.Net;
using System.Reflection;
using BCommerce.Documents.Service;
using System.Text;
using Microsoft.Extensions.Logging;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>Answers queued responses in order (none left = no answer) and records every request it receives.</summary>
    internal sealed class FakeHttpHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _responses = new();

        public List<RecordedRequest> Requests { get; } = new();

        public FakeHttpHandler Enqueue(HttpStatusCode status, string body, string mediaType = "application/json")
        {
            _responses.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });
            return this;
        }

        /// <summary>The next request fails in transport (timeout, reset).</summary>
        public FakeHttpHandler EnqueueFailure(Exception failure)
        {
            _responses.Enqueue(() => throw failure);
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(
                request.RequestUri!.ToString(),
                request.Method.Method,
                body,
                request.Content?.Headers.ContentType?.MediaType,
                request.Headers.TryGetValues("Authorization", out var authorization) ? authorization.Single() : null));
            return _responses.Count == 0 ? throw new HttpRequestException("FakeHttpHandler: no response queued") : _responses.Dequeue()();
        }
    }

    internal sealed record RecordedRequest(string Uri, string Method, string? Body, string? MediaType, string? Authorization);

    /// <summary>Keeps every formatted log line, so tests can prove no secret reaches the log.</summary>
    internal sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception), exception));
    }

    /// <summary>Hands out clients over one fake handler.</summary>
    internal sealed class FixedFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public FixedFactory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    /// <summary>Records <c>WriteLog</c> calls; every other member returns a default.</summary>
    public class RecordingDocumentService : DispatchProxy
    {
        private List<(string, string, string)>? _writes;

        internal static IDocumentService Create(List<(string Bucket, string Path, string Content)> writes)
        {
            var proxy = Create<IDocumentService, RecordingDocumentService>();
            ((RecordingDocumentService)(object)proxy)._writes = writes;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IDocumentService.WriteLog) && args is { Length: >= 3 })
            {
                _writes!.Add(((string)args[0]!, (string)args[1]!, (string)args[2]!));
            }

            var returnType = targetMethod?.ReturnType;
            if (returnType == typeof(Task))
            {
                return Task.CompletedTask;
            }

            if (returnType is { IsGenericType: true } && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var resultType = returnType.GetGenericArguments()[0];
                var fromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType);
                return fromResult.Invoke(null, new[] { resultType.IsValueType ? Activator.CreateInstance(resultType) : null });
            }

            return returnType is { IsValueType: true } && returnType != typeof(void) ? Activator.CreateInstance(returnType) : null;
        }
    }
}
