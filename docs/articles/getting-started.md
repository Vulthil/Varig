# Getting started

This guide builds a small ASP.NET Core application with one workflow. A new user signs up. The workflow emails a confirmation link, waits up to a day for the user to confirm, and emails a welcome message a minute later. You run it against PostgreSQL, stop it in the middle, and see it continue where it stopped.

You need the .NET 10 SDK or later and Docker.

## Create the project

```shell
dotnet new web -n Signup
cd Signup
dotnet add package Varig.Npgsql --prerelease
dotnet add package Varig.Analyzers --prerelease
dotnet add package Microsoft.EntityFrameworkCore.Design
```

`Varig.Npgsql` brings `Varig` and `Varig.EntityFrameworkCore` with it. `Varig.Analyzers` checks your workflow code while you build. `Microsoft.EntityFrameworkCore.Design` lets the EF Core tools create a migration.

Varig uses the EF Core version of your target framework: EF Core 11 on .NET 11, and EF Core 10 on .NET 10. The design package must have the same major version. The last command gets EF Core 11. If your project targets .NET 10, add `--version "10.*"` to it.

> [!NOTE]
> The packages arrive on NuGet with the first preview. Until then, clone the [repository](https://github.com/Vulthil/Varig) and reference its projects, as the [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/blob/main/samples/SubscriptionOnboarding/SubscriptionOnboarding.csproj) does.

## Write the workflow

The workflow takes the new account as its input:

```csharp
public sealed record SignupInput(string AccountId, string Email);
```

It ends with an outcome. The store keeps the outcome as JSON. The string converter stores the member's name, so an outcome that you add later in any position keeps the stored outcomes readable:

```csharp
using System.Text.Json.Serialization;

[JsonConverter(typeof(JsonStringEnumConverter<SignupOutcome>))]
public enum SignupOutcome
{
    Confirmed,
    NotConfirmed,
}
```

The user confirms with an event:

```csharp
public sealed record EmailConfirmed(string AccountId);
```

The workflow sends email through a service. A real service uses the idempotency key to send each email only once, also when Varig calls it twice for the same step. In this guide, the service only logs:

```csharp
public interface IEmailSender
{
    Task SendAsync(string to, string subject, string idempotencyKey, CancellationToken cancellationToken);
}

public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string idempotencyKey, CancellationToken cancellationToken)
    {
        logger.LogInformation("Sent '{Subject}' to {To} with idempotency key {IdempotencyKey}", subject, to, idempotencyKey);
        return Task.CompletedTask;
    }
}
```

Now the workflow. Each durable operation has a name that never changes:

```csharp
using Varig;

public sealed class AccountSignup(IEmailSender emailSender) : Workflow<SignupInput, SignupOutcome>
{
    private static readonly RetryPolicy Retry = RetryPolicy.Exponential(maxAttempts: 5);

    public override async Task<SignupOutcome> RunAsync(SignupInput input, IWorkflowContext context)
    {
        await context.StepAsync(
            "confirmation-email",
            step => emailSender.SendAsync(input.Email, "Confirm your email address", step.IdempotencyKey, step.CancellationToken),
            Retry);

        var confirmed = await context.WaitForEventAsync<EmailConfirmed>(
            "email-confirmed", correlationKey: input.AccountId, timeout: TimeSpan.FromDays(1));
        if (confirmed is null)
        {
            return SignupOutcome.NotConfirmed;
        }

        await context.SleepAsync("welcome-delay", TimeSpan.FromMinutes(1));

        await context.StepAsync(
            "welcome-email",
            step => emailSender.SendAsync(input.Email, "Welcome aboard", step.IdempotencyKey, step.CancellationToken),
            Retry);

        return SignupOutcome.Confirmed;
    }
}
```

- `StepAsync` runs the code that changes something outside the workflow. Varig saves the step's result in a journal. When the step throws, the retry policy runs it again, with up to 5 attempts in all.
- `WaitForEventAsync` parks the run until an `EmailConfirmed` event with the account id arrives. After a day without the event, it returns `null`.
- `SleepAsync` parks the run for a minute. A real application waits days here. A parked run uses no memory and no thread.

## Keep the runs in your database

Varig keeps its runs in tables of your own `DbContext`:

```csharp
using Microsoft.EntityFrameworkCore;
using Varig.EntityFrameworkCore;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyVarig();
}
```

## Register Varig and add the endpoints

Replace `Program.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Varig;
using Varig.Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Signup")
    ?? throw new InvalidOperationException("Set the connection string 'Signup'.");
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<AccountSignup>()
    .UseNpgsql<AppDbContext>());
builder.Services.AddSingleton<IEmailSender, LoggingEmailSender>();

var app = builder.Build();

app.MapPost("/signups", async (SignupInput input, IWorkflowClient client) =>
{
    await client.StartAsync<AccountSignup>($"signup-{input.AccountId}", input);
    return Results.Accepted();
});

app.MapPost("/signups/{accountId}/confirmation", async (string accountId, IWorkflowClient client) =>
{
    await client.PublishEventAsync(accountId, new EmailConfirmed(accountId));
    return Results.Accepted();
});

app.Run();
```

`AddVarig` also adds a background worker that executes the runs. The workflow id comes from the account id. If a client posts the same signup again, `StartAsync` returns the existing run and does not start a second one.

Add the connection string to `appsettings.Development.json`:

```json
{
  "ConnectionStrings": {
    "Signup": "Host=localhost;Port=5432;Database=signup;Username=postgres;Password=postgres"
  }
}
```

## Create the database

Start PostgreSQL:

```shell
docker run --name signup-db -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=signup -p 5432:5432 -d postgres:18
```

Create a migration for Varig's tables and apply it. If you do not have the EF Core tools yet, install them first with `dotnet tool install --global dotnet-ef`.

```shell
dotnet ef migrations add AddVarig
dotnet ef database update
```

## Run it

Start the application:

```shell
dotnet run --urls http://localhost:5080
```

In a second terminal, sign up a user:

```shell
curl -X POST http://localhost:5080/signups -H "Content-Type: application/json" -d '{"accountId":"42","email":"ada@example.com"}'
```

The application logs the first email:

```text
Sent 'Confirm your email address' to ada@example.com with idempotency key signup-42:confirmation-email
```

The run is now parked in the database. Look at it, and at its journal:

```shell
docker exec signup-db psql -U postgres -d signup -c 'SELECT "Id", "Status", "WakeAt" FROM varig_workflow_runs'
docker exec signup-db psql -U postgres -d signup -c 'SELECT "Name", "Kind", "Status" FROM varig_journal_entries'
```

```text
    Id     | Status |            WakeAt
-----------+--------+-------------------------------
 signup-42 | Parked | 2026-12-08 12:15:26.822968+00

        Name        |   Kind    |  Status
--------------------+-----------+-----------
 confirmation-email | Step      | Completed
 email-confirmed    | EventWait | Started
```

The run wakes in a day, unless the confirmation comes first. Confirm the email:

```shell
curl -X POST http://localhost:5080/signups/42/confirmation
```

The run now sleeps for a minute. Stop the application with Ctrl+C, and start it again. A minute after the confirmation, the application logs the welcome email:

```text
Sent 'Welcome aboard' to ada@example.com with idempotency key signup-42:welcome-email
```

The restarted application did not send the first email again. It read that step's result from the journal and continued after it. The run is now `Completed`, and its result is `"Confirmed"`.

## Test it

The `Varig.Testing` package runs a workflow in memory, with a clock that moves only when the test moves it. Add it to an xUnit v3 test project that references the application:

```shell
dotnet add package Varig.Testing --prerelease
```

Write a fake email sender that remembers what it sent:

```csharp
public sealed class FakeEmailSender : IEmailSender
{
    public List<string> Subjects { get; } = [];

    public Task SendAsync(string to, string subject, string idempotencyKey, CancellationToken cancellationToken)
    {
        Subjects.Add(subject);
        return Task.CompletedTask;
    }
}
```

Then test both outcomes. A day and a minute pass at once:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Varig.Testing;

public sealed class AccountSignupTests
{
    private readonly FakeEmailSender _emailSender = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    [Fact]
    public async Task AConfirmedAccountGetsTheWelcomeEmail()
    {
        await using var host = CreateHost();

        await host.StartAsync<AccountSignup>("signup-42", new SignupInput("42", "ada@example.com"), _cancellationToken);
        await host.PublishEventAsync("42", new EmailConfirmed("42"), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromMinutes(1), _cancellationToken);

        Assert.Equal(SignupOutcome.Confirmed, await host.GetResultAsync<SignupOutcome>("signup-42", _cancellationToken));
        Assert.Equal(["Confirm your email address", "Welcome aboard"], _emailSender.Subjects);
    }

    [Fact]
    public async Task AnAccountThatIsNotConfirmedInADayGetsNoWelcomeEmail()
    {
        await using var host = CreateHost();

        await host.StartAsync<AccountSignup>("signup-42", new SignupInput("42", "ada@example.com"), _cancellationToken);
        await host.AdvanceTimeAsync(TimeSpan.FromDays(1), _cancellationToken);

        Assert.Equal(SignupOutcome.NotConfirmed, await host.GetResultAsync<SignupOutcome>("signup-42", _cancellationToken));
        Assert.Equal(["Confirm your email address"], _emailSender.Subjects);
    }

    private WorkflowTestHost CreateHost() =>
        WorkflowTestHost.Create(
            varig => varig.AddWorkflow<AccountSignup>(),
            services => services.AddSingleton<IEmailSender>(_emailSender));
}
```

## Next steps

- [Concepts](concepts.md) explains steps, retries, timers, events and the worker.
- [Determinism rules](determinism.md) shows what code outside a step may do, and how to change a workflow while runs are parked.
- [Testing](testing.md) shows how to simulate a crash and check that a step is safe to run twice.
- [PostgreSQL](postgresql.md) explains the tables and how many instances share one database.
- The [SubscriptionOnboarding sample](https://github.com/Vulthil/Varig/tree/main/samples/SubscriptionOnboarding) is a larger application, with compensation and tests.
