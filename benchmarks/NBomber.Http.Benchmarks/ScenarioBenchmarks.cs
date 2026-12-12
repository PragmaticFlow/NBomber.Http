using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NBomber.Http.Benchmarks.Infrastructure;
using NBomber.Http.CSharp;
using NBomberHttp = NBomber.Http.CSharp.Http;

namespace NBomber.Http.Benchmarks;

/// The user of the LoadTestingToolsBench scenario: a record set through its constructor,
/// with random bytes in Data (sent as base64).
public record BenchUser(int Id, string Name, string Email, byte[] Data);

public static class ScenarioData
{
    public const int UsersPerRequest = 20;

    /// The local build creates the requests from a Uri made once (an API added after 7.1.0-beta.0),
    /// the compared NuGet package from the URL string, as the scenario did before.
    public static HttpRequestMessage CreateRequest(string method, Uri uri) =>
#if NBOMBER_HTTP_PACKAGE
        NBomberHttp.CreateRequest(method, uri.OriginalString);
#else
        NBomberHttp.CreateRequest(method, uri);
#endif

    public static BenchUser[] CreateUsers(int dataSize) =>
        Enumerable.Range(1, UsersPerRequest)
            .Select(i => new BenchUser(i, $"User {i}", $"user{i}@example.com", RandomNumberGenerator.GetBytes(dataSize)))
            .ToArray();
}

/// The same work as one iteration of the LoadTestingToolsBench HTTP scenario:
/// POST 20 users (JSON body), then GET the users and deserialize them to BenchUser[].
/// Real HTTP/1.1 requests to an in-process Kestrel server on the loopback interface, with the client
/// that the scenario uses (Http.CreateDefaultClient with httpVersion 1.1 and gzip decompression),
/// so the handlers of the default client are included.
public class LoopbackScenarioBenchmarks
{
    [Params(0, 1024)]
    public int DataSize;

    WebApplication _app = null!;
    HttpClient _client = null!;
    BenchUser[] _users = null!;
    Uri _usersUri = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        _users = ScenarioData.CreateUsers(DataSize);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));

        _app = builder.Build();
        BenchUser[]? stored = null;
        _app.MapPost("/users", (BenchUser[] incoming) =>
        {
            Interlocked.CompareExchange(ref stored, incoming, null);
            return Results.Ok();
        });
        _app.MapGet("/users", () => Results.Ok(stored));
        await _app.StartAsync();

        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _usersUri = new Uri($"{address}/users");

        _client = NBomberHttp.CreateDefaultClient(
            pooledConnectionLifetime: Timeout.InfiniteTimeSpan,
            httpVersion: "1.1",
            automaticDecompression: DecompressionMethods.GZip);

        // stores the users and opens the connection before the measurements
        await PostAndGet();
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Benchmark]
    public Task<long> PostAndGet_DefaultClient() => PostAndGet();

    async Task<long> PostAndGet()
    {
        var post = await NBomberHttp.Send(_client, ScenarioData.CreateRequest("POST", _usersUri).WithJsonBody(_users, null));
        var get = await NBomberHttp.Send<BenchUser[]>(_client, ScenarioData.CreateRequest("GET", _usersUri));

        if (get.IsError || get.Payload.Value.Data?.Length != ScenarioData.UsersPerRequest)
            throw new InvalidOperationException($"unexpected response: {get.StatusCode} {get.Message}");

        return post.SizeBytes + get.SizeBytes;
    }
}

/// The scenario iteration of <see cref="LoopbackScenarioBenchmarks"/> without network I/O:
/// the HttpClient uses <see cref="StubHandler"/>, so only the overhead of HttpClient, NBomber.Http and JSON is measured.
/// The /users response is a stream with Content-Length that is not buffered yet, like a response from SocketsHttpHandler.
public class InMemoryScenarioBenchmarks
{
    static readonly Uri UsersUri = new($"{StubHandler.BaseUrl}/users");

    [Params(0, 1024)]
    public int DataSize;

    HttpClient _client = null!;
    BenchUser[] _users = null!;

    [GlobalSetup]
    public void Setup()
    {
        _users = ScenarioData.CreateUsers(DataSize);
        StubHandler.UsersBody = JsonSerializer.SerializeToUtf8Bytes(_users, JsonSerializerOptions.Web);
        _client = new HttpClient(new StubHandler());
    }

    [GlobalCleanup]
    public void Cleanup() => _client.Dispose();

    [Benchmark]
    public async Task<long> PostAndGet()
    {
        var post = await NBomberHttp.Send(_client, ScenarioData.CreateRequest("POST", UsersUri).WithJsonBody(_users, null));
        var get = await NBomberHttp.Send<BenchUser[]>(_client, ScenarioData.CreateRequest("GET", UsersUri));

        if (get.IsError || get.Payload.Value.Data?.Length != ScenarioData.UsersPerRequest)
            throw new InvalidOperationException($"unexpected response: {get.StatusCode} {get.Message}");

        return post.SizeBytes + get.SizeBytes;
    }
}
