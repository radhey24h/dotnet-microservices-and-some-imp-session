using System.Text.Json;
using Session.Shared;

namespace Session.SagaOrchestration;

public sealed record OrderRequest(string OrderId, string Sku, int Quantity, decimal Amount);

public enum SagaStatus { Running, Completed, Compensating, Compensated, NeedsManualIntervention }

/// <summary>
/// The saga's memory. It is PERSISTED after every step so that a crashed orchestrator can resume exactly where it stopped.
/// Without this, a crash between "payment charged" and "shipping scheduled" would leave the system half-done forever.
/// </summary>
public sealed class SagaState
{
    public Guid SagaId { get; set; } = Guid.NewGuid();
    public OrderRequest Order { get; set; } = null!;
    public SagaStatus Status { get; set; } = SagaStatus.Running;
    public int NextStep { get; set; }
    public List<string> CompletedSteps { get; set; } = [];
    public string? Failure { get; set; }
}

/// <summary>Stands in for a database table. Serialises to JSON so that, like a real DB, it never hands out your live object.</summary>
public sealed class SagaStore
{
    private readonly Dictionary<Guid, string> _rows = new();

    public void Save(SagaState state) => _rows[state.SagaId] = JsonSerializer.Serialize(state);   // <-- breakpoint: watch the state evolve

    public SagaState Load(Guid id) => JsonSerializer.Deserialize<SagaState>(_rows[id])!;

    public IEnumerable<Guid> UnfinishedIds() =>
        _rows.Keys.Where(id => Load(id).Status is SagaStatus.Running or SagaStatus.Compensating);

    public string Raw(Guid id) => JsonSerializer.Serialize(Load(id), new JsonSerializerOptions { WriteIndented = true });
}

public interface ISagaStep
{
    string Name { get; }

    /// <summary>The forward action ("do").</summary>
    Task ExecuteAsync(OrderRequest order);

    /// <summary>The semantic undo ("compensate"). Not a rollback: the effect really happened and is now countered by a new action.</summary>
    Task CompensateAsync(OrderRequest order);
}

public sealed class SimulatedCrashException(string where) : Exception($"process crashed at '{where}'");

/// <summary>
/// The orchestrator: ONE place that knows the whole business flow, tells each service what to do, and decides what to
/// undo when something fails. Participants don't know about each other.
/// </summary>
public sealed class OrderSagaOrchestrator(IReadOnlyList<ISagaStep> steps, SagaStore store)
{
    /// <summary>Test hook: called at named points so a scenario can "kill the process" there.</summary>
    public Func<string, bool>? CrashWhen { get; set; }

    public int CompensationRetries { get; set; } = 3;

    public async Task<SagaState> StartAsync(OrderRequest order)
    {
        var state = new SagaState { Order = order };
        store.Save(state);
        Demo.Log("orchestrator", $"saga {state.SagaId.ToString()[..8]} started for {order.OrderId}");
        return await ContinueAsync(state);
    }

    /// <summary>What a restarted process does: load unfinished sagas from the store and continue them.</summary>
    public async Task<SagaState> ResumeAsync(Guid sagaId)
    {
        var state = store.Load(sagaId);
        Demo.Log("orchestrator", $"RESUMING saga {sagaId.ToString()[..8]}: status={state.Status}, completed=[{string.Join(", ", state.CompletedSteps)}]");
        return await ContinueAsync(state);
    }

    private async Task<SagaState> ContinueAsync(SagaState state)
    {
        // ---- forward phase ------------------------------------------------------------------------------------
        while (state.Status == SagaStatus.Running && state.NextStep < steps.Count)
        {
            var step = steps[state.NextStep];
            Demo.Log("orchestrator", $"-> step {state.NextStep + 1}/{steps.Count}: {step.Name}");

            try
            {
                await step.ExecuteAsync(state.Order);                       // <-- breakpoint: the command to a participant
                CrashIf($"during:{step.Name}");                              // effect happened, but we have not recorded it yet!
            }
            catch (SimulatedCrashException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Demo.Log("orchestrator", $"step {step.Name} FAILED: {ex.Message} -> start compensating");
                state.Status = SagaStatus.Compensating;
                state.Failure = $"{step.Name}: {ex.Message}";
                store.Save(state);
                break;
            }

            state.CompletedSteps.Add(step.Name);
            state.NextStep++;
            store.Save(state);                                               // persist progress BEFORE doing the next thing
            CrashIf($"after:{step.Name}");
        }

        if (state.Status == SagaStatus.Running)
        {
            state.Status = SagaStatus.Completed;
            store.Save(state);
            Demo.Log("orchestrator", "saga COMPLETED");
            return state;
        }

        // ---- compensation phase: undo completed steps in REVERSE order -------------------------------------------
        if (state.Status == SagaStatus.Compensating)
        {
            await CompensateAsync(state);
        }

        return state;
    }

    private async Task CompensateAsync(SagaState state)
    {
        for (var i = state.CompletedSteps.Count - 1; i >= 0; i--)
        {
            var step = steps.Single(s => s.Name == state.CompletedSteps[i]);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Demo.Log("orchestrator", $"<- compensate {step.Name}" + (attempt > 1 ? $" (attempt {attempt})" : ""));
                    await step.CompensateAsync(state.Order);
                    break;
                }
                catch (Exception ex) when (attempt < CompensationRetries)
                {
                    Demo.Log("orchestrator", $"compensation of {step.Name} failed ({ex.Message}), retrying");
                    await Task.Delay(100 * attempt);
                }
                catch (Exception ex)
                {
                    // A compensation that never succeeds cannot be solved by code alone. Park the saga and alert a human.
                    Demo.Log("orchestrator", $"compensation of {step.Name} keeps failing: {ex.Message}");
                    state.Status = SagaStatus.NeedsManualIntervention;
                    store.Save(state);
                    return;
                }
            }

            state.CompletedSteps.RemoveAt(i);
            store.Save(state);
        }

        state.Status = SagaStatus.Compensated;
        store.Save(state);
        Demo.Log("orchestrator", $"saga COMPENSATED (business failure: {state.Failure})");
    }

    private void CrashIf(string point)
    {
        if (CrashWhen?.Invoke(point) == true)
        {
            throw new SimulatedCrashException(point);
        }
    }
}

// ---- the concrete steps: thin adapters from "saga step" to "participant call" -----------------------------------------

public sealed class ReserveInventoryStep(InventoryService inventory) : ISagaStep
{
    public string Name => "ReserveInventory";
    public Task ExecuteAsync(OrderRequest o) => inventory.ReserveAsync(o.OrderId, o.Sku, o.Quantity);
    public Task CompensateAsync(OrderRequest o) => inventory.ReleaseAsync(o.OrderId);
}

public sealed class ChargePaymentStep(PaymentService payment) : ISagaStep
{
    public string Name => "ChargePayment";
    public Task ExecuteAsync(OrderRequest o) => payment.ChargeAsync(o.OrderId, o.Amount);
    public Task CompensateAsync(OrderRequest o) => payment.RefundAsync(o.OrderId);
}

public sealed class ScheduleShippingStep(ShippingService shipping) : ISagaStep
{
    public string Name => "ScheduleShipping";
    public Task ExecuteAsync(OrderRequest o) => shipping.ScheduleAsync(o.OrderId);
    public Task CompensateAsync(OrderRequest o) => shipping.CancelAsync(o.OrderId);
}
