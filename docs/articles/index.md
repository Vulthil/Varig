# Introduction

Varig runs workflows: C# methods whose steps are journaled to your database. After a crash, another instance replays the workflow from the top. Completed steps return their saved result instead of running again, and execution continues at the first unfinished step.

Varig is in early development. [Concepts](concepts.md) shows the workflow API, [PostgreSQL](postgresql.md) shows how to keep runs in your database, [Testing](testing.md) shows how to test a workflow, and [Analyzers](analyzers.md) shows the build-time checks for workflow code. The [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/tree/main/samples/SubscriptionOnboarding) is a complete application with tests. The getting started and determinism guides arrive with the first preview.
