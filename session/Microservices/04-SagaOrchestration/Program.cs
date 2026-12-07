using Session.SagaOrchestration;
using Session.Shared;

return await Demo.RunAsync("Checkout: reserve stock → charge card → book delivery", args,
    new Scenario("happy", "Everything works", Scenarios.HappyPath),
    new Scenario("payment-declined", "Card declined — release the reserved stock", Scenarios.PaymentDeclined),
    new Scenario("shipping-fails", "No delivery slot — refund and release stock", Scenarios.ShippingFails),
    new Scenario("crash", "App dies after charging — restart without double charge", Scenarios.CrashAndRecover));
