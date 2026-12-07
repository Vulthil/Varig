using Varig.Analyzers.Tests.Fixtures;

namespace Varig.Analyzers.Tests;

public sealed class DirectIoAnalyzerTests
{
    private const string Services = """
        using System.Data;
        using System.Data.Common;
        using System.Diagnostics;
        using System.IO;
        using System.Net;
        using System.Net.Http;
        using System.Net.Http.Json;
        using System.Net.Sockets;
        using Microsoft.EntityFrameworkCore;

        sealed class Order
        {
            public int Id { get; set; }
        }

        sealed class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
        {
            public DbSet<Order> Orders => Set<Order>();
        }

        static class Sql
        {
            public static Task<int> CountRowsAsync(this IDbConnection connection, string table) => Task.FromResult(0);
        }

        """;

    [Theory]
    [InlineData("await [|client.GetStringAsync(input)|];")]
    [InlineData("await [|client.GetFromJsonAsync<string>(input)|];")]
    [InlineData("[|File.ReadAllText(input)|];")]
    [InlineData("[|Directory.CreateDirectory(input)|];")]
    [InlineData("_ = [|new FileInfo(input).Length|];")]
    [InlineData("await using var stream = [|new FileStream(input, FileMode.Open)|];")]
    [InlineData("_ = [|orders.Orders|].Count();")]
    [InlineData("await [|orders.SaveChangesAsync()|];")]
    [InlineData("await [|connection.OpenAsync()|];")]
    [InlineData("await [|connection.CountRowsAsync(input)|];")]
    [InlineData("await using var opened = await [|dataSource.OpenConnectionAsync()|];")]
    [InlineData("await [|tcpClient.ConnectAsync(input, 443)|];")]
    [InlineData("[|udpClient.Send(new byte[1], 1)|];")]
    [InlineData("[|socket.Connect(input, 443)|];")]
    [InlineData("[|Process.Start(input)|];")]
    public async Task IoThatRunAsyncDoesIsReported(string statement)
    {
        // Arrange
        var markup = $$"""
            {{Services}}
            sealed class Onboarding(
                HttpClient client,
                OrderDbContext orders,
                DbConnection connection,
                DbDataSource dataSource,
                TcpClient tcpClient,
                UdpClient udpClient,
                Socket socket) : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    {{statement}}
                    return input;
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<DirectIoAnalyzer>(markup);
    }

    [Theory]
    [InlineData("await client.GetStringAsync(input);", "'HttpClient.GetStringAsync()'")]
    [InlineData("await client.GetFromJsonAsync<string>(input);", "'HttpClient.GetFromJsonAsync()'")]
    [InlineData("_ = orders.Orders.Count();", "'OrderDbContext.Orders'")]
    [InlineData("await connection.CountRowsAsync(input);", "'IDbConnection.CountRowsAsync()'")]
    [InlineData("await using var stream = new FileStream(input, FileMode.Open);", "'new FileStream()'")]
    public async Task TheDiagnosticNamesTheMemberThatDoesIo(string statement, string member)
    {
        // Arrange
        var source = $$"""
            {{Services}}
            sealed class Onboarding(HttpClient client, OrderDbContext orders, DbConnection connection)
                : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    {{statement}}
                    return input;
                }
            }
            """;

        // Act
        var diagnostics = await AnalyzerVerifier.AnalyzeAsync<DirectIoAnalyzer>(source);

        // Assert
        diagnostics.ShouldHaveSingleItem().GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            .ShouldStartWith($"{member} does I/O outside a step");
    }

    [Fact]
    public async Task IoThatCreatesTheWorkflowIsReported()
    {
        // Arrange
        const string Markup = Services + """
            sealed class Onboarding : Workflow<string, string>
            {
                private readonly string _template = [|File.ReadAllText("welcome.txt")|];
                private readonly int _orderCount;

                public Onboarding(OrderDbContext orders) => _orderCount = [|orders.Orders|].Count();

                public string[] Templates { get; } = [|Directory.GetFiles("templates")|];

                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    Task.FromResult($"{_template} {_orderCount} {Templates.Length}");
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<DirectIoAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatRunAsyncCallsIsReported()
    {
        // Arrange
        const string Markup = Services + """
            sealed class Onboarding(HttpClient client) : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) => FetchAsync(input);

                private Task<string> FetchAsync(string url) => [|client.GetStringAsync(url)|];
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<DirectIoAnalyzer>(Markup);
    }

    [Fact]
    public async Task IoInsideAStepIsNotReported()
    {
        // Arrange
        const string Markup = Services + """
            sealed class Onboarding(HttpClient client, OrderDbContext orders) : Workflow<string, string>
            {
                public override async Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var page = await context.StepAsync("fetch", step => client.GetStringAsync(input, step.CancellationToken));
                    await context.StepAsync("save", async step =>
                    {
                        orders.Orders.Add(new Order());
                        await orders.SaveChangesAsync(step.CancellationToken);
                    });
                    return page;
                }
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<DirectIoAnalyzer>(Markup);
    }

    [Fact]
    public async Task AHelperThatOnlyAStepCallsIsNotReported()
    {
        // Arrange
        const string Markup = Services + """
            sealed class Onboarding(HttpClient client) : Workflow<string, string>
            {
                public override Task<string> RunAsync(string input, IWorkflowContext context) =>
                    context.StepAsync("fetch", _ => FetchAsync(input));

                private Task<string> FetchAsync(string url) => client.GetStringAsync(url);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<DirectIoAnalyzer>(Markup);
    }

    [Fact]
    public async Task ANewClientCodeWithoutIoAndCodeOutsideAWorkflowAreNotReported()
    {
        // Arrange
        const string Markup = Services + """
            sealed class Onboarding : Workflow<string, string>
            {
                private readonly HttpClient _client = new();

                public override Task<string> RunAsync(string input, IWorkflowContext context)
                {
                    var file = new FileInfo(Path.Combine("templates", input));
                    using var buffer = new MemoryStream();
                    buffer.WriteByte(1);
                    using var reader = new StringReader(input);
                    Console.WriteLine(reader.ReadLine());
                    return Task.FromResult($"{_client} {file} {buffer.Length} {HttpStatusCode.OK}");
                }
            }

            sealed class Gateway(HttpClient client)
            {
                private readonly string _settings = File.ReadAllText("gateway.json");

                public Task<string> FetchAsync(string url) => client.GetStringAsync(url + _settings);
            }
            """;

        // Act & Assert
        await AnalyzerVerifier.VerifyAsync<DirectIoAnalyzer>(Markup);
    }
}
