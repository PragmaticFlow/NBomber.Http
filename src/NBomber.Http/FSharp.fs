namespace NBomber.Http.FSharp

open System
open System.Net
open System.Net.Http
open System.Net.Http.Json
open System.Runtime.InteropServices
open System.Text.Json
open NBomber.FSharp
open NBomber.Http

/// Provides helper functions for working with HTTP client.
[<AbstractClass; Sealed>]
type Http =

    /// Gets or sets the default JSON serializer options for request and response bodies.
    /// The default value: <see cref="JsonSerializerOptions.Web"/>.
    static member GlobalJsonSerializerOptions
        with get() = HttpImpl.globalJsonSerializerOptions
        and set(v) = HttpImpl.globalJsonSerializerOptions <- v

#if NET8_0_OR_GREATER
    /// <summary>
    /// Creates an <see cref="HttpClient"/> configured for load tests.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client/connections">Documentation link</see>
    /// All parameters are optional, for example: <c>Http.createDefaultClient(httpVersion = "1.1")</c>.
    /// </summary>
    /// <param name="maxConnectionsPerServer">The maximum number of connections the client opens to one server. The default value: 5000.</param>
    /// <param name="pooledConnectionLifetime">
    /// How long a connection stays open before the client replaces it with a new one. The default value: 3 minutes.
    /// A new connection resolves DNS again, so a smaller value finds DNS changes (for example, a failover) faster,
    /// but the client opens more connections.
    /// </param>
    /// <param name="dnsSelection">
    /// Defines which IP address a new connection uses when the host name resolves to several addresses.
    /// The default value: <c>DnsSelection.Random</c>.
    /// <c>Random</c> and <c>RoundRobin</c> spread connections over all addresses.
    /// <c>Default</c> keeps the .NET behavior: all connections usually go to the first address.
    /// </param>
    /// <param name="httpVersion">
    /// The HTTP version the client uses: "1.1", "2.0" or "3.0". The default value: "2.0".
    /// With the default, requests to <c>https</c> URLs use HTTP/2 if the server supports it.
    /// Requests to <c>http</c> URLs, and to servers without HTTP/2, use HTTP/1.1.
    /// To change how the client falls back to another version, use <c>versionPolicy</c>.
    /// To use a different version for one request, set it with <c>withVersion</c>: the request version has priority.
    /// If null, the client keeps the version of each request (HTTP/1.1 if the request does not set one).
    /// </param>
    /// <param name="versionPolicy">
    /// Defines what the client does if the server does not support <c>httpVersion</c>. The default value: <c>RequestVersionOrLower</c>.
    /// - <c>RequestVersionOrLower</c>: uses a lower version.
    /// - <c>RequestVersionExact</c>: the request fails. Use it to send HTTP/2 to <c>http</c> URLs (h2c).
    /// - <c>RequestVersionOrHigher</c>: uses <c>httpVersion</c> or a higher version.
    /// </param>
    /// <param name="automaticDecompression">
    /// Defines which compressed responses the client decompresses: <c>GZip</c>, <c>Brotli</c> or both. The default value: <c>DecompressionMethods.None</c> (no decompression).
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
    static member createDefaultClient([<Optional;DefaultParameterValue(5000)>] maxConnectionsPerServer: int,
                                      [<Optional>] pooledConnectionLifetime: Nullable<TimeSpan>,
                                      [<Optional;DefaultParameterValue(DnsSelection.Random)>] dnsSelection: DnsSelection,
                                      [<Optional;DefaultParameterValue("2.0")>] httpVersion: string,
                                      [<Optional;DefaultParameterValue(HttpVersionPolicy.RequestVersionOrLower)>] versionPolicy: HttpVersionPolicy,
                                      [<Optional;DefaultParameterValue(DecompressionMethods.None)>] automaticDecompression: DecompressionMethods,
                                      [<Optional>] requestTimeout: Nullable<TimeSpan>,
                                      [<Optional;DefaultParameterValue(true)>] allowAutoRedirect: bool) =

        let lifetime =
            if pooledConnectionLifetime.HasValue then pooledConnectionLifetime.Value
            else HttpImpl.defaultPooledConnectionLifetime

        let timeout =
            if requestTimeout.HasValue then requestTimeout.Value
            else HttpImpl.defaultRequestTimeout

        let version =
            if isNull httpVersion then null
            else Version.Parse httpVersion

        // one handler at most in front of SocketsHttpHandler: it sets the version and decompresses (see ClientHandler)
        let handler =
            HttpImpl.createSocketsHandler maxConnectionsPerServer lifetime dnsSelection allowAutoRedirect
            |> HttpImpl.withClientHandler version versionPolicy automaticDecompression

        let client = new HttpClient(handler)

        if not (isNull version) then
            client.DefaultRequestVersion <- version
            client.DefaultVersionPolicy <- versionPolicy

        client.Timeout <- timeout
        client
#endif

    /// <summary>
    /// Creates an HTTP request with the specified method and URL.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#createrequest">Documentation link</see>
    /// </summary>
    /// <param name="method">The HTTP method (e.g., "GET", "POST").</param>
    /// <param name="url">The request URL.</param>
    /// <returns>A new <see cref="HttpRequestMessage"/>.</returns>
    static member createRequest (method: string) (url: string) =
        new HttpRequestMessage(
            method = HttpImpl.parseMethod method,
            requestUri = Uri(url, UriKind.RelativeOrAbsolute)
        )

    /// <summary>
    /// Creates an HTTP request with the specified method and URI.
    /// Create the <see cref="Uri"/> once and reuse it, so the URL is not parsed for each request.
    /// </summary>
    /// <param name="method">The HTTP method (e.g., "GET", "POST").</param>
    /// <param name="uri">The request URI.</param>
    /// <returns>A new <see cref="HttpRequestMessage"/>.</returns>
    static member createRequestWithUri (method: string) (uri: Uri) =
        new HttpRequestMessage(method = HttpImpl.parseMethod method, requestUri = uri)

    /// <summary>
    /// Adds a custom HTTP header to the request.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#createrequest">Documentation link</see>
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="name">The name of the header.</param>
    /// <param name="value">The value of the header.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    static member withHeader (name: string) (value: string) (req: HttpRequestMessage) =
        req.Headers.TryAddWithoutValidation(name, value) |> ignore
        req

    /// Adds custom HTTP headers to the request.
    static member withHeaders (headers: (string * string) list) (req: HttpRequestMessage) =
        headers |> List.iter(fun (name, value) -> req.Headers.TryAddWithoutValidation(name, value) |> ignore)
        req

    /// <summary>
    /// Sets the HTTP version of the request.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#createrequest">Documentation link</see>
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="version">The HTTP version string (e.g., "1.1", "2.0").</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    /// <remarks>
    /// This version has priority over the client version (<c>httpVersion</c> of <c>createDefaultClient</c>).
    /// </remarks>
    static member withVersion (version: string) (req: HttpRequestMessage) =
        req.Version <- Version.Parse version
#if NET8_0_OR_GREATER
        req.Options.Set(CountingDecompression.ClientHandler.ExplicitVersionKey, true)
#endif
        req

    /// <summary>
    /// Sets the body content of the HTTP request.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#createrequest">Documentation link</see>
    /// </summary>
    /// <param name="req">The HTTP request message.</param>
    /// <param name="body">The HTTP content to set as the request body.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    static member withBody (body: HttpContent) (req: HttpRequestMessage) =
        req.Content <- body
        req

    /// Serializes the data to JSON with the given options and sets it as the request body.
    /// Also adds the "Content-Type: application/json" header.
    static member withJsonBody2 (data: 'T) (options: JsonSerializerOptions) (req: HttpRequestMessage) =
        let bytes = JsonSerializer.SerializeToUtf8Bytes(data, options)
        let content = new ByteArrayContent(bytes)
        content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=utf-8") |> ignore
        req.Content <- content
        req

    /// <summary>
    /// Serializes the data to JSON with <see cref="GlobalJsonSerializerOptions"/> and sets it as the request body.
    /// Also adds the "Content-Type: application/json" header.
    /// To use other options, use <c>withJsonBody2</c>.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <param name="data">The data object to serialize into the request body.</param>
    /// <param name="req">The HTTP request message.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/> with a JSON body.</returns>
    static member withJsonBody (data: 'T) (req: HttpRequestMessage) =
        Http.withJsonBody2 data Http.GlobalJsonSerializerOptions req

    /// <summary>
    /// Compresses the request body with gzip or Brotli and adds the <c>Content-Encoding</c> header.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client/compression#request-compression">Documentation link</see>
    /// </summary>
    /// <param name="compression">The compression algorithm: <c>GZip</c> or <c>Brotli</c>.</param>
    /// <param name="req">The HTTP request message.</param>
    /// <returns>The modified <see cref="HttpRequestMessage"/>.</returns>
    /// <remarks>
    /// Call it after you set the body. The reported data size is the compressed size.
    /// </remarks>
    static member withCompression (compression: RequestCompression) (req: HttpRequestMessage) =
        HttpImpl.compressRequestBody compression req
        req

    static member sendWithArgs (client: HttpClient) (clientArgs: HttpClientArgs) (request: HttpRequestMessage) = backgroundTask {
        match clientArgs.Logger with
        | Some logger -> do! HttpImpl.logRequest logger clientArgs.TraceId request
        | None -> ()

        // a body without a known length is sent without Content-Length (chunked on HTTP/1.1),
        // so it has to be counted while it's written
        let originalContent = HttpImpl.tryTrackRequestBody request

        let! response = client.SendAsync(request, clientArgs.HttpCompletion, clientArgs.CancellationToken)

        match clientArgs.Logger with
        | Some logger -> do! HttpImpl.logResponse logger clientArgs.TraceId response
        | None -> ()

        let reqSize = HttpImpl.calcRequestSize request
        HttpImpl.restoreRequestBody request originalContent

        // a decompressed body has no Content-Length, so its length can only come from the buffered content
        let buffered = clientArgs.HttpCompletion = HttpCompletionOption.ResponseContentRead
        let! respSize = HttpImpl.calcResponseSize buffered response

        let dataSize = reqSize + respSize
        let statusCode = HttpImpl.statusCodeToString response.StatusCode

        return
            if response.IsSuccessStatusCode then Response.ok(statusCode = statusCode, sizeBytes = dataSize, payload = response)
            else Response.fail(statusCode = statusCode, sizeBytes = dataSize, payload = response)
    }

    static member send (client: HttpClient) (request: HttpRequestMessage) =
        Http.sendWithArgs client HttpImpl.defaultClientArgs request

    /// <summary>
    /// Sends an HTTP request and deserializes the JSON response body to 'T.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    /// <remarks>
    /// Uses clientArgs.JsonSerializerOptions or, if it is not set, <see cref="GlobalJsonSerializerOptions"/>.
    /// - 2xx: OK, and Data holds the value. For an empty body (for example, 204), Data is the default value.
    /// - 2xx with a body that is not valid JSON: failed, and Message contains the error.
    /// - Non-2xx: failed, and the body is not deserialized.
    /// </remarks>
    static member sendTypedWithArgs<'T> (client: HttpClient) (clientArgs: HttpClientArgs) (request: HttpRequestMessage) = backgroundTask {
        match clientArgs.Logger with
        | Some logger -> do! HttpImpl.logRequest logger clientArgs.TraceId request
        | None -> ()

        // a body without a known length is sent without Content-Length (chunked on HTTP/1.1),
        // so it has to be counted while it's written
        let originalContent = HttpImpl.tryTrackRequestBody request

        // the send always completes after the headers, whatever clientArgs.HttpCompletion is:
        // the body is read below (see HttpImpl.readTypedBody), which emulates ResponseContentRead by buffering
        let! response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, clientArgs.CancellationToken)

        let reqSize = HttpImpl.calcRequestSize request
        HttpImpl.restoreRequestBody request originalContent

        // a successful body is deserialized; other bodies are buffered (LoadIntoBufferAsync) if
        // clientArgs.HttpCompletion is ResponseContentRead, and a traced body always is, because the logger reads it as a string
        let shouldDeserialize = HttpImpl.hasTypedBody response
        let shouldBuffer = clientArgs.Logger.IsSome || (not shouldDeserialize && clientArgs.HttpCompletion = HttpCompletionOption.ResponseContentRead)
        let jsonOptions = clientArgs.JsonSerializerOptions |> Option.defaultValue Http.GlobalJsonSerializerOptions

        let! struct (value, jsonError, bytesRead, bodySize) =
            HttpImpl.readTypedBody<'T> client response jsonOptions shouldBuffer shouldDeserialize clientArgs.CancellationToken

        match clientArgs.Logger with
        | Some logger -> do! HttpImpl.logResponse logger clientArgs.TraceId response
        | None -> ()

        let statusCode = HttpImpl.statusCodeToString response.StatusCode
        let dataSize = reqSize + HttpImpl.calcResponseSizeWithBody bodySize response
        let noData = { Data = Unchecked.defaultof<'T>; Response = response }

        if not response.IsSuccessStatusCode then
            return Response.fail(statusCode = statusCode, sizeBytes = dataSize, payload = noData)

        // 204, or an empty body (an empty chunked body fails to deserialize with 0 bytes read): OK with the default Data
        elif isNull jsonError || bytesRead = 0L then
            return Response.ok(statusCode = statusCode, sizeBytes = dataSize, payload = { Data = value; Response = response })

        else
            // a 2xx response whose body isn't the expected JSON is a failed request
            return Response.fail(statusCode = statusCode, message = $"JSON deserialization failed: {jsonError.Message}",
                                 sizeBytes = dataSize, payload = noData)
    }

    /// <summary>
    /// Sends an HTTP request and deserializes the JSON response body to 'T.
    /// The same as <c>sendTypedWithArgs</c> with the default client arguments.
    /// <see href="https://nbomber.com/docs/protocols/http/http-client#json-support">Documentation link</see>
    /// </summary>
    static member sendTyped<'T> (client: HttpClient) (request: HttpRequestMessage) =
        Http.sendTypedWithArgs<'T> client HttpImpl.defaultClientArgs request
