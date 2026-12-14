module internal NBomber.Http.HttpImpl

open System
open System.IO
open System.IO.Compression
open System.Net
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open IcedTasks
open NBomber.Http.Constants

let mutable globalJsonSerializerOptions = JsonSerializerOptions.Web

/// Default client arguments for send/sendTyped. It is safe to share because HttpClientArgs is immutable.
let defaultClientArgs = HttpClientArgs.create(CancellationToken.None)

#if NET8_0_OR_GREATER
let defaultPooledConnectionLifetime = TimeSpan.FromMinutes 3.0
let defaultRequestTimeout = TimeSpan.FromMinutes 1.0

let createSocketsHandler (maxConnectionsPerServer: int) (pooledConnectionLifetime: TimeSpan) (dnsSelection: DnsSelection) (allowAutoRedirect: bool) =
    let socketsHandler = new SocketsHttpHandler(
        AllowAutoRedirect = allowAutoRedirect,
        PooledConnectionLifetime = pooledConnectionLifetime,
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes 1.5,
        MaxConnectionsPerServer = maxConnectionsPerServer,
        EnableMultipleHttp2Connections = true,
        // decompression is done by ClientHandler (see withClientHandler),
        // because the compressed bytes can't be counted once this handler has decompressed them
        AutomaticDecompression = DecompressionMethods.None
    )

    match dnsSelection with
    | DnsSelection.Random
    | DnsSelection.RoundRobin ->
        let connector = DnsConnector(dnsSelection)
        socketsHandler.ConnectCallback <- Func<_,_,_>(fun ctx ct -> connector.ConnectCallback(ctx, ct))
    | _ -> ()

    socketsHandler

/// Puts a <see cref="CountingDecompression.ClientHandler"/> in front of the handler when the client sets a version
/// (<paramref name="version"/> is not null) or enables a supported decompression method (gzip or br).
/// Otherwise returns the handler unchanged, so a request goes through no extra layer.
let withClientHandler (version: Version) (versionPolicy: HttpVersionPolicy) (methods: DecompressionMethods) (inner: HttpMessageHandler) =
    let methods = methods &&& CountingDecompression.supportedMethods
    if isNull version && methods = DecompressionMethods.None then inner
    else new CountingDecompression.ClientHandler(inner, version, versionPolicy, methods)
#endif

/// The HttpMethod for a method name. On .NET 8 and later, a known method (GET, POST, ...) returns its static instance
/// instead of a new HttpMethod for each request.
let parseMethod (method: string) =
#if NET8_0_OR_GREATER
    HttpMethod.Parse method
#else
    HttpMethod(method)
#endif

let private statusCodeNames = Array.init 600 (fun code -> (enum<HttpStatusCode> code).ToString())

/// The same string as statusCode.ToString(), without an allocation for codes 0-599.
let statusCodeToString (statusCode: HttpStatusCode) =
    let code = int statusCode
    if code >= 0 && code < statusCodeNames.Length then statusCodeNames[code]
    else statusCode.ToString()

/// The request target in the request line. Without a proxy, HTTP/1.1 sends only the path and query ("/users?id=1"),
/// not the absolute URI: the host is sent in the Host header.
let getRequestTarget (request: HttpRequestMessage) =
    let uri = request.RequestUri
    if isNull uri then ""
    elif uri.IsAbsoluteUri then uri.PathAndQuery
    else uri.OriginalString

/// Size of one header as HTTP/1.1 sends it: "Name: value1, value2\r\n".
/// <paramref name="valuesSize"/> is the UTF-8 size of all values together, <paramref name="count"/> the number of values.
let private headerSize (name: string) (valuesSize: int) (count: int) =
    let lineSize = Encoding.UTF8.GetByteCount(name) + HeaderSeparatorLength + CrlfLength

    // Set-Cookie can't be joined with ", " (a cookie can contain a comma), so each value is a separate line
    if String.Equals(name, "Set-Cookie", StringComparison.OrdinalIgnoreCase) then
        count * lineSize + valuesSize
    else
        // User-Agent and Server values (products) are separated by a space, other values by ", "
        let separatorSize =
            if String.Equals(name, "User-Agent", StringComparison.OrdinalIgnoreCase)
               || String.Equals(name, "Server", StringComparison.OrdinalIgnoreCase) then SpaceLength
            else HeaderValueSeparatorLength

        lineSize + valuesSize + (max 0 (count - 1)) * separatorSize

/// On .NET 8 and later the headers are read with <see cref="HttpHeaders.NonValidated"/>: these are the values the handler
/// writes, and unlike the validating enumerator it doesn't parse every raw value or make a string[] for each header.
let private headersSize (headers: HttpHeaders) =
    let mutable size = 0
#if NET8_0_OR_GREATER
    for h in headers.NonValidated do
#else
    for h in headers do
#endif
        let mutable valuesSize = 0
        let mutable count = 0
        for v in h.Value do
            valuesSize <- valuesSize + Encoding.UTF8.GetByteCount v
            count <- count + 1
        size <- size + headerSize h.Key valuesSize count
    size

/// Returns the body length from the Content-Length header that was really sent, or ValueNone if there is none:
/// - a request body sent with an unknown length (for example, JsonContent or a non-seekable StreamContent):
///   HTTP/1.1 sends it with "Transfer-Encoding: chunked", HTTP/2 and HTTP/3 send it as DATA frames without Content-Length;
/// - a response body sent without Content-Length (chunked on HTTP/1.1), or one whose Content-Length .NET removed after decompressing it.
///
/// <para>The header is read with TryGetValues instead of the HttpContentHeaders.ContentLength property on purpose.
/// That property calculates a missing length for buffered content and ADDS a Content-Length header to the collection,
/// which changes the headers the caller gets back and makes the calculated size depend on the order of the calls.
/// Reading the header keeps this function free of side effects; a missing length is resolved by the caller
/// (see <see cref="tryGetResponseBodyLength"/> for a buffered response, and CountingContent for a request body).</para>
let tryGetBodyLength (content: HttpContent) =
    if isNull content then ValueNone
    else
#if NET8_0_OR_GREATER
        // NonValidated: no string[] and no enumerator allocation
        match content.Headers.NonValidated.TryGetValues ContentLengthHeader with
#else
        match content.Headers.TryGetValues ContentLengthHeader with
#endif
        | true, values ->
            let mutable e = values.GetEnumerator()
            if not (e.MoveNext()) then ValueNone
            else
                match Int64.TryParse e.Current with
                | true, length -> ValueSome length
                | _            -> ValueNone

        | _ -> ValueNone

/// A write-only pass-through stream that counts the bytes written. It never disposes the inner stream:
/// the transport stream belongs to the handler.
type private CountingWriteStream(inner: Stream, add: int -> unit) =
    inherit Stream()

    override this.CanRead = false
    override this.CanSeek = false
    override this.CanWrite = true
    override this.Length = raise (NotSupportedException())
    override this.Position
        with get () = raise (NotSupportedException())
        and set (_: int64) = raise (NotSupportedException())

    override this.Flush() = inner.Flush()
    override this.FlushAsync(ct) = inner.FlushAsync ct
    override this.Read(_, _, _) = raise (NotSupportedException())
    override this.Seek(_, _) = raise (NotSupportedException())
    override this.SetLength(_) = raise (NotSupportedException())

    override this.Write(buffer, offset, count) =
        add count
        inner.Write(buffer, offset, count)

    override this.Write(buffer: ReadOnlySpan<byte>) =
        add buffer.Length
        inner.Write buffer

    override this.WriteAsync(buffer: byte[], offset, count, ct) =
        add count
        inner.WriteAsync(buffer, offset, count, ct)

    override this.WriteAsync(buffer: ReadOnlyMemory<byte>, ct) =
        add buffer.Length
        inner.WriteAsync(buffer, ct)

/// Wraps a request body whose length the handler can't know upfront, so the bytes actually written can be counted.
/// Such a body is sent without a Content-Length header: with "Transfer-Encoding: chunked" on HTTP/1.1,
/// and as DATA frames that end with the END_STREAM flag on HTTP/2 and HTTP/3.
/// <see cref="TryComputeLength"/> keeps reporting an unknown length, so the body is still sent the same way:
/// reporting a length here would make the handler send Content-Length instead,
/// which would change the request being measured.
type internal CountingContent(inner: HttpContent) =
    inherit HttpContent()

    let mutable written = 0L
    let add (count: int) = Interlocked.Add(&written, int64 count) |> ignore

    /// The payload bytes written to the transport. The framing (HTTP/1.1 chunks, HTTP/2 or HTTP/3 frames) isn't included:
    /// the content writes the payload and the handler adds the framing around it.
    member this.BytesWritten = Interlocked.Read(&written)

    /// Copies the content headers, so the wrapper is measured and sent exactly like the inner content.
    member this.CopyHeadersFrom(source: HttpContent) =
        for h in source.Headers do
            this.Headers.TryAddWithoutValidation(h.Key, h.Value) |> ignore

    override this.TryComputeLength(length: byref<int64>) =
        length <- 0L
        false

    override this.SerializeToStreamAsync(stream, context) =
        inner.CopyToAsync(new CountingWriteStream(stream, add), context)

#if NET8_0_OR_GREATER
    override this.SerializeToStreamAsync(stream, context, cancellationToken) =
        inner.CopyToAsync(new CountingWriteStream(stream, add), context, cancellationToken)
#endif

    override this.Dispose(disposing) =
        if disposing then inner.Dispose()
        base.Dispose(disposing)

let tryTrackRequestBody (request: HttpRequestMessage) =
    let content = request.Content
    if isNull content || content.Headers.ContentLength.HasValue then ValueNone
    else
        let counting = new CountingContent(content)
        counting.CopyHeadersFrom(content)
        request.Content <- counting
        ValueSome content

/// Puts the original content back after the request size is calculated.
let restoreRequestBody (request: HttpRequestMessage) (original: HttpContent voption) =
    match original with
    | ValueSome content -> request.Content <- content
    | ValueNone -> ()

/// Compresses the body into a new array. The builder functions are synchronous, so the copy is waited for:
/// for in-memory content (StringContent, ByteArrayContent) it completes synchronously. The sync CopyTo is not used:
/// it throws for a custom HttpContent that does not override SerializeToStream.
let private compressBytes (compression: RequestCompression) (content: HttpContent) =
    use output = new MemoryStream()
    let compressor: Stream =
        match compression with
        | RequestCompression.GZip   -> new GZipStream(output, CompressionLevel.Optimal, leaveOpen = true)
        | RequestCompression.Brotli -> new BrotliStream(output, CompressionLevel.Optimal, leaveOpen = true)
        | _ -> raise (ArgumentOutOfRangeException(nameof compression, compression, "Unsupported request compression."))

    // disposing the compressor writes the end of the compressed data
    try content.CopyToAsync(compressor).GetAwaiter().GetResult()
    finally compressor.Dispose()

    output.ToArray()

/// Replaces the request body with a compressed copy and adds the Content-Encoding header.
/// The body is compressed once, so it has a known length: it is sent with an exact Content-Length (not chunked),
/// and <see cref="calcRequestSize"/> counts the compressed bytes. Does nothing if there is no body or the compression is None.
let compressRequestBody (compression: RequestCompression) (request: HttpRequestMessage) =

    /// The Content-Encoding token of the compression. It also rejects an unknown enum value before the body is read.
    let encodingToken (compression: RequestCompression) =
        match compression with
        | RequestCompression.GZip    -> "gzip"
        | RequestCompression.Brotli  -> "br"
        | _ -> raise (ArgumentOutOfRangeException(nameof compression, compression, "Unsupported request compression."))

    let content = request.Content

    if not (isNull content) && compression <> RequestCompression.None then
        let token = encodingToken compression
        let compressed = new ByteArrayContent(compressBytes compression content)

        // Content-Length is not copied: ByteArrayContent sets the length of the compressed bytes
        for h in content.Headers do
            if not (String.Equals(h.Key, ContentLengthHeader, StringComparison.OrdinalIgnoreCase)) then
                compressed.Headers.TryAddWithoutValidation(h.Key, h.Value) |> ignore

        // appended after an existing encoding: the encodings are listed in the order they were applied
        compressed.Headers.ContentEncoding.Add(token)

        request.Content <- compressed
        content.Dispose()

/// Responses to HEAD requests and 1xx, 204 and 304 responses have no body, even if they have a Content-Length header.
let private responseCanHaveBody (response: HttpResponseMessage) =
    let status = int response.StatusCode
    let isHeadRequest = not (isNull response.RequestMessage) && response.RequestMessage.Method = HttpMethod.Head
    status >= 200 && status <> 204 && status <> 304 && not isHeadRequest

/// Calculates the request size as HTTP/1.1 sends it. Call it after the request is sent:
/// HttpClient and the handler add headers (DefaultRequestHeaders, cookies, Content-Length, Transfer-Encoding) when they send the request.
/// The body framing (HTTP/1.1 chunks, HTTP/2 or HTTP/3 frames) is not counted. A body sent with an unknown length is counted only if
/// <see cref="tryTrackRequestBody"/> wrapped it before the request was sent.
let calcRequestSize (request: HttpRequestMessage) =

    let bodySize =
        match request.Content with
        // the length wasn't known upfront, so the body was counted while it was written
        | :? CountingContent as counting -> counting.BytesWritten
        | content ->
            match tryGetBodyLength content with
            | ValueSome length -> length
            | ValueNone -> 0L

    // request line: "GET /users?id=1 HTTP/1.1\r\n"
    let requestLineSize =
        Encoding.UTF8.GetByteCount(request.Method.Method) + SpaceLength
        + Encoding.UTF8.GetByteCount(getRequestTarget request) + SpaceLength
        + HttpVersionHeaderLength + CrlfLength

    // the handler sends a Host header created from the RequestUri only if the user did not set request.Headers.Host
    let hostHeaderSize =
        // "Host: localhost:5000\r\n": one value, so it is calculated directly, without a collection for headerSize
        let uri = request.RequestUri
        if isNull request.Headers.Host && not (isNull uri) && uri.IsAbsoluteUri then
            HostHeaderLength + HeaderSeparatorLength + Encoding.UTF8.GetByteCount uri.Authority + CrlfLength
        else 0 // the user's Host header is counted in request.Headers

    let contentHeadersSize =
        if isNull request.Content then 0
        else headersSize request.Content.Headers

    // the empty line after the headers ("\r\n") is always sent, also without a body
    let headSize = requestLineSize + hostHeaderSize + headersSize(request.Headers) + contentHeadersSize + CrlfLength

    int64 headSize + bodySize

/// The content as it was received. A body decompressed by ClientHandler has lost Content-Length and the decoded
/// Content-Encoding value, so the original (compressed) content is used for its headers and its length.
let private receivedContent (content: HttpContent) =
    match content with
#if NET8_0_OR_GREATER
    | :? CountingDecompression.CountingDecompressedContent as c -> c.Original
#endif
    | _ -> content

/// The length of a buffered body, read from its content stream. Call it only for a buffered body:
/// reading the stream of an unbuffered body consumes it.
let private tryGetBufferedLength (content: HttpContent) = task {
    try
        let! stream = content.ReadAsStreamAsync()
        return if stream.CanSeek then ValueSome stream.Length else ValueNone
    with _ ->
        return ValueNone
}

/// The status line and headers of the response, as HTTP/1.1 sends them.
let private calcResponseHeadSize (response: HttpResponseMessage) =

    // status line: "HTTP/1.1 404 Not Found\r\n"
    let reasonPhraseSize =
        if isNull response.ReasonPhrase then 0
        else Encoding.UTF8.GetByteCount response.ReasonPhrase

    let statusLineSize =
        HttpVersionHeaderLength + SpaceLength + StatusCodeLength + SpaceLength + reasonPhraseSize + CrlfLength

    let contentHeadersSize =
        if isNull response.Content then 0
        else headersSize (receivedContent response.Content).Headers

    // the empty line after the headers ("\r\n") is always sent, also without a body
    statusLineSize + headersSize response.Headers + contentHeadersSize + CrlfLength

/// Resolves the response body length. The result is ValueNone when the length can't be known yet.
///
/// <para><paramref name="buffered"/> must be true only when the whole body is already in memory
/// (<see cref="HttpCompletionOption.ResponseContentRead"/>). Only then may the length be taken from the
/// content stream: reading the stream of an unbuffered response consumes it, and the caller could no
/// longer read the body.</para>
///
/// <para>A body decompressed by ClientHandler (createDefaultClient with automaticDecompression)
/// is counted with its COMPRESSED length, the bytes that were received: the original Content-Length if there was one
/// (known also for an unbuffered response), otherwise the compressed bytes read while the body was buffered.</para>
///
/// <para>A body decompressed by .NET itself (an HttpClient created by the user with AutomaticDecompression) has no
/// Content-Length any more, and its ContentLength stays null even after the body is read. The buffered stream is then
/// the only source, and the length is the DECOMPRESSED size.</para>
let tryGetResponseBodyLength (response: HttpResponseMessage) (buffered: bool) = valueTask {
    if not (responseCanHaveBody response) then
        return ValueSome 0L
    else
        match response.Content with
#if NET8_0_OR_GREATER
        | :? CountingDecompression.CountingDecompressedContent as c ->
            match tryGetBodyLength c.Original with
            | ValueSome length -> return ValueSome length
            | ValueNone ->
                // HttpClient buffered the body before SendAsync returned, so every compressed byte was counted
                return if buffered then ValueSome c.CompressedBytesRead else ValueNone
#endif
        | content ->
            match tryGetBodyLength content with
            | ValueSome length -> return ValueSome length
            | ValueNone ->
                if not buffered then return ValueNone
                else return! tryGetBufferedLength content
}

/// Calculates the response size from an already resolved body length (see <see cref="tryGetResponseBodyLength"/>).
let calcResponseSizeWithBody (bodySize: int64) (response: HttpResponseMessage) =
    int64 (calcResponseHeadSize response) + bodySize

/// Calculates the response size as HTTP/1.1 sends it: resolves the body length and adds the head.
/// This is the same composition the send functions use, so there is one code path for the calculation.
/// <paramref name="buffered"/> has the meaning it has in <see cref="tryGetResponseBodyLength"/>.
let calcResponseSize (buffered: bool) (response: HttpResponseMessage) = valueTask {
    let! bodySize = tryGetResponseBodyLength response buffered
    return calcResponseSizeWithBody (ValueOption.defaultValue 0L bodySize) response
}

// ---------------------------------------------------------------------------------------------------------------
// Typed send: the request is sent with ResponseHeadersRead, then readTypedBody reads the body.
//
// A successful JSON body is read through a counting stream directly into the deserializer, which reads it in pooled
// chunks: the body is never copied into one large buffer, and its size is still counted. Other bodies (non-2xx, 204,
// an empty body) are not deserialized; they are buffered when the caller asked for ResponseContentRead, as HttpClient
// would do, so they stay readable. A traced body is always buffered: the logger reads it as a string.
// ---------------------------------------------------------------------------------------------------------------

/// Returns true when the typed send deserializes the body: a 2xx response that can have a body (not 204),
/// whose body is not known to be empty.
let hasTypedBody (response: HttpResponseMessage) =
    let content = response.Content
    response.IsSuccessStatusCode
    && not (isNull content)
    && responseCanHaveBody response
    && tryGetBodyLength (receivedContent content) <> ValueSome 0L

/// The charset of the Content-Type when it is not UTF-8, otherwise ValueNone (no charset, or a UTF-8 one).
/// A JSON body with another charset is decoded before it is deserialized, as ReadFromJsonAsync does.
let private nonUtf8Charset (content: HttpContent) =
#if NET8_0_OR_GREATER
    // the raw value: reading Headers.ContentType would parse the header on every response,
    // and the size calculation would then format it back to a string
    let contentType =
        match content.Headers.NonValidated.TryGetValues "Content-Type" with
        | true, values -> values.ToString() // one value: returned as stored, no allocation
        | _ -> null
#else
    let contentType = string content.Headers.ContentType
#endif
    if String.IsNullOrEmpty contentType then ValueNone
    else
        let i = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase)
        if i < 0 then ValueNone
        else
            let rest = contentType.AsSpan(i + 8)
            let semicolon = rest.IndexOf ';'
            let charset = (if semicolon < 0 then rest else rest.Slice(0, semicolon)).Trim().Trim('"')
            if charset.IsEmpty
               || charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase)
               || charset.Equals("utf8", StringComparison.OrdinalIgnoreCase) then ValueNone
            else ValueSome(charset.ToString())

/// The length of a body that was read to the end: Content-Length if the response has one, otherwise the bytes read.
/// For a decompressed body, the compressed bytes received.
let private readBodyLength (content: HttpContent) (bytesRead: int64) =
    match tryGetBodyLength (receivedContent content) with
    | ValueSome length -> length
    | ValueNone ->
        match content with
#if NET8_0_OR_GREATER
        | :? CountingDecompression.CountingDecompressedContent as c -> c.CompressedBytesRead
#endif
        | _ -> bytesRead

/// HttpClient.Timeout covers only the headers of a request sent with ResponseHeadersRead.
/// The typed send reads the body itself, so it applies the timeout to the body as well, as ResponseContentRead does.
/// Returns null when the client has no timeout.
let private createBodyTimeout (client: HttpClient) (ct: CancellationToken) =
    if client.Timeout = Timeout.InfiniteTimeSpan then null
    else
        let cts = CancellationTokenSource.CreateLinkedTokenSource ct
        cts.CancelAfter client.Timeout
        cts

let private isBodyTimeout (timeout: CancellationTokenSource) (ct: CancellationToken) (ex: exn) =
    ex :? OperationCanceledException
    && not (isNull timeout) && timeout.IsCancellationRequested && not ct.IsCancellationRequested

/// The same exception that HttpClient throws when its Timeout elapses.
let private timeoutException (client: HttpClient) : exn =
    TaskCanceledException($"The request was canceled due to the configured HttpClient.Timeout of {client.Timeout.TotalSeconds} seconds elapsing.",
                          TimeoutException())

/// Reads the body of a response sent with ResponseHeadersRead, with the client's timeout:
/// - <paramref name="buffer"/>: first reads the whole body into memory, as ResponseContentRead does, so it stays readable;
/// - <paramref name="deserialize"/>: deserializes the body to 'T through a counting stream (see hasTypedBody).
///   After a JSON error, the rest of the body is read, so the whole body is counted and the connection can be reused.
///
/// Returns the value (the default if not deserialized), the JSON error (null if none), the number of body bytes
/// deserialized (decompressed) and the body size as it was received.
/// On any other error the response is disposed, so its connection is released.
let readTypedBody<'T> (client: HttpClient) (response: HttpResponseMessage) (options: JsonSerializerOptions)
                      (buffer: bool) (deserialize: bool) (ct: CancellationToken) = task {
    if not buffer && not deserialize then
        // the body is left unread: its size is known only from Content-Length
        let! bodySize = tryGetResponseBodyLength response false
        return struct (Unchecked.defaultof<'T>, (null: JsonException), 0L, ValueOption.defaultValue 0L bodySize)
    else
        let timeout = createBodyTimeout client ct
        let cancelToken = if isNull timeout then ct else timeout.Token
        let content = response.Content
        try
            try
                if buffer then
#if NET9_0_OR_GREATER
                    do! content.LoadIntoBufferAsync cancelToken
#else
                    // .NET 8 and netstandard2.1 have no overload with a token: the body is buffered without the timeout
                    do! content.LoadIntoBufferAsync()
#endif

                if not deserialize then
                    let! bodySize = tryGetResponseBodyLength response true
                    return struct (Unchecked.defaultof<'T>, null, 0L, ValueOption.defaultValue 0L bodySize)
                else
#if NET8_0_OR_GREATER
                    let! stream = content.ReadAsStreamAsync cancelToken
#else
                    let! stream = content.ReadAsStreamAsync()
#endif
                    use counting = new CountingDecompression.CountingReadStream(stream)
                    let charset = nonUtf8Charset content

                    // caught in this state machine: a nested task for the try/with would allocate one more per request
                    let mutable value = Unchecked.defaultof<'T>
                    let mutable jsonError: JsonException = null
                    try
                        match charset with
                        | ValueNone ->
                            let! v = JsonSerializer.DeserializeAsync<'T>(counting, options, cancelToken)
                            value <- v

                        | ValueSome chr ->
                            use reader = new StreamReader(counting, Encoding.GetEncoding chr, false, 4096, true)
                            let! text = reader.ReadToEndAsync()
                            value <- JsonSerializer.Deserialize<'T>(text, options)
                    with
                        :? JsonException as ex -> jsonError <- ex

                    if not (isNull jsonError) then
                        do! counting.CopyToAsync(Stream.Null, cancelToken)

                    return struct (value, jsonError, counting.BytesRead, readBodyLength content counting.BytesRead)
            with ex ->
                response.Dispose()
                if isBodyTimeout timeout ct ex then return raise (timeoutException client)
                else
                    Runtime.ExceptionServices.ExceptionDispatchInfo.Throw ex
                    return Unchecked.defaultof<_>
        finally
            if not (isNull timeout) then timeout.Dispose()
}

let private formatHeaders (headers: HttpHeaders) =
    String.Join(", ", headers |> Seq.map(fun x -> $"""{x.Key}: {String.Join(", ", x.Value)}"""))

let private readAsString (content: HttpContent) =
    if isNull content then Task.FromResult "" else content.ReadAsStringAsync()

let tryLogRequest (clientArgs: HttpClientArgs, request: HttpRequestMessage) = backgroundTask {
    match clientArgs.Logger with
    | Some logger ->
        try
            let! content = readAsString request.Content
            logger.Debug("HTTP Request:\n TraceId: {TraceId}\n Method: {Method}\n RequestUri: {RequestUri}\n HttpVersion: {HttpVersion}\n Headers: {Headers}\n Content: {Content}\n",
                         clientArgs.TraceId, request.Method, request.RequestUri, request.Version, formatHeaders request.Headers, content)
        with ex -> logger.Fatal(ex.ToString())
    | None -> ()
}

let tryLogResponse (clientArgs: HttpClientArgs, response: HttpResponseMessage) = backgroundTask {
    match clientArgs.Logger with
    | Some logger ->
        try
            let! content = readAsString response.Content
            logger.Debug("HTTP Response:\n TraceId: {TraceId}\n HttpVersion: {HttpVersion}\n StatusCode: {StatusCode}\n ReasonPhrase: {ReasonPhrase}\n Headers: {Headers}\n Content: {Content}\n",
                         clientArgs.TraceId, response.Version, response.StatusCode, response.ReasonPhrase, formatHeaders response.Headers, content)
        with ex -> logger.Fatal(ex.ToString())
    | None -> ()
}
