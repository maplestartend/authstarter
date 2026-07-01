using AuthStarter.Application.Common.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Application.UnitTests.Common.Messaging;

public sealed class DispatcherTests
{
    private sealed record Ping(string Message) : IRequest<string>;

    private sealed class PingHandler : IRequestHandler<Ping, string>
    {
        public Task<string> Handle(Ping request, CancellationToken cancellationToken) =>
            Task.FromResult($"pong: {request.Message}");
    }

    [Fact]
    public async Task Send_routes_a_request_to_its_registered_handler()
    {
        var provider = new ServiceCollection()
            .AddScoped<ISender, Dispatcher>()
            .AddScoped<IRequestHandler<Ping, string>, PingHandler>()
            .BuildServiceProvider();

        var sender = provider.GetRequiredService<ISender>();

        var result = await sender.Send(new Ping("hi"), TestContext.Current.CancellationToken);

        Assert.Equal("pong: hi", result);
    }

    [Fact]
    public async Task Send_throws_when_no_handler_is_registered()
    {
        var provider = new ServiceCollection()
            .AddScoped<ISender, Dispatcher>()
            .BuildServiceProvider();

        var sender = provider.GetRequiredService<ISender>();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sender.Send(new Ping("x"), TestContext.Current.CancellationToken));
    }
}
