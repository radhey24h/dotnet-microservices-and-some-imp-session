# 08 - Distributed Tracing and Correlation

> One user click can touch 10 services. When it fails, "which service, which call, how long?" must be answerable from a **single id**.

## Vocabulary

| Term | Meaning | .NET |
|---|---|---|
| **Trace** | the whole journey of one request | `Activity.TraceId` (16 bytes, 32 hex chars) |
| **Span** | one operation inside it (an HTTP call, a DB query) with start, duration, tags, status | `Activity` |
| **Parent span** | the span that caused this one; builds the tree | `Activity.ParentSpanId` |
| **Context propagation** | sending trace id + parent span id to the next service | HTTP header `traceparent` |
| **Baggage** | key/values that travel along with the trace | header `baggage` |
| **Link** | "related to that other span" without being its child | `ActivityLink` |
| **Correlation id** | an id *you* put in logs/headers; simpler, often = trace id | e.g. `X-Correlation-ID` |

`traceparent: 00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01` = `version-traceId-parentSpanId-flags` ([W3C Trace Context](https://www.w3.org/TR/trace-context/)).

**In .NET, `System.Diagnostics.Activity` is the tracing API.** ASP.NET Core, `HttpClient`, SqlClient, EF Core, MassTransit... create activities.
OpenTelemetry is just a listener that exports them (Jaeger, Zipkin, Tempo, Application Insights, ...).

## How to run

```powershell
cd Session\Microservices\08-DistributedTracing
dotnet run                 # menu
dotnet run -- failure      # one scenario
dotnet run -- --all
```

## Scenarios

| Key | What to observe |
|---|---|
| `trace` | 11 spans, 4 services, **one** trace id in every log line; the slow call (KB-2) stands out |
| `no-propagation` | Same flow, but headers are not forwarded: **5 unrelated traces** and the trace ids in the logs differ |
| `failure` | An exception deep in Ordering; the log line carries a trace id, the tree shows `ERR` bubbling from `INSERT orders` up to `POST /checkout` |
| `baggage` | `tenant=acme` set at the gateway is readable in Catalog; with baggage off it is not |
| `messaging` | `traceparent` inside a message; consumer 1 = child span, consumer 2 = new trace with a **link** |

## Where to put breakpoints

| File | Place | What you learn |
|---|---|---|
| `Telemetry.cs` | `Propagation.Inject` | The exact header values that go on the wire (inspect `headers`) |
| `Telemetry.cs` | `Propagation.StartServerSpan` | How the receiving side rebuilds the parent from `traceparent` |
| `Flow.cs` | `CheckoutFlow.CallAsync`, the `Task.Run` | The "process boundary"; set `Propagate: false` and see `Activity.Current` is null inside |
| `Telemetry.cs` | `Telemetry.InSpan` `catch` | Where a span is marked as failed |
| Debugger | watch `System.Diagnostics.Activity.Current` | Ambient context (an `AsyncLocal`); it flows through `await` but NOT across processes or into your own thread hand-offs |

## Using it for real in ASP.NET Core

```csharp
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("basket-api"))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation()     // server span per request, reads traceparent
        .AddHttpClientInstrumentation()     // client span per call, WRITES traceparent
        .AddSource("MassTransit")           // messaging spans
        .AddOtlpExporter());                // to Jaeger / Tempo / Aspire dashboard / Application Insights
```

Also **put the trace id into your logs** so logs and traces connect. `LoggerFactoryOptions.ActivityTrackingOptions` (TraceId, SpanId, ParentId)
adds them to `ILogger` scopes, and Serilog can enrich events with the current `Activity` ids. This demo does it by hand in `TraceLog.Write`.

## Pitfalls

1. **A single hop that does not propagate** breaks the trace (scenario `no-propagation`). Typical causes: `new HttpClient()` outside `IHttpClientFactory` instrumentation, queues, `Task.Run`/custom threads, non-HTTP protocols.
2. **Sampling**: tracing every request is expensive. Use head sampling (e.g. 5%) plus tail sampling (keep all errors/slow ones) in the collector.
3. **Cardinality**: never put unbounded values (user id, order id) in span *names*; put them in tags. Names should be a route template (`GET /products/{id}`).
4. **Baggage = copied everywhere**, sent to third parties too. No secrets or personal data.
5. **Async messaging**: parent-child makes huge traces when processing happens hours later; prefer *links* for batches and delayed work.
6. Tracing answers "where is it slow / failing", **metrics** answer "how often", **logs** answer "what exactly happened". You need all three, joined by the trace id.

## Exercises

1. In `Flow.cs` make the second catalog call run in parallel (`Task.WhenAll`). How does the tree/duration change?
2. Make `CatalogServerAsync` throw for `KB-2`. Which spans are `ERR`? Does the basket call still succeed if you catch the error there?
3. Add `Propagate: false` only for the Ordering call. Which part of the trace is lost?
4. Add a tag `http.status_code` to the server spans and make `Collector` print only spans slower than 50 ms.
5. Replace `Collector` with the OpenTelemetry console exporter (`OpenTelemetry.Exporter.Console`) and compare the output.

## Connection to this repository

`src/BuildingBlocks/Common.Logging` carries an **`X-Correlation-ID`** header: middleware reads or creates it, `CorrelationIdDelegatingHandler`
forwards it on outgoing HTTP calls, MassTransit filters copy it onto messages and consumers restore it, and error responses include it.
That is the simpler "correlation id" flavour of this demo, enough to grep one request across services. Adding OpenTelemetry on top would give
the full span tree, timings, and a trace UI.
