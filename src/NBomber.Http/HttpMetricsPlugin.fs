namespace NBomber.Http

open System
open System.Collections.Generic
open System.Diagnostics.Tracing
open System.Threading.Tasks

open NBomber.Contracts
open NBomber.Contracts.Metrics
open NBomber.Http.Constants

type private HttpMetricsGrabber(gauges: Dictionary<string,IGauge>) =
    inherit EventListener()

    override this.OnEventSourceCreated(eventSource) =

        if eventSource.Name = "System.Net.Http" then
            let args =
                 ["EventCounterIntervalSec", "5"]
                 |> dict

            base.EnableEvents(eventSource, EventLevel.LogAlways, EventKeywords.All, args)

    override this.OnEventWritten(eventData) =
        if not (isNull eventData.Payload) && eventData.Payload.Count > 0 then
            match eventData.Payload[0] with
            | :? IDictionary<string,obj> as data ->
                // the gauges are keyed by the counter names, so only the monitored counters are found
                match data.TryGetValue "Name" with
                | true, (:? string as name) ->
                    match gauges.TryGetValue name with
                    | true, gauge ->
                        let value = data["Max"] :?> float
                        // a queue duration is infinite when no request was queued in the interval
                        if not (Double.IsInfinity value) then gauge.Set value
                    | _ -> ()
                | _ -> ()
            | _ -> ()

type HttpVersion =
    | Version1 = 0
    | Version2 = 1
    | Version3 = 2

type HttpMetricsPlugin(monitorVersions: HttpVersion seq) =

    let _gauges = Dictionary<string,IGauge>()
    let mutable _metricsGrabber: HttpMetricsGrabber option = None

    let dispose () =
        _metricsGrabber |> Option.iter(_.Dispose())
        _gauges.Clear()

    new () = new HttpMetricsPlugin([])

    interface IWorkerPlugin with

        member this.PluginName = "HttpMetricsPlugin"

        member this.Init(ctx, infraConfig) =
            let addGauges (connections: string) (queueDuration: string) =
                _gauges[connections] <- Metric.createGauge(connections, "")
                _gauges[queueDuration] <- Metric.createGauge(queueDuration, "ms")

            let versions = if Seq.isEmpty monitorVersions then Seq.singleton HttpVersion.Version1 else monitorVersions
            for version in versions do
                match version with
                | HttpVersion.Version2 -> addGauges HTTP2_CONNECTIONS_CURRENT_TOTAL HTTP2_REQUESTS_QUEUE_DURATION
                | HttpVersion.Version3 -> addGauges HTTP3_CONNECTIONS_CURRENT_TOTAL HTTP3_REQUESTS_QUEUE_DURATION
                | _                    -> addGauges HTTP1_CONNECTIONS_CURRENT_TOTAL HTTP1_REQUESTS_QUEUE_DURATION

            _gauges |> Seq.iter(fun x -> ctx.RegisterMetric x.Value)

            Task.CompletedTask

        member this.GetData(stats) = Task.FromResult(Unchecked.defaultof<_>)

        member this.Start(sessionInfo) =
            _metricsGrabber <- Some (new HttpMetricsGrabber(_gauges))
            Task.CompletedTask

        member this.Stop() =
            dispose()
            Task.CompletedTask

        member this.Dispose() = dispose()
