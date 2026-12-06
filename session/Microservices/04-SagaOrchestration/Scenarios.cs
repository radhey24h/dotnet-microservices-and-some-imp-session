using Session.Shared;

namespace Session.SagaOrchestration;

public static class Scenarios
{
    private sealed class World
    {
        public InventoryService Inventory { get; } = new();
        public PaymentService Payment { get; } = new();
        public ShippingService Shipping { get; } = new();
        public SagaStore Store { get; } = new();

        public OrderSagaOrchestrator CreateOrchestrator() => new(
            [new ReserveInventoryStep(Inventory), new ChargePaymentStep(Payment), new ScheduleShippingStep(Shipping)],
            Store);

        public void PrintInvariants(string sku = "KB-1") =>
            Demo.Info($"  world now: stock[{sku}]={Inventory.Stock(sku)} (started at {(sku == "KB-1" ? 10 : 0)}), " +
                      $"active charges={Payment.ActiveCharges}, active shipments={Shipping.ActiveShipments}");
    }

    // =========================================================================================== 1
    public static async Task HappyPath()
    {
        var world = new World();
        var saga = await world.CreateOrchestrator().StartAsync(new OrderRequest("ORD-1", "KB-1", 2, 99.90m));

        world.PrintInvariants();
        Demo.Info($"  final status: {saga.Status}");
        Demo.Lesson("Orchestration reads like a script: reserve -> charge -> ship. The flow lives in ONE class, which is easy to read, test and debug.");
    }

    // =========================================================================================== 2
    public static async Task PaymentDeclined()
    {
        var world = new World();
        var saga = await world.CreateOrchestrator().StartAsync(new OrderRequest("ORD-2", "KB-1", 1, 5_000m));   // above the 1000 limit

        world.PrintInvariants();
        Demo.Info($"  final status: {saga.Status}  (reason: {saga.Failure})");
        Demo.Lesson("There is no distributed transaction to ROLL BACK. Inventory was really reserved; the saga compensates with a new action (release). Compensation is a business-level undo.");
    }

    // =========================================================================================== 3
    public static async Task ShippingFails()
    {
        var world = new World { Shipping = { NoCarrierAvailable = true } };
        var saga = await world.CreateOrchestrator().StartAsync(new OrderRequest("ORD-3", "KB-1", 3, 120m));

        world.PrintInvariants();
        Demo.Info($"  final status: {saga.Status}  (reason: {saga.Failure})");
        Demo.Lesson("Compensations run in REVERSE order: refund first, then release the stock. The later the failure, the more there is to undo.");
    }

    // =========================================================================================== 4
    public static async Task CrashAndRecover()
    {
        var world = new World();
        var order = new OrderRequest("ORD-4", "KB-1", 1, 49m);

        Demo.Step("The orchestrator process dies right AFTER charging the card but BEFORE recording that step");
        var orchestrator = world.CreateOrchestrator();
        orchestrator.CrashWhen = point => point == "during:ChargePayment";

        try
        {
            await orchestrator.StartAsync(order);
        }
        catch (SimulatedCrashException ex)
        {
            Demo.Bad($"  *** {ex.Message} ***");
        }

        // The saga was saved when it started. A real system finds unfinished sagas with a query (WHERE status IN (Running, Compensating)).
        var sagaId = world.Store.UnfinishedIds().Single();

        Demo.Step("What the database says about the saga after the crash:");
        Demo.Info(world.Store.Raw(sagaId));
        Demo.Info($"  (but the customer WAS charged: active charges = {world.Payment.ActiveCharges})");

        Demo.Step("A new process starts, finds the unfinished saga and resumes it");
        var recovered = await world.CreateOrchestrator().ResumeAsync(sagaId);

        world.PrintInvariants();
        Demo.Info($"  final status: {recovered.Status};  payment service was asked to charge {world.Payment.ChargeCalls} times, money taken {world.Payment.ActiveCharges} time(s)");
        Demo.Lesson("Persisted saga state gives crash recovery, but it means STEPS CAN RUN TWICE (at-least-once). That is why every participant command must be idempotent (see demo 06 and 07).");
    }

    // =========================================================================================== 5
    public static async Task CompensationRetries()
    {
        var world = new World { Shipping = { NoCarrierAvailable = true } };
        world.Payment.RefundFailuresRemaining = 2;   // the payment provider times out twice, then works

        var saga = await world.CreateOrchestrator().StartAsync(new OrderRequest("ORD-5", "KB-1", 1, 75m));
        world.PrintInvariants();
        Demo.Info($"  final status: {saga.Status}");

        Demo.Step("Now the refund NEVER works (3 attempts, then give up)");
        world = new World { Shipping = { NoCarrierAvailable = true } };
        world.Payment.RefundFailuresRemaining = int.MaxValue;
        saga = await world.CreateOrchestrator().StartAsync(new OrderRequest("ORD-6", "KB-1", 1, 75m));
        world.PrintInvariants();
        Demo.Bad($"  final status: {saga.Status}  -> an operator is paged; the customer is still charged");

        Demo.Lesson("Compensations must be retried until they succeed. If they cannot, the saga must stop in a visible state (alert, dead-letter, manual queue). Never silently drop a failed compensation.");
    }
}
