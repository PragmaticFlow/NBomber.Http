using System.Net;
using System.Text;
using NBomber.Http.CSharp;
using NBomberHttp = NBomber.Http.CSharp.Http;

namespace NBomber.Http.Tests;

/// Unit checks of the size calculation parts that the raw-wire tests (HttpSizeTest) can't reach,
/// for example IPv6 and IDN hosts.
public class SizeUnitTest
{
    [Theory]
    [InlineData("http://localhost:5000/a", "localhost:5000")]
    [InlineData("http://[::1]:8080/a", "[::1]:8080")]
    [InlineData("http://example.com/a", "example.com")]
    [InlineData("http://example.com:80/a", "example.com")]
    [InlineData("https://example.com:8443/a", "example.com:8443")]
    // the IDN host is sent in its punycode form
    [InlineData("https://bücher.example/a", "xn--bcher-kva.example")]
    public void Host_header_is_counted_as_the_handler_sends_it(string url, string expectedHost)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        var expected = $"GET /a HTTP/1.1\r\nHost: {expectedHost}\r\n\r\n";

        Assert.Equal(Encoding.ASCII.GetByteCount(expected), HttpImpl.calcRequestSize(request));
    }

    [Fact]
    public void Status_code_names_are_the_same_as_ToString()
    {
        for (var code = 0; code < 700; code++)
            Assert.Equal(((HttpStatusCode)code).ToString(), HttpImpl.statusCodeToString((HttpStatusCode)code));
    }

    [Fact]
    public void WithJsonBody_sets_a_utf8_json_content_type()
    {
        using var request = NBomberHttp.CreateRequest("POST", "http://localhost:5000/").WithJsonBody(new { id = 1 });

        var contentType = request.Content!.Headers.ContentType!;
        Assert.Equal("application/json", contentType.MediaType);
        Assert.Equal("utf-8", contentType.CharSet);
        Assert.Equal("application/json; charset=utf-8", request.Content.Headers.GetValues("Content-Type").Single());
    }
}
