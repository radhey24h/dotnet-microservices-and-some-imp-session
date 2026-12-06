using System.Diagnostics;
using Session.Shared;

namespace Session.DistributedTracing;

/// <summary>
/// One ActivitySource per service (in real life: per process/library). System.Diagnostics.Activity IS the .NET tracing API;
/// OpenTelemetry is only an exporter that listens to these sources.
/// </summary>
public static class Telemetry
{
    public static readonly ActivitySource Gateway = new("Session.Gateway");
    public static readonly ActivitySource Basket = new("Session.Basket");
    public static readonly ActivitySource Catalog = new("Session.Catalog");
    public static readonly ActivitySource Ordering = new("Session.Ordering");
    public static readonly ActivitySource Notification = new("Session.Notification");

    /// <summary>Runs <paramref name="body"/> inside the span; marks the span as failed (status + exception event) if it throws.</summary>
    public static async Task<T> InSpan<T>(Activity? span, Func<Task<T>> body)
    {
        using (span)
        {
            try
            {
                return await body();
            }
            catch (Exception ex)
            {
                span?.SetStatus(ActivityStatusCode.Error, ex.Message);
                span?.AddException(ex);
                throw;
            }
        }
    }
}

/// <summary>A log line that carries the trace id: "grep trace=ab12cd34" then shows one request across ALL services.</summary>
public static class TraceLog
{
    public static void Write(string service, string message)
    {
        var trace = Activity.Current is { } current ? current.TraceId.ToString()[..8] : "--------";
        Demo.Log(service, $"trace={trace}  {message}");
    }
}

/// <summary>
/// W3C Trace Context + Baggage propagation by hand. ASP.NET Core and HttpClient do exactly this for you automatically
/// (headers <c>traceparent</c>, <c>tracestate</c>, <c>baggage</c>); doing it manually shows what travels on the wire.
/// </summary>
public static class Propagation
{
    public static void Inject(Activity? activity, IDictionary<string, string> headers, bool includeBaggage = true)
    {
        if (activity is null)
        {
            return;
        }

        headers["traceparent"] = activity.Id!;                    // 00-<32 hex trace id>-<16 hex span id>-<flags>
        if (activity.TraceStateString is { Length: > 0 } state)
        {
            headers["tracestate"] = state;
        }

        if (includeBaggage && activity.Baggage.Any())
        {
            headers["baggage"] = string.Join(',', activity.Baggage.Select(b => $"{b.Key}={Uri.EscapeDataString(b.Value ?? string.Empty)}"));
        }
    }

    /// <summary>Starts the SERVER span for an incoming call, as a child of the caller's span when headers are present.</summary>
    public static Activity? StartServerSpan(ActivitySource source, string name, IDictionary<string, string> headers)
    {
        headers.TryGetValue("traceparent", out var traceparent);
        headers.TryGetValue("tracestate", out var tracestate);

        var parent = ActivityContext.TryParse(traceparent, tracestate, isRemote: true, out var context) ? context : default;
        var span = source.StartActivity(name, ActivityKind.Server, parent);

        if (span is not null && headers.TryGetValue("baggage", out var baggage))
        {
            foreach (var pair in baggage.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                span.AddBaggage(kv[0], Uri.UnescapeDataString(kv[1]));
            }
        }

        return span;
    }

    public static ActivityContext Parse(string? traceparent) =>
        ActivityContext.TryParse(traceparent, null, isRemote: true, out var context) ? context : default;
}

/// <summary>Listens to all "Session.*" sources, remembers finished spans and prints them as a tree per trace.</summary>
public sealed class Collector : IDisposable
{
    private readonly List<Activity> _finished = [];
    private readonly ActivityListener _listener;

    public Collector()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith("Session.", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => { lock (_finished) _finished.Add(activity); },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public int TraceCount
    {
        get { lock (_finished) return _finished.Select(a => a.TraceId).Distinct().Count(); }
    }

    public void PrintAndClear()
    {
        List<Activity> spans;
        lock (_finished)
        {
            spans = [.. _finished];
            _finished.Clear();
        }

        var traces = spans.GroupBy(a => a.TraceId).OrderBy(g => g.Min(a => a.StartTimeUtc)).ToList();
        Demo.Info($"  ---- {traces.Count} trace(s), {spans.Count} span(s) ----");

        foreach (var trace in traces)
        {
            Demo.Info($"  TRACE {trace.Key.ToString()[..8]}");
            var ids = trace.Select(a => a.SpanId).ToHashSet();
            foreach (var root in trace.Where(a => a.ParentSpanId == default || !ids.Contains(a.ParentSpanId)).OrderBy(a => a.StartTimeUtc))
            {
                PrintNode(root, trace.ToList(), depth: 1);
            }
        }
    }

    private static void PrintNode(Activity span, List<Activity> all, int depth)
    {
        var failed = span.Status == ActivityStatusCode.Error;
        var label = $"{new string(' ', depth * 2 + 2)}{(failed ? "ERR" : "ok ")} [{span.Source.Name["Session.".Length..]}] {span.DisplayName} ({span.Kind}) {span.Duration.TotalMilliseconds:0} ms";
        var tags = string.Join(' ', span.TagObjects.Select(t => $"{t.Key}={t.Value}"));

        var line = tags.Length > 0 ? $"{label}   {tags}" : label;
        if (failed)
        {
            Demo.Bad(line + $"   <-- {span.StatusDescription}");
        }
        else
        {
            Demo.Info(line);
        }

        foreach (var link in span.Links)
        {
            Demo.Info($"{new string(' ', depth * 2 + 6)}link -> trace {link.Context.TraceId.ToString()[..8]} span {link.Context.SpanId.ToString()[..8]}");
        }

        foreach (var child in all.Where(a => a.ParentSpanId == span.SpanId).OrderBy(a => a.StartTimeUtc))
        {
            PrintNode(child, all, depth + 1);
        }
    }

    public void Dispose() => _listener.Dispose();
}
