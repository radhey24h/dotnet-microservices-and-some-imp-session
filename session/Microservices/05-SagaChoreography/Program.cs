using Session.SagaChoreography;
using Session.Shared;

return await Demo.RunAsync("Checkout with events only (no orchestrator)", args,
    new Scenario("happy", "Events flow: placed → reserved → paid → shipped", Scenarios.HappyPath),
    new Scenario("payment-declined", "Card declined — stock released by event", Scenarios.PaymentDeclined),
    new Scenario("shipping-fails", "Delivery fails — refund then release via events", Scenarios.ShippingFails),
    new Scenario("duplicates", "Message arrives twice — customer charged 4x without inbox", Scenarios.DuplicateDeliveries),
    new Scenario("stuck", "Payment service crashes — order stuck PENDING", Scenarios.StuckSaga));
