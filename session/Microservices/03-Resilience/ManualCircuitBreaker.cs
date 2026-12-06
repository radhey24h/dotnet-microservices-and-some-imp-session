namespace Session.Resilience;

public enum CircuitState { Closed, Open, HalfOpen }

public sealed class CircuitOpenException(TimeSpan retryAfter)
    : Exception($"Circuit is open, not calling the dependency. Try again in {retryAfter.TotalSeconds:0.#}s.");

/// <summary>
/// The whole circuit-breaker state machine in ~50 lines, so you can see there is nothing magical about Polly:
///
///   Closed --(N failures in a row)--> Open --(break duration elapsed)--> HalfOpen
///     ^                                 ^                                   |
///     |                                 +----------- probe failed ----------+
///     +---------------------------- probe succeeded -----------------------+
///
/// Closed   : calls pass through, failures are counted.
/// Open     : calls are rejected immediately (fail fast), the struggling dependency gets air to recover.
/// HalfOpen : exactly ONE probe call is allowed to find out whether the dependency is back.
/// </summary>
public sealed class CircuitBreaker(int failureThreshold, TimeSpan breakDuration, TimeProvider clock, Action<CircuitState, CircuitState>? onTransition = null)
{
    private readonly object _gate = new();
    private int _consecutiveFailures;
    private DateTimeOffset _openedAt;
    private bool _probeInFlight;

    public CircuitState State { get; private set; } = CircuitState.Closed;

    public async Task<T> ExecuteAsync<T>(Func<Task<T>> action)
    {
        lock (_gate)
        {
            if (State == CircuitState.Open)
            {
                var elapsed = clock.GetUtcNow() - _openedAt;
                if (elapsed < breakDuration)
                {
                    throw new CircuitOpenException(breakDuration - elapsed);          // fail fast
                }

                Transition(CircuitState.HalfOpen);
            }

            if (State == CircuitState.HalfOpen)
            {
                if (_probeInFlight)
                {
                    throw new CircuitOpenException(TimeSpan.Zero);                    // somebody else is probing
                }

                _probeInFlight = true;
            }
        }

        try
        {
            var result = await action();                                              // <-- the protected call
            OnSuccess();
            return result;
        }
        catch (Exception)
        {
            OnFailure();
            throw;
        }
    }

    private void OnSuccess()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
            _probeInFlight = false;
            if (State != CircuitState.Closed)
            {
                Transition(CircuitState.Closed);
            }
        }
    }

    private void OnFailure()
    {
        lock (_gate)
        {
            _probeInFlight = false;
            if (State == CircuitState.HalfOpen || ++_consecutiveFailures >= failureThreshold)
            {
                _openedAt = clock.GetUtcNow();
                Transition(CircuitState.Open);
            }
        }
    }

    private void Transition(CircuitState next)
    {
        var previous = State;
        State = next;
        if (next == CircuitState.Closed)
        {
            _consecutiveFailures = 0;
        }

        onTransition?.Invoke(previous, next);
    }
}

/// <summary>A clock you can move by hand, so the demo does not have to wait for real seconds.</summary>
public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
