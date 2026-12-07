using Session.OutboxInbox;
using Session.Shared;

return await Demo.RunAsync("Checkout event must not be lost or invented", args,
    new Scenario("dual-write", "Save then crash / publish then fail — both break checkout", Scenarios.DualWriteProblem),
    new Scenario("outbox", "Save order + 'message to send' in one DB commit", Scenarios.OutboxFixesIt),
    new Scenario("duplicates", "Relay crashes after publish — inbox stops double ship", Scenarios.RelayDuplicates),
    new Scenario("inbox", "Consumer fails mid-way — retry still one shipment", Scenarios.InboxIdempotency),
    new Scenario("end-to-end", "10 checkouts + duplicates + crash — still 10 shipments", Scenarios.EndToEnd));
