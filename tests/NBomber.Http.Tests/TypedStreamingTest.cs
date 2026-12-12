using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NBomber.Http.CSharp;

namespace NBomber.Http.Tests;

/// <summary>
/// The typed send streams the body of a 2xx response into the deserializer (with ResponseHeadersRead and a counting stream)
/// instead of buffering it. A raw TCP server returns exact bytes, so the reported size can be compared with the wire.
/// </summary>
public class TypedStreamingTest
{
    public record Item(int Id, string Name);

    const string ItemJson = """{"id":7,"name":"anton"}""";

    [Fact]
    public async Task Content_length_body_is_deserialized_and_counted_exactly()
    {
        var raw = Response("200 OK", ("Content-Type", "application/json; charset=utf-8"), ("Content-Length", ItemJson.Length.ToString())) + ItemJson;

        var (response, rawRequest) = await SendTyped<Item>(raw);

        Assert.False(response.IsError);
        Assert.Equal(new Item(7, "anton"), response.Payload.Value.Data);
        Assert.Equal(rawRequest.Length + raw.Length, response.SizeBytes);
    }

    [Fact]
    public async Task Chunked_body_is_deserialized_and_counted()
    {
        var raw = Response("200 OK", ("Content-Type", "application/json"), ("Transfer-Encoding", "chunked")) + Chunked(ItemJson);

        var (response, rawRequest) = await SendTyped<Item>(raw);

        Assert.False(response.IsError);
        Assert.Equal(new Item(7, "anton"), response.Payload.Value.Data);
        // the chunked framing isn't counted, only the payload
        Assert.Equal(rawRequest.Length + raw.Length - ChunkedFraming(ItemJson), response.SizeBytes);
    }

    [Fact]
    public async Task Empty_chunked_body_is_ok_with_default_data()
    {
        var raw = Response("200 OK", ("Content-Type", "application/json"), ("Transfer-Encoding", "chunked")) + "0\r\n\r\n";

        var (response, rawRequest) = await SendTyped<Item>(raw);

        Assert.False(response.IsError);
        Assert.Null(response.Payload.Value.Data);
        Assert.Equal(rawRequest.Length + raw.Length - "0\r\n\r\n".Length, response.SizeBytes);
    }

    [Fact]
    public async Task Invalid_json_fails_and_the_whole_body_is_counted()
    {
        const string body = """{"id":"not a number","name":"anton","padding":"0123456789"}""";
        var raw = Response("200 OK", ("Content-Type", "application/json"), ("Transfer-Encoding", "chunked")) + Chunked(body);

        var (response, rawRequest) = await SendTyped<Item>(raw);

        Assert.True(response.IsError);
        Assert.Equal("OK", response.StatusCode);
        Assert.StartsWith("JSON deserialization failed", response.Message);
        Assert.Equal(rawRequest.Length + raw.Length - ChunkedFraming(body), response.SizeBytes);
    }

    [Fact]
    public async Task Non_success_body_is_buffered_and_still_readable()
    {
        const string body = "something went wrong";
        var raw = Response("500 Internal Server Error", ("Content-Type", "text/plain"), ("Transfer-Encoding", "chunked")) + Chunked(body);

        var (response, rawRequest) = await SendTyped<Item>(raw);

        Assert.True(response.IsError);
        Assert.Equal(body, await response.Payload.Value.Response.Content.ReadAsStringAsync());
        Assert.Equal(rawRequest.Length + raw.Length - ChunkedFraming(body), response.SizeBytes);
    }

    [Fact]
    public async Task Non_utf8_charset_is_deserialized_on_the_buffered_path()
    {
        // "é" is one byte (0xE9) in iso-8859-1: a UTF-8 reader would fail on it
        const string json = """{"id":7,"name":"andré"}""";
        var bodyBytes = Encoding.Latin1.GetBytes(json);
        var head = Response("200 OK", ("Content-Type", "application/json; charset=iso-8859-1"), ("Content-Length", bodyBytes.Length.ToString()));
        var raw = Encoding.ASCII.GetBytes(head).Concat(bodyBytes).ToArray();

        var (response, rawRequest) = await SendTyped<Item>(raw);

        Assert.False(response.IsError);
        Assert.Equal(new Item(7, "andré"), response.Payload.Value.Data);
        Assert.Equal(rawRequest.Length + raw.Length, response.SizeBytes);
    }

    [Fact]
    public async Task Gzip_chunked_body_is_counted_with_its_compressed_size()
    {
        var compressed = Gzip(ItemJson);
        var head = Response("200 OK", ("Content-Type", "application/json"), ("Content-Encoding", "gzip"), ("Transfer-Encoding", "chunked"));
        var chunkHead = Encoding.ASCII.GetBytes($"{compressed.Length:x}\r\n");
        var chunkTail = Encoding.ASCII.GetBytes("\r\n0\r\n\r\n");
        var raw = Encoding.ASCII.GetBytes(head).Concat(chunkHead).Concat(compressed).Concat(chunkTail).ToArray();

        using var client = NBomber.Http.CSharp.Http.CreateDefaultClient(automaticDecompression: DecompressionMethods.GZip);
        var (response, rawRequest) = await SendTyped<Item>(raw, client);

        Assert.False(response.IsError);
        Assert.Equal(new Item(7, "anton"), response.Payload.Value.Data);
        Assert.Equal(rawRequest.Length + raw.Length - chunkHead.Length - chunkTail.Length, response.SizeBytes);
    }

    static string Response(string status, params (string Name, string Value)[] headers) =>
        $"HTTP/1.1 {status}\r\n" + string.Concat(headers.Select(h => $"{h.Name}: {h.Value}\r\n")) + "\r\n";

    static string Chunked(string body) => $"{Encoding.UTF8.GetByteCount(body):x}\r\n{body}\r\n0\r\n\r\n";

    static int ChunkedFraming(string body) => Chunked(body).Length - Encoding.UTF8.GetByteCount(body);

    static byte[] Gzip(string text)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
            gzip.Write(Encoding.UTF8.GetBytes(text));
        return output.ToArray();
    }

    static Task<(NBomber.Contracts.Response<HttpResponse<T>>, byte[])> SendTyped<T>(string rawResponse) =>
        SendTyped<T>(Encoding.UTF8.GetBytes(rawResponse));

    static async Task<(NBomber.Contracts.Response<HttpResponse<T>>, byte[])> SendTyped<T>(byte[] rawResponse, HttpClient? client = null)
    {
        using var server = new RawServer();
        using var ownClient = client is null ? new HttpClient() : null;

        var serverTask = server.HandleOneRequest(rawResponse);
        var request = NBomber.Http.CSharp.Http.CreateRequest("GET", $"{server.Url}/items");
        var response = await (client ?? ownClient!).SendRequest<T>(request);
        var rawRequest = await serverTask;

        return (response, rawRequest);
    }

    sealed class RawServer : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public RawServer() => _listener.Start();

        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

        /// Receives one request without a body, sends the raw response and returns the raw request bytes.
        public async Task<byte[]> HandleOneRequest(byte[] rawResponse)
        {
            using var socket = await _listener.AcceptTcpClientAsync();
            var stream = socket.GetStream();
            var received = new List<byte>();
            var buffer = new byte[4096];

            while (Encoding.Latin1.GetString(received.ToArray()).IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
            {
                var count = await stream.ReadAsync(buffer);
                if (count == 0) break;
                received.AddRange(buffer.Take(count));
            }

            await stream.WriteAsync(rawResponse);
            return received.ToArray();
        }

        public void Dispose() => _listener.Stop();
    }
}
