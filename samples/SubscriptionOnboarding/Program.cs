using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Onboarding;
using Onboarding.Services;
using Varig;
using Varig.Npgsql;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Onboarding")
    ?? throw new InvalidOperationException("Set the connection string 'Onboarding'.");
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddVarig(varig => varig
    .AddWorkflow<SubscriptionOnboarding>()
    .UseNpgsql<AppDbContext>());

builder.Services.AddSingleton<IProvisioning, SimulatedProvisioning>();
builder.Services.AddSingleton<IPayments, SimulatedPayments>();
builder.Services.AddSingleton<IEmailSender, SimulatedEmailSender>();
builder.Services.Configure<OnboardingOptions>(builder.Configuration.GetSection("Onboarding"));
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

// The sample creates its tables at startup, so one command runs it. An application in production applies its
// migrations before it deploys, for example with a migration bundle.
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.MapOnboardingEndpoints();

app.Run();
