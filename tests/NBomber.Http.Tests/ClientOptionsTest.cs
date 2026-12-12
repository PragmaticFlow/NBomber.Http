using System.Net;
using System.Net.Sockets;
using System.Text;
using NBomber.Http.CSharp;
using NBomberHttp = NBomber.Http.CSharp.Http;

namespace NBomber.Http.Tests;

public class ClientOptionsTest
{
    [Fact]
    public void CreateRequest_with_uri_keeps_the_uri_and_uses_the_static_method()
    {
        var uri = new Uri("http://localhost:5000/api/users");

        var request = NBomberHttp.CreateRequest("GET", uri);

        Assert.Same(uri, request.RequestUri);
        Assert.Same(HttpMethod.Get, request.Method);
    }

    [Fact]
    public void CreateRequest_with_url_uses_the_static_method_for_known_methods()
    {
        Assert.Same(HttpMethod.Post, NBomberHttp.CreateRequest("POST", "http://localhost:5000/").Method);
        Assert.Equal("PURGE", NBomberHttp.CreateRequest("PURGE", "http://localhost:5000/").Method.Method);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Found)]
    public async Task AllowAutoRedirect_controls_whether_redirects_are_followed(bool allowAutoRedirect, HttpStatusCode expected)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

        // the first request gets a redirect to /target, the next one (if it comes) gets 200
        var server = Task.Run(async () =>
        {
            await Respond(listener, $"HTTP/1.1 302 Found\r\nLocation: {url}/target\r\nContent-Length: 0\r\n\r\n");
            if (allowAutoRedirect)
                await Respond(listener, "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok");
        });

        using var client = NBomberHttp.CreateDefaultClient(httpVersion: "1.1", allowAutoRedirect: allowAutoRedirect);
        var response = await client.SendRequest(NBomberHttp.CreateRequest("GET", $"{url}/start"));
        await server;
        listener.Stop();

        Assert.Equal(expected, response.Payload.Value.StatusCode);
    }

    /// Accepts one connection, reads one request head, sends the response and closes the connection.
    static async Task Respond(TcpListener listener, string rawResponse)
    {
        using var socket = await listener.AcceptTcpClientAsync();
        var stream = socket.GetStream();
        var received = new StringBuilder();
        var buffer = new byte[4096];

        while (!received.ToString().Contains("\r\n\r\n"))
        {
            var count = await stream.ReadAsync(buffer);
            if (count == 0) break;
            received.Append(Encoding.Latin1.GetString(buffer, 0, count));
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(rawResponse));
    }
}
