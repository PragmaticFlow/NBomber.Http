namespace NBomber.Http

open System
open System.Net.Http
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open System.Text.Json
open System.Threading
open Serilog

/// <summary>
/// Defines how the request body is compressed. The value is sent in the <c>Content-Encoding</c> header.
/// </summary>
type RequestCompression =
    /// The body is not compressed.
    | None = 0
    /// The body is compressed with gzip (<c>Content-Encoding: gzip</c>).
    | GZip = 1
    /// The body is compressed with Brotli (<c>Content-Encoding: br</c>).
    | Brotli = 2

[<Struct; IsReadOnly>]
type HttpResponse<'T> = {
    Data: 'T
    Response: HttpResponseMessage
}

/// <summary>
/// Additional arguments for sending HTTP requests: cancellation token, completion option, JSON options and tracing.
/// Create it with <c>HttpClientArgs.Create</c>.
/// </summary>
[<Struct; IsReadOnly>]
type HttpClientArgs = {
    HttpCompletion: HttpCompletionOption
    CancellationToken: CancellationToken
    JsonSerializerOptions: JsonSerializerOptions option
    Logger: ILogger option
    TraceId: string
}
with
    static member private build(cancellationToken, httpCompletion, jsonOptions: JsonSerializerOptions, logger: ILogger, traceId: string) = {
        HttpCompletion = httpCompletion
        CancellationToken = cancellationToken
        JsonSerializerOptions = jsonOptions |> Option.ofObj
        Logger = logger |> Option.ofObj
        TraceId =
            if not (isNull traceId) then traceId
            elif isNull logger then ""
            else Guid.NewGuid().ToString("N")
    }

    /// <summary>Creates client arguments.</summary>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <param name="httpCompletion">Defines when the request completes: after the full response is read (<c>ResponseContentRead</c>, the default) or after the headers are read (<c>ResponseHeadersRead</c>).</param>
    /// <param name="jsonOptions">The JSON serializer options. If null, <c>Http.GlobalJsonSerializerOptions</c> is used.</param>
    /// <param name="logger">The logger for HTTP tracing. If null, tracing is disabled.</param>
    /// <param name="traceId">The trace id to write to the logs. If null, a new id is generated.</param>
    [<CompiledName("Create")>]
    static member create(cancellationToken: CancellationToken,
                         [<Optional;DefaultParameterValue(HttpCompletionOption.ResponseContentRead)>] httpCompletion,
                         [<Optional;DefaultParameterValue(null:JsonSerializerOptions)>] jsonOptions: JsonSerializerOptions,
                         [<Optional;DefaultParameterValue(null:ILogger)>] logger: ILogger,
                         [<Optional;DefaultParameterValue(null:string)>] traceId: string) =

        HttpClientArgs.build(cancellationToken, httpCompletion, jsonOptions, logger, traceId)

    /// <summary>Creates client arguments with <c>CancellationToken.None</c>.</summary>
    /// <param name="httpCompletion">Defines when the request completes: after the full response is read (<c>ResponseContentRead</c>, the default) or after the headers are read (<c>ResponseHeadersRead</c>).</param>
    /// <param name="jsonOptions">The JSON serializer options. If null, <c>Http.GlobalJsonSerializerOptions</c> is used.</param>
    /// <param name="logger">The logger for HTTP tracing. If null, tracing is disabled.</param>
    /// <param name="traceId">The trace id to write to the logs. If null, a new id is generated.</param>
    [<CompiledName("Create")>]
    static member create([<Optional;DefaultParameterValue(HttpCompletionOption.ResponseContentRead)>] httpCompletion,
                         [<Optional;DefaultParameterValue(null:JsonSerializerOptions)>] jsonOptions: JsonSerializerOptions,
                         [<Optional;DefaultParameterValue(null:ILogger)>] logger: ILogger,
                         [<Optional;DefaultParameterValue(null:string)>] traceId: string) =

        HttpClientArgs.build(CancellationToken.None, httpCompletion, jsonOptions, logger, traceId)
