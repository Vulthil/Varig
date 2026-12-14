using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Testcontainers.RabbitMq;
using Testcontainers.Xunit;
using Xunit.Sdk;

namespace Varig.RabbitMq.Tests.Fixtures;

public sealed class RabbitMqServer(IMessageSink messageSink)
    : ContainerFixture<Testcontainers.RabbitMq.RabbitMqBuilder, RabbitMqContainer>(messageSink)
{
    private const string UserName = "varig";
    private const string Password = "varig";
    private const ushort ManagementPort = 15672;

    private readonly HttpClient _management = new();
    private int _virtualHostCount;

    // Each test gets a virtual host of its own, so the exchanges named after events and messages never carry another
    // test's messages.
    public async Task<string> CreateVirtualHostAsync()
    {
        var name = NewVirtualHostName();
        await CreateVirtualHostAsync(name);
        return GetConnectionString(name);
    }

    public async Task CreateVirtualHostAsync(string name)
    {
        await PutAsync($"api/vhosts/{name}", new { });
        await PutAsync($"api/permissions/{name}/{UserName}", new { configure = ".*", write = ".*", read = ".*" });
    }

    public string NewVirtualHostName() => $"test_{Interlocked.Increment(ref _virtualHostCount)}";

    public string GetConnectionString(string virtualHost) =>
        new UriBuilder(Container.GetConnectionString()) { Path = virtualHost }.Uri.ToString();

    protected override Testcontainers.RabbitMq.RabbitMqBuilder Configure() =>
        new Testcontainers.RabbitMq.RabbitMqBuilder("rabbitmq:4.4-management")
            .WithUsername(UserName)
            .WithPassword(Password)
            .WithPortBinding(ManagementPort, assignRandomHostPort: true);

    protected override ValueTask DisposeAsyncCore()
    {
        _management.Dispose();
        return base.DisposeAsyncCore();
    }

    private async Task PutAsync(string path, object body)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri($"http://{Container.Hostname}:{Container.GetMappedPublicPort(ManagementPort)}/{path}"))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{UserName}:{Password}")));
        using var response = await _management.SendAsync(request, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
