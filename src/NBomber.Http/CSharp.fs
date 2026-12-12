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

    /// Gets or sets the global JSON serializer options used by HTTP client.
    static member GlobalJsonSerializerOptions
        with get() = NBomber.Http.FSharp.Http.GlobalJsonSerializerOptions
        and set(v) = NBomber.Http.FSharp.Http.GlobalJsonSerializerOptions <- v

#if NET8_0_OR_GREATER
    /// <summary>
    /// Creates a new instance of <see cref="HttpClient"/> with configured <see cref="SocketsHttpHandler"/>.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client/connections">Documentation link</see>
    /// </summary>
    /// <param name="maxConnectionsPerServer">Defines the maximum number of outbound connections which will be established per endpoint. The default value: 5000.</param>
    /// <param name="pooledConnectionLifetime">
    /// Defines how long a connection can stay in the pool before it is closed. The default value (if null): 3 minutes.
    /// When a connection is closed, the next connection resolves DNS again.
    /// Because of this, this value is the maximum time before the client sees a DNS change (for example, a blue/green switch or a failover).
    /// A smaller value finds DNS changes faster, but the client opens new connections (TCP/TLS handshakes) more frequently.
    /// </param>
    /// <param name="dnsSelection">
    /// Defines which IP address a new connection uses when the host name resolves to several addresses (for example, DNS round-robin).
    /// The default value: <see cref="DnsSelection.Random"/>.
    /// <c>Random</c> and <c>RoundRobin</c> spread connections over all addresses, as many independent clients do.
    /// <c>First</c> keeps the default .NET behavior: all connections usually go to the first address.
    /// If the connection to the selected address fails, the next addresses are tried.
    /// </param>
    /// <param name="httpVersion">
    /// Defines the HTTP version (for example, "1.1", "2.0" or "3.0") for every request sent with this client. The default value: "2.0".
    /// The client sets this version and <paramref name="versionPolicy"/> on every request.
    /// A request with a version set by <c>WithVersion</c> keeps its own version.
    /// If null, the client does not change requests, so the version of each request is used (by default, HTTP/1.1).
    /// With the default "2.0" and <c>RequestVersionOrLower</c>, the client uses HTTP/2 for <c>https</c> URLs if the server supports it,
    /// and HTTP/1.1 for <c>http</c> URLs and for servers without HTTP/2.
    /// </param>
    /// <param name="versionPolicy">
    /// Defines how the client selects the HTTP version when <paramref name="httpVersion"/> is set.
    /// The default value: <see cref="HttpVersionPolicy.RequestVersionOrLower"/>.
    /// - <c>RequestVersionOrLower</c>: uses <paramref name="httpVersion"/> if the server supports it, otherwise falls back to a lower version.
    ///   For <c>http</c> URLs (without TLS), HTTP/2 is not negotiated, so the client uses HTTP/1.1.
    /// - <c>RequestVersionExact</c>: uses only <paramref name="httpVersion"/>, otherwise the request fails. Use it to send HTTP/2 without TLS (h2c).
    /// - <c>RequestVersionOrHigher</c>: uses <paramref name="httpVersion"/> or a higher version.
    /// </param>
    /// <param name="automaticDecompression">
    /// Defines which compressed response bodies the client decompresses. The default value: <see cref="DecompressionMethods.None"/> (no decompression).
    /// With any other value, the client sends an <c>Accept-Encoding</c> header and decompresses the response body.
    /// Supported methods: <c>GZip</c> and <c>Brotli</c>. Other flags, including <c>Deflate</c>, are ignored: a <c>deflate</c> response body is returned compressed.
    /// Set it to read a compressed body as text or JSON: <c>SendRequest&lt;T&gt;</c> deserializes the body as it is, so a compressed body fails to deserialize.
    /// The reported size still counts the bytes received over the network: the compressed body, and the original
    /// <c>Content-Length</c> and <c>Content-Encoding</c> headers, which are removed from the decompressed response.
    /// One exception: a body without <c>Content-Length</c> (for example, chunked) that is read with
    /// <see cref="HttpCompletionOption.ResponseHeadersRead"/> is not counted by <c>send</c>, because it isn't received when the step ends.
    /// The typed send (<c>sendTyped</c>, <c>SendRequest&lt;T&gt;</c>) reads the body in the step, so it always counts it.
    /// This applies only to this client: an <see cref="HttpClient"/> created with .NET <c>AutomaticDecompression</c>
    /// reports the decompressed body size.
    /// </param>
    /// <param name="requestTimeout">
    /// Defines how long the client waits for a response before the request fails (<see cref="HttpClient.Timeout"/>).
    /// The default value (if not set): 1 minute. Use <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to disable it.
    /// </param>
    /// <param name="allowAutoRedirect">
    /// Defines whether the client follows redirect responses (3xx with a Location header). The default value: true.
    /// Set it to false to get the redirect response itself, or to remove the small cost of the redirect handler.
    /// </param>
    /// <returns>A configured <see cref="HttpClient"/> instance.</returns>
    /// <remarks>
    /// The internal <see cref="SocketsHttpHandler"/> is configured with:
    /// - <c>PooledConnectionLifetime</c>: the value of <c>pooledConnectionLifetime</c> (3 minutes by default)
    /// - <c>PooledConnectionIdleTimeout</c>: 1.5 minutes
    /// - <c>MaxConnectionsPerServer</c>: the value of <c>maxConnectionsPerServer</c> (5000 by default)
    /// - <c>EnableMultipleHttp2Connections</c>: true. For HTTP/2, a new connection opens when the current connections reach the server's limit of parallel streams. Requests do not wait in a client-side queue.
    /// - <c>ConnectCallback</c>: selects the IP address with <c>dnsSelection</c> (not set for <c>First</c>)
    /// - <c>AutomaticDecompression</c>: <c>None</c>. If <c>automaticDecompression</c> is set, the client decompresses
    ///   the response body itself, so that it can count the compressed bytes.
    /// The client <c>Timeout</c>: the value of <c>requestTimeout</c> (1 minute by default).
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
    /// Create the <see cref="Uri"/> once and reuse it for every request: this saves parsing the URL on each request.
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
    /// <param name="clientArgs">Additional arguments for configuring: request/response serialization, enabling tracing, setting CancellationToken, etc.</param>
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
    /// The body is deserialized with <see cref="Http.GlobalJsonSerializerOptions"/> (by default, <see cref="JsonSerializerOptions.Web"/>).
    /// - 2xx with a JSON body: OK, and <c>Data</c> holds the deserialized value.
    /// - 204 No Content or an empty body: OK, and <c>Data</c> is <c>default(T)</c>.
    /// - 2xx with a body that isn't valid JSON for <typeparamref name="T"/>: failed. The status code is kept, and <c>Message</c> contains the deserialization error.
    /// - Non-2xx: failed, and the body isn't deserialized (<c>Data</c> is <c>default(T)</c>). Read <c>Response.Content</c> to inspect it.
    ///
    /// On .NET 8 and later, the body of a 2xx response is streamed into the deserializer: it is not copied into one buffer first.
    /// The body is still read in the step (the latency includes it) and its size is counted.
    /// Because the body is consumed, <c>Response.Content</c> of a 2xx response can't be read again.
    /// The other responses (non-2xx, 204, an empty body, a charset other than UTF-8, or a request with a logger) are buffered
    /// as with <see cref="HttpCompletionOption.ResponseContentRead"/>, so their body can be read.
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
    /// <param name="clientArgs">Additional arguments for configuring: request/response serialization, enabling tracing, setting CancellationToken, etc.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <returns>
    /// A response with <see cref="HttpResponse{T}"/> as payload: <c>Data</c> holds the deserialized body,
    /// and <c>Response</c> holds the <see cref="HttpResponseMessage"/>.
    /// </returns>
    /// <remarks>
    /// The body is deserialized with <c>clientArgs.JsonSerializerOptions</c> or, if it isn't set, with <see cref="Http.GlobalJsonSerializerOptions"/>
    /// (by default, <see cref="JsonSerializerOptions.Web"/>). <c>clientArgs.CancellationToken</c> also cancels reading the body.
    /// - 2xx with a JSON body: OK, and <c>Data</c> holds the deserialized value.
    /// - 204 No Content or an empty body: OK, and <c>Data</c> is <c>default(T)</c>.
    /// - 2xx with a body that isn't valid JSON for <typeparamref name="T"/>: failed. The status code is kept, and <c>Message</c> contains the deserialization error.
    /// - Non-2xx: failed, and the body isn't deserialized (<c>Data</c> is <c>default(T)</c>). Read <c>Response.Content</c> to inspect it.
    ///
    /// On .NET 8 and later, the body of a 2xx response is streamed into the deserializer: it is not copied into one buffer first.
    /// The body is still read in the step (the latency includes it) and its size is counted.
    /// Because the body is consumed, <c>Response.Content</c> of a 2xx response can't be read again.
    /// The other responses (non-2xx, 204, an empty body, a charset other than UTF-8, or a request with a logger) are buffered
    /// as with <see cref="HttpCompletionOption.ResponseContentRead"/>, so their body can be read.
    /// </remarks>
    [<Obsolete("Use the httpClient.SendRequest<T>(request, ...) extension method instead. Pass the client arguments as optional parameters: jsonOptions, logger, traceId, httpCompletion, cancellationToken.")>]
    static member Send<'T>(client: HttpClient, clientArgs: HttpClientArgs, request: HttpRequestMessage) =
        NBomber.Http.FSharp.Http.sendTypedWithArgs<'T> client clientArgs request

type HttpExt =

    /// <summary>
    /// Sends an HTTP request and returns an NBomber response: the status code, the request and response size, and OK or failed.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#sendrequest">Documentation link</see>
    /// </summary>
    /// <param name="client">The <see cref="HttpClient"/> to use.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <param name="logger">
    /// The logger for HTTP tracing (for example, <c>context.Logger</c>). If null (the default), tracing is disabled.
    /// If set, the request and the response (headers and body) are written to the log with the <c>Debug</c> level.
    /// </param>
    /// <param name="traceId">The trace id that is written to the logs. If null and <paramref name="logger"/> is set, a new GUID is used.</param>
    /// <param name="httpCompletion">Defines when the operation completes. The default value: <see cref="HttpCompletionOption.ResponseContentRead"/>.</param>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <returns>A response with the <see cref="HttpResponseMessage"/> as payload.</returns>
    /// <remarks>
    /// The name is not <c>Send</c>, because <see cref="HttpClient"/> has its own <c>Send</c> and <c>SendAsync</c> methods,
    /// and C# calls the instance methods instead of the extension methods.
    /// - 2xx: OK.
    /// - Non-2xx: failed. Read <c>Payload.Value.Content</c> to inspect the body.
    /// </remarks>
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
    /// The JSON serializer options for the response body. If null (the default), <see cref="Http.GlobalJsonSerializerOptions"/> is used
    /// (by default, <see cref="JsonSerializerOptions.Web"/>).
    /// </param>
    /// <param name="logger">
    /// The logger for HTTP tracing (for example, <c>context.Logger</c>). If null (the default), tracing is disabled.
    /// If set, the request and the response (headers and body) are written to the log with the <c>Debug</c> level.
    /// </param>
    /// <param name="traceId">The trace id that is written to the logs. If null and <paramref name="logger"/> is set, a new GUID is used.</param>
    /// <param name="httpCompletion">Defines when the operation completes. The default value: <see cref="HttpCompletionOption.ResponseContentRead"/>.</param>
    /// <param name="cancellationToken">The token that cancels the request and reading the response body.</param>
    /// <returns>
    /// A response with <see cref="HttpResponse{T}"/> as payload: <c>Data</c> holds the deserialized body,
    /// and <c>Response</c> holds the <see cref="HttpResponseMessage"/>.
    /// </returns>
    /// <remarks>
    /// - 2xx with a JSON body: OK, and <c>Data</c> holds the deserialized value.
    /// - 204 No Content or an empty body: OK, and <c>Data</c> is <c>default(T)</c>.
    /// - 2xx with a body that isn't valid JSON for <typeparamref name="T"/>: failed. The status code is kept, and <c>Message</c> contains the deserialization error.
    /// - Non-2xx: failed, and the body isn't deserialized (<c>Data</c> is <c>default(T)</c>). Read <c>Response.Content</c> to inspect it.
    ///
    /// On .NET 8 and later, the body of a 2xx response is streamed into the deserializer: it is not copied into one buffer first.
    /// The body is still read in the step (the latency includes it) and its size is counted.
    /// Because the body is consumed, <c>Response.Content</c> of a 2xx response can't be read again.
    /// The other responses (non-2xx, 204, an empty body, a charset other than UTF-8, or a request with a logger) are buffered
    /// as with <see cref="HttpCompletionOption.ResponseContentRead"/>, so their body can be read.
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
    /// This version has priority over the HTTP version of the client (the <c>httpVersion</c> parameter of <c>Http.CreateDefaultClient</c>).
    /// The version policy of the request is not changed (by default, <c>RequestVersionOrLower</c>).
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
    /// Populates the request body by serializing the given data to JSON format.
    /// Also adds the "Content-Type: application/json" header.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="data">The data object to serialize into the request body.</param>
    /// <param name="options">Optional JSON serializer options. If null, <see cref="Http.GlobalJsonSerializerOptions"/> is used (by default, <see cref="JsonSerializerOptions.Web"/>).</param>
    /// <param name="compression">Optional compression of the body. The default value: <c>RequestCompression.None</c>. See <c>WithCompression</c>.</param>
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
    /// Compresses the request body and adds the <c>Content-Encoding</c> header (<c>gzip</c> or <c>br</c>).
    /// <see href="https://nbomber.com/docs/protocols/http/http-client/compression#request-compression">Documentation link</see>
    /// It works with any body: <c>WithJsonBody</c> or <c>WithBody</c>.
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="compression">The compression algorithm: <c>GZip</c> or <c>Brotli</c>.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    /// <remarks>
    /// Call it after the body is set. A body that is set later replaces the compressed content.
    /// The body is compressed once, when the request is built. The compressed body is sent with an exact
    /// <c>Content-Length</c> (not chunked), and the reported size counts the compressed bytes.
    /// The other content headers (for example, <c>Content-Type</c>) are kept.
    /// If the request has no body, or the compression is <c>None</c>, the request is not changed.
    /// </remarks>
    [<Extension>]
    static member WithCompression(req: HttpRequestMessage, compression: RequestCompression) =
        req |> NBomber.Http.FSharp.Http.withCompression compression
