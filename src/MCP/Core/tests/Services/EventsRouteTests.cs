using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Services;

/// Unit 0 (timer registry plan): the events/* route. The SDK has no events types, so events/* is answered by an incoming
/// message filter. The server declares the capability in McpServerOptions.Capabilities.Extensions. The filter answers only
/// requests whose _meta declares the client capability, and passes all other requests on, so they get -32601.
public sealed class EventsRouteTests
{
    private const string EventsId = "io.modelcontextprotocol/events";
    private const string ClientCapsKey = "io.modelcontextprotocol/clientCapabilities";

    private static bool ClientDeclaresEvents(JsonRpcRequest request) =>
        request.Params?["_meta"]?[ClientCapsKey]?["extensions"]?[EventsId] is not null;

    private static async Task<McpClient> StartAsync(bool declareExtension)
    {
        var services = new ServiceCollection();
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        services.Configure<McpServerOptions>(options =>
        {
            if (declareExtension)
            {
                options.Capabilities ??= new ServerCapabilities();
                options.Capabilities.Extensions ??= new Dictionary<string, object>();
                options.Capabilities.Extensions[EventsId] = JsonSerializer.SerializeToElement(new { });
            }

            options.Filters.Message.IncomingFilters.Add(next => async (context, ct) =>
            {
                if (context.JsonRpcMessage is JsonRpcRequest request && request.Method == "events/list" && ClientDeclaresEvents(request))
                {
                    await context.Server.SendMessageAsync(new JsonRpcResponse
                    {
                        Id = request.Id,
                        Result = JsonNode.Parse("{\"events\":[],\"resultType\":\"complete\"}"),
                    }, ct);
                    return;
                }

                await next(context, ct);
            });
        });
        services.AddMcpServer().WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());

        var server = services.BuildServiceProvider().GetRequiredService<McpServer>();
        _ = server.RunAsync();
        return await McpClient.CreateAsync(new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()));
    }

    private static JsonRpcRequest EventsListRequest(string id, bool declare) => new()
    {
        Id = new RequestId(id),
        Method = "events/list",
        Params = JsonNode.Parse(declare
            ? "{\"_meta\":{\"io.modelcontextprotocol/clientCapabilities\":{\"extensions\":{\"io.modelcontextprotocol/events\":{}}}}}"
            : "{}"),
    };

    [Fact]
    public async Task ServerAdvertisesTheEventsExtensionWhenDeclared()
    {
        await using var client = await StartAsync(declareExtension: true);

        Assert.True(client.ServerCapabilities.Extensions?.ContainsKey(EventsId));
    }

    [Fact]
    public async Task ServerDoesNotAdvertiseTheEventsExtensionByDefault()
    {
        await using var client = await StartAsync(declareExtension: false);

        Assert.False(client.ServerCapabilities.Extensions?.ContainsKey(EventsId) ?? false);
    }

    [Fact]
    public async Task EventsListIsAnsweredForAClientThatDeclaresTheExtension()
    {
        await using var client = await StartAsync(declareExtension: true);

        var response = await client.SendRequestAsync(EventsListRequest("1", declare: true));

        Assert.Equal("complete", response.Result?["resultType"]?.GetValue<string>());
    }

    [Fact]
    public async Task EventsListIsMethodNotFoundForAClientThatDoesNotDeclareTheExtension()
    {
        await using var client = await StartAsync(declareExtension: true);

        var ex = await Assert.ThrowsAsync<McpProtocolException>(() => client.SendRequestAsync(EventsListRequest("2", declare: false)));

        Assert.Equal(McpErrorCode.MethodNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task AnUnknownEventsMethodIsMethodNotFound()
    {
        await using var client = await StartAsync(declareExtension: true);

        var ex = await Assert.ThrowsAsync<McpProtocolException>(() => client.SendRequestAsync(new JsonRpcRequest
        {
            Id = new RequestId("3"),
            Method = "events/poll",
            Params = JsonNode.Parse("{\"_meta\":{\"io.modelcontextprotocol/clientCapabilities\":{\"extensions\":{\"io.modelcontextprotocol/events\":{}}}}}"),
        }));

        Assert.Equal(McpErrorCode.MethodNotFound, ex.ErrorCode);
    }
}
