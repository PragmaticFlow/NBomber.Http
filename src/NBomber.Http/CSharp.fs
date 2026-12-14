namespace NBomber.Http.CSharp

open System
open System.Net
open System.Net.Http
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open System.Text.Json
open System.Threading
open Serilog
open NBomber.Http

/// Provides helper methods for working with HTTP client.
type Http =

    /// Gets or sets the default JSON serializer options for request and response bodies.
    /// The default value: <see cref="JsonSerializerOptions.Web"/>.
    static member GlobalJsonSerializerOptions
        with get() = NBomber.Http.FSharp.Http.GlobalJsonSerializerOptions
        and set(v) = NBomber.Http.FSharp.Http.GlobalJsonSerializerOptions <- v

#if NET8_0_OR_GREATER
    /// <summary>
    /// Creates an <see cref="HttpClient"/> configured for load tests.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client/connections">Documentation link</see>
    /// All parameters are optional, for example: <c>Http.CreateDefaultClient(httpVersion: "1.1")</c>.
    /// </summary>
    /// <param name="maxConnectionsPerServer">The maximum number of connections the client opens to one server. The default value: 5000.</param>
    /// <param name="pooledConnectionLifetime">
    /// How long a connection stays open before the client replaces it with a new one. The default value: 3 minutes.
    /// A new connection resolves DNS again, so a smaller value finds DNS changes (for example, a failover) faster,
    /// but the client opens more connections.
    /// </param>
    /// <param name="dnsSelection">
    /// Defines which IP address a new connection uses when the host name resolves to several addresses.
    /// The default value: <see cref="DnsSelection.Random"/>.
    /// <c>Random</c> and <c>RoundRobin</c> spread connections over all addresses.
    /// <c>Default</c> keeps the .NET behavior: all connections usually go to the first address.
    /// </param>
    /// <param name="httpVersion">
    /// The HTTP version the client uses: "1.1", "2.0" or "3.0". The default value: "2.0".
    /// With the default, requests to <c>https</c> URLs use HTTP/2 if the server supports it.
    /// Requests to <c>http</c> URLs, and to servers without HTTP/2, use HTTP/1.1.
    /// To change how the client falls back to another version, use <paramref name="versionPolicy"/>.
    /// To use a different version for one request, set it with <c>WithVersion</c>: the request version has priority.
    /// If null, the client keeps the version of each request (HTTP/1.1 if the request does not set one).
    /// </param>
    /// <param name="versionPolicy">
    /// Defines what the client does if the server does not support <paramref name="httpVersion"/>.
    /// The default value: <see cref="HttpVersionPolicy.RequestVersionOrLower"/>.
    /// - <c>RequestVersionOrLower</c>: uses a lower version.
    /// - <c>RequestVersionExact</c>: the request fails. Use it to send HTTP/2 to <c>http</c> URLs (h2c).
    /// - <c>RequestVersionOrHigher</c>: uses <paramref name="httpVersion"/> or a higher version.
    /// </param>
    /// <param name="automaticDecompression">
    /// Defines which compressed responses the client decompresses: <c>GZip</c>, <c>Brotli</c> or both. The default value: <see cref="DecompressionMethods.None"/> (no decompression).
    /// When set, the client asks the server for compressed responses and decompresses them, so you can read the body as text or JSON.
    /// The reported data size is the compressed size, as received over the network.
    /// <c>Deflate</c> is not supported.
    /// </param>
    /// <param name="requestTimeout">
    /// How long the client waits for a response before the request fails. The default value: 1 minute.
    /// Use <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to disable it.
    /// </param>
    /// <param name="allowAutoRedirect">
    /// Defines whether the client follows redirects (3xx responses). The default value: true.
    /// Set it to false to get the redirect response itself.
    /// </param>
    /// <returns>A configured <see cref="HttpClient"/>.</returns>
    /// <remarks>
    /// Idle connections close after 1.5 minutes.
    /// For HTTP/2, the client opens a new connection when a connection reaches the server's stream limit, so requests do not wait.
    /// </remarks>
    static member CreateDefaultClient([<Optional;DefaultParameterValue(5000)>] maxConnectionsPerServer: int,
                                      [<Optional>] pooledConnectionLifetime: Nullable<TimeSpan>,
                                      [<Optional;DefaultParameterValue(DnsSelection.Random)>] dnsSelection: DnsSelection,
                                      [<Optional;DefaultParameterValue("2.0")>] httpVersion: string,
                                      [<Optional;DefaultParameterValue(HttpVersionPolicy.RequestVersionOrLower)>] versionPolicy: HttpVersionPolicy,
                                      [<Optional;DefaultParameterValue(DecompressionMethods.None)>] automaticDecompression: DecompressionMethods,
                                      [<Optional>] requestTimeout: Nullable<TimeSpan>,
                                      [<Optional;DefaultParameterValue(true)>] allowAutoRedirect: bool) =

        NBomber.Http.FSharp.Http.createDefaultClient(maxConnectionsPerServer, pooledConnectionLifetime, dnsSelection, httpVersion, versionPolicy, automaticDecompression, requestTimeout, allowAutoRedirect)
#endif

    /// <summary>
    /// Creates an HTTP request with the specified method and URL.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#createrequest">Documentation link</see>
    /// </summary>
    /// <param name="method">The HTTP method (e.g., "GET", "POST").</param>
    /// <param name="url">The request URL.</param>
    /// <returns>A new <see cref="HttpRequestMessage"/>.</returns>
    static member CreateRequest(method: string, url: string) =
        NBomber.Http.FSharp.Http.createRequest method url

    /// <summary>
    /// Creates an HTTP request with the specified method and URI.
    /// Create the <see cref="Uri"/> once and reuse it, so the URL is not parsed for each request.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#createrequest">Documentation link</see>
    /// </summary>
    /// <param name="method">The HTTP method (e.g., "GET", "POST").</param>
    /// <param name="uri">The request URI.</param>
    /// <returns>A new <see cref="HttpRequestMessage"/>.</returns>
    static member CreateRequest(method: string, uri: Uri) =
        NBomber.Http.FSharp.Http.createRequestWithUri method uri

    /// <summary>
    /// Sends an HTTP request using <see cref="HttpClient"/>.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#sendrequest">Documentation link</see>
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <returns>The <see cref="HttpResponseMessage"/> returned by the server.</returns>
    [<Obsolete("Use the httpClient.SendRequest(request) extension method instead.")>]
    static member Send(client: HttpClient, request: HttpRequestMessage) =
        NBomber.Http.FSharp.Http.send client request

    /// <summary>
    /// Sends an HTTP request using <see cref="HttpClient"/> and additional client arguments.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#sendrequest">Documentation link</see>
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="clientArgs">Additional arguments: JSON options, tracing, cancellation token and others.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <returns>The <see cref="HttpResponseMessage"/> returned by the server.</returns>
    [<Obsolete("Use the httpClient.SendRequest(request, ...) extension method instead. Pass the client arguments as optional parameters: logger, traceId, httpCompletion, cancellationToken.")>]
    static member Send(client: HttpClient, clientArgs: HttpClientArgs, request: HttpRequestMessage) =
        NBomber.Http.FSharp.Http.sendWithArgs client clientArgs request

    /// <summary>
    /// Sends an HTTP request and deserializes the JSON body of a successful response to <typeparamref name="T"/>.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <typeparam name="T">The type to which the response JSON should be deserialized.</typeparam>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <returns>
    /// A response with <see cref="HttpResponse{T}"/> as payload: <c>Data</c> holds the deserialized body,
    /// and <c>Response</c> holds the <see cref="HttpResponseMessage"/>.
    /// </returns>
    /// <remarks>
    /// Uses <see cref="Http.GlobalJsonSerializerOptions"/>.
    /// - 2xx: OK, and <c>Data</c> holds the value. For an empty body (for example, 204), <c>Data</c> is <c>default(T)</c>.
    /// - 2xx with a body that is not valid JSON: failed, and <c>Message</c> contains the error.
    /// - Non-2xx: failed, and the body is not deserialized. Read <c>Response.Content</c> to see it.
    /// </remarks>
    [<Obsolete("Use the httpClient.SendRequest<T>(request) extension method instead.")>]
    static member Send<'T>(client: HttpClient, request: HttpRequestMessage) =
        NBomber.Http.FSharp.Http.sendTyped<'T> client request

    /// <summary>
    /// Sends an HTTP request and deserializes the JSON body of a successful response to <typeparamref name="T"/>.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <typeparam name="T">The type to which the response JSON should be deserialized.</typeparam>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="clientArgs">Additional arguments: JSON options, tracing, cancellation token and others.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <returns>
    /// A response with <see cref="HttpResponse{T}"/> as payload: <c>Data</c> holds the deserialized body,
    /// and <c>Response</c> holds the <see cref="HttpResponseMessage"/>.
    /// </returns>
    /// <remarks>
    /// Uses <c>clientArgs.JsonSerializerOptions</c> or, if it is not set, <see cref="Http.GlobalJsonSerializerOptions"/>.
    /// - 2xx: OK, and <c>Data</c> holds the value. For an empty body (for example, 204), <c>Data</c> is <c>default(T)</c>.
    /// - 2xx with a body that is not valid JSON: failed, and <c>Message</c> contains the error.
    /// - Non-2xx: failed, and the body is not deserialized. Read <c>Response.Content</c> to see it.
    /// </remarks>
    [<Obsolete("Use the httpClient.SendRequest<T>(request, ...) extension method instead. Pass the client arguments as optional parameters: jsonOptions, logger, traceId, httpCompletion, cancellationToken.")>]
    static member Send<'T>(client: HttpClient, clientArgs: HttpClientArgs, request: HttpRequestMessage) =
        NBomber.Http.FSharp.Http.sendTypedWithArgs<'T> client clientArgs request

type HttpExt =

    /// <summary>
    /// Sends an HTTP request and returns an NBomber response with the status code and the data size.
    /// 2xx responses are OK, all other responses are failed.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#sendrequest">Documentation link</see>
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <param name="logger">
    /// The logger for HTTP tracing (for example, <c>context.Logger</c>). If null (the default), tracing is off.
    /// If set, requests and responses are written to the log with the <c>Debug</c> level.
    /// </param>
    /// <param name="traceId">The trace id to write to the logs. If null, a new id is generated.</param>
    /// <param name="httpCompletion">
    /// Defines when the request completes: after the full response is read (<see cref="HttpCompletionOption.ResponseContentRead"/>, the default)
    /// or after the headers are read (<see cref="HttpCompletionOption.ResponseHeadersRead"/>).
    /// </param>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <returns>A response with the <see cref="HttpResponseMessage"/> as payload.</returns>
    [<Extension>]
    static member SendRequest(client: HttpClient,
                              request: HttpRequestMessage,
                              [<Optional;DefaultParameterValue(null:ILogger)>] logger: ILogger,
                              [<Optional;DefaultParameterValue(null:string)>] traceId: string,
                              [<Optional;DefaultParameterValue(HttpCompletionOption.ResponseContentRead)>] httpCompletion: HttpCompletionOption,
                              [<Optional>] cancellationToken: CancellationToken) =

        let clientArgs = HttpClientArgs.create(cancellationToken, httpCompletion, null, logger, traceId)
        NBomber.Http.FSharp.Http.sendWithArgs client clientArgs request

    /// <summary>
    /// Sends an HTTP request and deserializes the JSON body of a successful response to <typeparamref name="T"/>.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <typeparam name="T">The type to which the response JSON should be deserialized.</typeparam>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <param name="jsonOptions">
    /// The JSON serializer options for the response body. If null (the default), <see cref="Http.GlobalJsonSerializerOptions"/> is used.
    /// </param>
    /// <param name="logger">
    /// The logger for HTTP tracing (for example, <c>context.Logger</c>). If null (the default), tracing is off.
    /// If set, requests and responses are written to the log with the <c>Debug</c> level.
    /// </param>
    /// <param name="traceId">The trace id to write to the logs. If null, a new id is generated.</param>
    /// <param name="httpCompletion">
    /// Defines when the request completes: after the full response is read (<see cref="HttpCompletionOption.ResponseContentRead"/>, the default)
    /// or after the headers are read (<see cref="HttpCompletionOption.ResponseHeadersRead"/>).
    /// </param>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <returns>
    /// A response with <see cref="HttpResponse{T}"/> as payload: <c>Data</c> holds the deserialized body,
    /// and <c>Response</c> holds the <see cref="HttpResponseMessage"/>.
    /// </returns>
    /// <remarks>
    /// - 2xx: OK, and <c>Data</c> holds the value. For an empty body (for example, 204), <c>Data</c> is <c>default(T)</c>.
    /// - 2xx with a body that is not valid JSON: failed, and <c>Message</c> contains the error.
    /// - Non-2xx: failed, and the body is not deserialized. Read <c>Response.Content</c> to see it.
    /// </remarks>
    [<Extension>]
    static member SendRequest<'T>(client: HttpClient,
                                  request: HttpRequestMessage,
                                  [<Optional;DefaultParameterValue(null:JsonSerializerOptions)>] jsonOptions: JsonSerializerOptions,
                                  [<Optional;DefaultParameterValue(null:ILogger)>] logger: ILogger,
                                  [<Optional;DefaultParameterValue(null:string)>] traceId: string,
                                  [<Optional;DefaultParameterValue(HttpCompletionOption.ResponseContentRead)>] httpCompletion: HttpCompletionOption,
                                  [<Optional>] cancellationToken: CancellationToken) =

        let clientArgs = HttpClientArgs.create(cancellationToken, httpCompletion, jsonOptions, logger, traceId)
        NBomber.Http.FSharp.Http.sendTypedWithArgs<'T> client clientArgs request

    /// <summary>
    /// Adds a custom HTTP header to the request.
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="name">The name of the header.</param>
    /// <param name="value">The value of the header.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    [<Extension>]
    static member WithHeader(req: HttpRequestMessage, name: string, value: string) =
        req |> NBomber.Http.FSharp.Http.withHeader name value

    /// <summary>
    /// Sets the HTTP version of the request.
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="version">The HTTP version string (e.g., "1.1", "2.0").</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    /// <remarks>
    /// This version has priority over the client version (<c>httpVersion</c> of <c>Http.CreateDefaultClient</c>).
    /// </remarks>
    [<Extension>]
    static member WithVersion(req: HttpRequestMessage, version: string) =
        req |> NBomber.Http.FSharp.Http.withVersion version

    /// <summary>
    /// Sets the body content of the HTTP request.
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="body">The HTTP content to set as the request body.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    [<Extension>]
    static member WithBody(req: HttpRequestMessage, body: HttpContent) =
        req |> NBomber.Http.FSharp.Http.withBody body

    /// <summary>
    /// Serializes the data to JSON and sets it as the request body.
    /// Also adds the "Content-Type: application/json" header.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="data">The data object to serialize into the request body.</param>
    /// <param name="options">The JSON serializer options. If null (the default), <see cref="Http.GlobalJsonSerializerOptions"/> is used.</param>
    /// <param name="compression">Compresses the body (see <c>WithCompression</c>). The default value: <c>RequestCompression.None</c>.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/> with a JSON body.</returns>
    [<Extension>]
    static member WithJsonBody(req: HttpRequestMessage,
                               data: 'T,
                               [<Optional;DefaultParameterValue(null:JsonSerializerOptions)>] options: JsonSerializerOptions,
                               [<Optional;DefaultParameterValue(RequestCompression.None)>] compression: RequestCompression) =

        let req =
            if isNull options then
                req |> NBomber.Http.FSharp.Http.withJsonBody data
            else
                req |> NBomber.Http.FSharp.Http.withJsonBody2 data options

        req |> NBomber.Http.FSharp.Http.withCompression compression

    /// <summary>
    /// Compresses the request body with gzip or Brotli and adds the <c>Content-Encoding</c> header.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client/compression#request-compression">Documentation link</see>
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="compression">The compression algorithm: <c>GZip</c> or <c>Brotli</c>.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    /// <remarks>
    /// Call it after you set the body. The reported data size is the compressed size.
    /// </remarks>
    [<Extension>]
    static member WithCompression(req: HttpRequestMessage, compression: RequestCompression) =
        req |> NBomber.Http.FSharp.Http.withCompression compression
