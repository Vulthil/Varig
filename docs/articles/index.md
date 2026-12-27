# Introduction

Varig runs workflows: C# methods whose steps are journaled to your database. After a crash, another instance replays the workflow from the top. Completed steps return their saved result instead of running again, and execution continues at the first unfinished step.

Varig is in early development. Start with [Getting started](getting-started.md), which builds a small application step by step.

- [Concepts](concepts.md) shows the workflow API.
- [Compensation](compensation.md) shows how to undo completed steps when a later step fails.
- [Child workflows](child-workflows.md) shows how a workflow starts other workflows and uses their results.
- [Messaging](messaging.md) shows how a workflow sends messages through an outbox, and how events from a broker wake it.
- [Sagas](sagas.md) shows a workflow that an event starts, and that takes its events in any order.
- [Determinism rules](determinism.md) shows what workflow code may do outside a step, and how to change a workflow while runs are parked.
- [PostgreSQL](postgresql.md) shows how to keep runs in your database.
- [SQL Server](sqlserver.md) shows the same for SQL Server and Azure SQL.
- [RabbitMQ](rabbitmq.md) shows how messages and events go through RabbitMQ.
- [Testing](testing.md) shows how to test a workflow.
- [Analyzers](analyzers.md) shows the build-time checks for workflow code.

The [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/tree/main/samples/SubscriptionOnboarding) is a complete application with tests.
