using Session.OutboxInbox;
using Session.Shared;

return await Demo.RunAsync("Transactional Outbox + Inbox (reliable messaging)", args,
    new Scenario("dual-write", "The dual-write problem (lost event / ghost event)", Scenarios.DualWriteProblem),
    new Scenario("outbox", "Outbox: one transaction for state + message", Scenarios.OutboxFixesIt),
    new Scenario("duplicates", "Relay crash => duplicates (with and without inbox)", Scenarios.RelayDuplicates),
    new Scenario("inbox", "Inbox: idempotent consumer, rollback + retry", Scenarios.InboxIdempotency),
    new Scenario("end-to-end", "Everything together under duplicates and crashes", Scenarios.EndToEnd));
