/// Response decompression that also counts the compressed bytes received.
///
/// <para>With <c>SocketsHttpHandler.AutomaticDecompression</c>, .NET decompresses the body inside the handler and
/// removes Content-Length: a handler outside it can't see the compressed bytes any more, so the reported size would be
/// the decompressed size. <see cref="ClientHandler"/> replaces that decompression in
/// <c>createDefaultClient</c> and works like the .NET DecompressionHandler
/// (dotnet/runtime: System.Net.Http/src/System/Net/Http/SocketsHttpHandler/DecompressionHandler.cs),
/// but it reads the compressed body through a stream that counts the bytes.</para>
///
/// <para>Unlike .NET, only gzip and br are decoded: a "deflate" body is returned as it was received.</para>
module internal NBomber.Http.CountingDecompression

open System
open System.IO
open System.Net.Http
open System.Threading
open System.Threading.Tasks

/// Compares header names and encoding tokens, which are case-insensitive.
let equalsIgnoreCase (a: string) (b: string) =
    String.Equals(a, b, StringComparison.OrdinalIgnoreCase)

/// Copies the content headers of <paramref name="source"/> to <paramref name="target"/> as they are,
/// except the headers for which <paramref name="skip"/> returns true.
let inline copyContentHeaders (source: HttpContent) (target: HttpContent) ([<InlineIfLambda>] skip: string -> bool) =
    for h in source.Headers do
        if not (skip h.Key) then
            target.Headers.TryAddWithoutValidation(h.Key, h.Value) |> ignore

/// A read-only pass-through stream that owns the inner stream and counts the bytes read from it, in <see cref="BytesRead"/>.
/// It is read by one reader at a time (the typed send, or the decompressor of one response), so the counter is a plain field.
/// All read overloads go to the Span and Memory ones, so the default Stream methods (ReadByte, CopyTo, CopyToAsync) count too.
[<AllowNullLiteral>]
type CountingReadStream(inner: Stream) =
    inherit Stream()

    let mutable bytesRead = 0L

    member this.BytesRead = bytesRead

    override this.Read(buffer: Span<byte>) =
        let n = inner.Read buffer
        bytesRead <- bytesRead + int64 n
        n

    override this.ReadAsync(buffer: Memory<byte>, ct) =
        let read = inner.ReadAsync(buffer, ct)
        if read.IsCompletedSuccessfully then
            let n = read.Result
            bytesRead <- bytesRead + int64 n
            ValueTask<int>(n)
        else
            ValueTask<int>(task {
                let! n = read
                bytesRead <- bytesRead + int64 n
                return n
            })

    override this.Read(buffer: byte[], offset, count) = this.Read(Span<byte>(buffer, offset, count))
    override this.ReadAsync(buffer: byte[], offset, count, ct) = this.ReadAsync(Memory<byte>(buffer, offset, count), ct).AsTask()

    override this.Dispose(disposing) =
        if disposing then inner.Dispose()
        base.Dispose disposing

    override this.CanRead = true
    override this.CanSeek = false
    override this.CanWrite = false
    override this.Length = raise (NotSupportedException())
    override this.Position
        with get () = raise (NotSupportedException())
        and set (_: int64) = raise (NotSupportedException())

    override this.Flush() = ()
    override this.Seek(_, _) = raise (NotSupportedException())
    override this.SetLength(_) = raise (NotSupportedException())
    override this.Write(_: byte[], _: int, _: int) = raise (NotSupportedException())

#if NET8_0_OR_GREATER

open System.IO.Compression
open System.Net
open NBomber.Http.Constants

[<Literal>]
let private Gzip = "gzip"

[<Literal>]
let private Brotli = "br"

[<Literal>]
let private AcceptEncodingHeader = "Accept-Encoding"

/// The methods this handler can decompress. Other flags (Deflate, or the extra flags of DecompressionMethods.All) are ignored.
let supportedMethods = DecompressionMethods.GZip ||| DecompressionMethods.Brotli

/// A decompressed response body that counts the compressed bytes it reads. Its headers are made like .NET makes the
/// headers of a decompressed body: Content-Length is removed, and the decoded (last) encoding is removed from Content-Encoding.
/// The original content is kept (see <see cref="Original"/>), so the size calculation can count the head and the body
/// as they were received.
/// Create it with <see cref="Create"/>, which also sets the headers.
type CountingDecompressedContent private (original: HttpContent, encoding: string) =
    inherit HttpContent()

    // the stream that reads the compressed body: null until the body is read
    let mutable counting: CountingReadStream = null

    let decode (compressed: Stream) : Stream =
        counting <- new CountingReadStream(compressed)
        match encoding with
        | Gzip -> new GZipStream(counting, CompressionMode.Decompress)
        | _    -> new BrotliStream(counting, CompressionMode.Decompress)

    let mutable consumed = false

    let markConsumed () =
        if consumed then
            raise (InvalidOperationException "The stream was already consumed. It cannot be read again.")
        consumed <- true

    let openDecoded (ct: CancellationToken) =
        markConsumed()
        decode(original.ReadAsStream ct)

    let openDecodedAsync (ct: CancellationToken) =
        markConsumed()
        task {
            let! compressed = original.ReadAsStreamAsync ct
            return decode compressed
        }

    /// The compressed content as it was received. Its headers are the received ones (with Content-Length
    /// and the full Content-Encoding). Its body is read through this content only, so don't read it directly.
    member this.Original = original

    /// Copies the received headers, except Content-Length and the decoded (last) Content-Encoding value.
    member private this.CopyHeaders() =
        copyContentHeaders original this (fun name ->
            equalsIgnoreCase name ContentLengthHeader || equalsIgnoreCase name ContentEncodingHeader)

        let encodings = original.Headers.ContentEncoding |> Seq.toArray
        if encodings.Length > 1 then
            this.Headers.TryAddWithoutValidation(ContentEncodingHeader, encodings[.. encodings.Length - 2]) |> ignore

    /// Wraps <paramref name="original"/>, whose last Content-Encoding value is <paramref name="encoding"/>.
    static member Create(original: HttpContent, encoding: string) =
        let content = new CountingDecompressedContent(original, encoding)
        content.CopyHeaders()
        content

    /// The number of compressed bytes read from the response so far.
    member this.CompressedBytesRead = if isNull counting then 0L else counting.BytesRead

    override this.TryComputeLength(length: byref<int64>) =
        length <- 0L
        false

    override this.CreateContentReadStream(ct: CancellationToken) = openDecoded ct

    // the overload without a token isn't overridden: only the base version of this overload calls it
    override this.CreateContentReadStreamAsync(ct: CancellationToken) =
        openDecodedAsync ct

    override this.SerializeToStream(stream, _context, ct) =
        use decoded = openDecoded ct
        decoded.CopyTo(stream)

    override this.SerializeToStreamAsync(stream, context) =
        this.SerializeToStreamAsync(stream, context, CancellationToken.None)

    override this.SerializeToStreamAsync(stream, _context, ct) =
        let copying = openDecodedAsync ct
        task {
            use! decoded = copying
            do! decoded.CopyToAsync(stream, ct)
        }

    override this.Dispose(disposing) =
        if disposing then
            original.Dispose()

        base.Dispose(disposing)

/// The one handler that <c>createDefaultClient</c> puts in front of <c>SocketsHttpHandler</c>. It does two jobs in one layer,
/// so a request goes through one extra handler at most:
///
/// <para>1. HTTP version. It sets the client's version and version policy on every request, because
/// <see cref="HttpClient.DefaultRequestVersion"/> is not used for requests sent with <c>SendAsync(HttpRequestMessage)</c>.
/// A request with a version set by <c>withVersion</c> is not changed: the request's version has priority over the client's version.
/// <paramref name="version"/> is null when the client doesn't set a version.</para>
///
/// <para>2. Decompression. It decompresses response bodies like <c>SocketsHttpHandler.AutomaticDecompression</c>, but counts
/// the compressed bytes (see <see cref="CountingDecompressedContent"/>). The inner handler must not decompress itself.
/// <paramref name="methods"/> is <c>None</c> when the client doesn't decompress.</para>
///
/// The handler is on the path of every request, so the common case is kept cheap:
/// - <c>request.Options</c> is read only when the version must change, because its getter allocates a dictionary;
/// - Accept-Encoding is added as one precomputed raw value when the request has none;
/// - Content-Encoding is read without parsing, and a response without it is returned unchanged;
/// - without decompression, the inner task is returned directly, with no async state machine.
type ClientHandler(innerHandler: HttpMessageHandler, version: Version, versionPolicy: HttpVersionPolicy, methods: DecompressionMethods) =
    inherit DelegatingHandler(innerHandler)

    let methods = methods &&& supportedMethods
    let decompress = methods <> DecompressionMethods.None
    let gzipEnabled = methods.HasFlag DecompressionMethods.GZip
    let brotliEnabled = methods.HasFlag DecompressionMethods.Brotli

    // in the same order as .NET sends them (.NET sends "deflate" between them, this handler doesn't decode it)
    let enabledEncodings = [|
        if gzipEnabled then Gzip
        if brotliEnabled then Brotli
    |]

    // the raw value for a request without Accept-Encoding: the same bytes as the typed values ("gzip, br")
    let acceptEncodingRaw = String.Join(", ", enabledEncodings)

    // created once and shared by all requests, like .NET does (the values are immutable)
    let acceptEncodingValues = enabledEncodings |> Array.map(fun e -> Headers.StringWithQualityHeaderValue e)

    /// Marks a request whose version was set with <c>withVersion</c>.
    static member val ExplicitVersionKey = HttpRequestOptionsKey<bool>("NBomber.Http.ExplicitVersion")

    member this.SetVersion(request: HttpRequestMessage) =
        // a request that already has the client's version and policy needs no change, whether it was set explicitly or not
        if not (isNull version) && (request.Version <> version || request.VersionPolicy <> versionPolicy) then
            match request.Options.TryGetValue ClientHandler.ExplicitVersionKey with
            | true, true -> ()
            | _ ->
                request.Version <- version
                request.VersionPolicy <- versionPolicy

    /// Adds each enabled encoding that the request doesn't accept yet, like .NET does. Only the name is compared:
    /// a user value with a quality (for example, "gzip;q=0.5") is kept as it is, and "gzip" isn't added again.
    member this.PrepareRequest(request: HttpRequestMessage) =
        let headers = request.Headers
        if not (headers.NonValidated.Contains AcceptEncodingHeader) then
            headers.TryAddWithoutValidation(AcceptEncodingHeader, acceptEncodingRaw) |> ignore
        else
            let acceptEncoding = headers.AcceptEncoding
            for value in acceptEncodingValues do
                let mutable found = false
                for v in acceptEncoding do
                    if equalsIgnoreCase v.Value value.Value then found <- true
                if not found then
                    acceptEncoding.Add(value)

    member this.ProcessResponse(response: HttpResponseMessage) =
        let content = response.Content
        // most responses have no Content-Encoding: checked without parsing the typed collection
        if not (isNull content) && content.Headers.NonValidated.Contains ContentEncodingHeader then
            let encodings = content.Headers.ContentEncoding
            if encodings.Count > 0 then
                let last = Seq.last encodings

                // only the last encoding is decoded, like .NET does
                let decoded =
                    if gzipEnabled && equalsIgnoreCase last Gzip then Gzip
                    elif brotliEnabled && equalsIgnoreCase last Brotli then Brotli
                    else null

                if not (isNull decoded) then
                    response.Content <- CountingDecompressedContent.Create(content, decoded)
        response

    override this.SendAsync(request, cancellationToken) =
        this.SetVersion(request)
        if not decompress then
            base.SendAsync(request, cancellationToken)
        else
            this.PrepareRequest(request)
            // base can't be used inside the task closure
            let sending = base.SendAsync(request, cancellationToken)
            task {
                let! response = sending
                return this.ProcessResponse(response)
            }

    override this.Send(request, cancellationToken) =
        this.SetVersion(request)
        if not decompress then
            base.Send(request, cancellationToken)
        else
            this.PrepareRequest(request)
            this.ProcessResponse(base.Send(request, cancellationToken))

#endif
