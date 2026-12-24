using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Sputnik;

// Keep the original HttpClient call sites, timeouts and error handling. Network
// I/O happens on a worker thread and cancellation also interrupts a blocked read.
internal sealed class LegacyHttpHandler(int redirects = 0, int limit = 16_000_000, bool prefixOnly = false) : HttpMessageHandler
{
    private sealed record Response(int Status, string Url, string ContentType, string[]? OAuthScopes);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var data = request.Content is null ? new byte[0] : await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        return await TaskEx.Run(() => Send(request, data, token), token).ConfigureAwait(false);
    }

    private HttpResponseMessage Send(HttpRequestMessage request, byte[] data, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => new[] { string.Join(", ", h.Value) });
            if (request.Content?.Headers.ContentType is { } type)
                headers["Content-Type"] = new[] { type.ToString() };
            using var transport = new NativeTransport();
            using var cancellation = token.Register(transport.Cancel);
            using var upload = new MemoryStream(data, false);
            var head = transport.Call<Response>(new
            {
                op = "http", method = request.Method.Method, url = request.RequestUri.AbsoluteUri,
                headers, redirects, length = data.Length
            }, upload);
            using var body = transport.Body(prefixOnly ? long.MaxValue : limit);
            using var bytes = new MemoryStream();
            byte[] buffer = new byte[32768];
            while (true)
            {
                int size = prefixOnly ? Math.Min(buffer.Length, limit - (int)bytes.Length) : buffer.Length;
                if (size == 0) { transport.Cancel(); break; }
                int n = body.Read(buffer, 0, size);
                if (n == 0) break;
                bytes.Write(buffer, 0, n);
            }
            token.ThrowIfCancellationRequested();
            var content = new ByteArrayContent(bytes.GetBuffer(), 0, checked((int)bytes.Length));
            if (MediaTypeHeaderValue.TryParse(head.ContentType, out var media)) content.Headers.ContentType = media;
            request.RequestUri = new Uri(head.Url);
            var response = new HttpResponseMessage((HttpStatusCode)head.Status) { RequestMessage = request, Content = content };
            // GitHubSettings.CreateRepo distinguishes classic tokens from fine-grained
            // tokens by the presence of this header, even when its value is empty.
            if (head.OAuthScopes is not null) response.Headers.TryAddWithoutValidation("X-OAuth-Scopes", head.OAuthScopes);
            return response;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            token.ThrowIfCancellationRequested();
            throw new HttpRequestException(e.Message, e);
        }
    }
}
