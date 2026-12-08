# SubscriptionOnboarding sample

An ASP.NET Core application that onboards a new subscriber with a Varig workflow. The workflow keeps its state in PostgreSQL, so a run continues after the application restarts.

## What the workflow does

[`SubscriptionOnboarding`](SubscriptionOnboarding.cs) runs these operations:

1. `provision` creates the customer's service. It retries a failure up to 5 times. The workflow then adds the undo action `deprovision` to its [compensation](../../docs/articles/compensation.md).
2. `charge` charges the order. It retries an outage, but not a declined card. When the charge fails, the workflow runs its undo actions: it deprovisions the service and ends with `PaymentFailed`. When the charge succeeds, the workflow adds the undo action `refund`.
3. `provision-confirmed` waits up to 2 hours for the provisioning system to confirm the service. When no confirmation comes, the workflow runs its undo actions, newest first: it refunds the order, deprovisions the service, and ends with `ProvisioningTimedOut`. When the confirmation comes, the service is live, so the workflow clears its undo actions: a later failure does not undo the onboarding.
4. `trial-period` sleeps until the trial ends: 14 days, or 1 minute in Development.
5. `trial-ending-email` emails the customer, and the workflow ends with `Completed`.

The services in [`Services`](Services) only log what they do. Each step gives its idempotency key to the service, so a real service can ignore a second call for the same step.

## Run it

You need the .NET SDK in [`global.json`](../../global.json) and Docker. Run the commands from the repository root.

1. Start PostgreSQL:

   ```bash
   docker run --name varig-onboarding -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=onboarding -p 5432:5432 -d postgres:18
   ```

2. Start the application. In Development, it applies its migrations when it starts.

   ```bash
   dotnet run --project samples/SubscriptionOnboarding
   ```

   On the first start, EF Core logs one failed query: it looks for its migrations history table before it creates the table.

3. Start an onboarding:

   ```bash
   curl -X POST http://localhost:5080/onboardings -H "Content-Type: application/json" -d '{"orderId":"1001","customerId":"customer-42","plan":"pro"}'
   ```

   The log shows the new service: `Provisioned service svc-ea438b2a`. The run now waits for the confirmation.

4. Confirm the service, as the provisioning system would:

   ```bash
   curl -X POST http://localhost:5080/services/svc-ea438b2a/confirmation
   ```

5. See where the run is:

   ```bash
   curl http://localhost:5080/onboardings/1001
   ```

   After the 1-minute trial, `status` is `Completed`, and the log shows the email.

[`SubscriptionOnboarding.http`](SubscriptionOnboarding.http) has the same requests for the HTTP client in Visual Studio, Rider, or VS Code.

Stop the application while a run waits, and then start it again. The run continues where it stopped.

## Tests

[`SubscriptionOnboarding.Tests`](../SubscriptionOnboarding.Tests) tests the workflow in memory with `Varig.Testing`. The tests need no database and do not wait on real time. They cover the trial, a declined charge, an outage, the timeout, and a crash during the charge. One more test fails when Varig's tables change and the sample has no migration for the change.

```bash
dotnet test --project samples/SubscriptionOnboarding.Tests
```

To add that migration, use the [EF Core tools](https://learn.microsoft.com/ef/core/cli/dotnet):

```bash
dotnet ef migrations add <Name> --project samples/SubscriptionOnboarding
```
