using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Yosuga.Server.Control;

namespace Yosuga.Server.Api;

internal static class ApiEndpoints
{
    public static void AddYosugaApi(this IServiceCollection services)
    {
        services.AddSingleton<ApiContract>();
        services.AddSingleton<OperationService>();
        services.AddMcpServer().WithHttpTransport(options => options.Stateless = true)
            .WithListToolsHandler((context, cancellation) =>
            {
                var contract = context.Services!.GetRequiredService<ApiContract>();
                return ValueTask.FromResult(new ListToolsResult
                {
                    Tools = contract.Operations.Where(op => op.Mcp).Select(op => new Tool
                    {
                        Name = op.Name,
                        Description = op.Name.Replace('_', ' '),
                        InputSchema = contract.Schema(op.Input),
                        OutputSchema = contract.Schema(op.Output),
                        Annotations = new ToolAnnotations
                        {
                            ReadOnlyHint = IsRead(op.Name), DestructiveHint = op.Name.StartsWith("delete_"),
                            OpenWorldHint = false
                        }
                    }).ToArray()
                });
            })
            .WithCallToolHandler((context, cancellation) =>
            {
                var services = context.Services!;
                var contract = services.GetRequiredService<ApiContract>();
                var request = context.Params!;
                var operation = contract.Operations.FirstOrDefault(op => op.Mcp && op.Name == request.Name)
                    ?? throw new McpProtocolException("Unknown tool.", McpErrorCode.InvalidParams);
                var lifecycle = services.GetRequiredService<ServerLifecycle>();
                using var lease = lifecycle.TryEnter(isMcp: operation.Name != "get_version");
                var reply = lease is null ? OperationService.Error(503,
                    lifecycle.State == ServerState.Paused ? "SERVER_PAUSED" : "SERVER_STOPPING")
                    : services.GetRequiredService<OperationService>().Invoke(operation,
                        JsonSerializer.SerializeToElement(request.Arguments ?? new Dictionary<string, JsonElement>()),
                        http: false, cancellation);
                return ValueTask.FromResult(new CallToolResult
                {
                    Content = [new TextContentBlock { Text = reply.Body.GetRawText() }],
                    StructuredContent = reply.Body,
                    IsError = reply.Status >= 400
                });
            });
    }

    public static void MapYosugaApi(this WebApplication app)
    {
        var contract = app.Services.GetRequiredService<ApiContract>();
        foreach (var operation in contract.Operations)
            app.MapMethods(operation.Path, [operation.Method], (HttpContext context, OperationService operations) =>
                CallHttp(context, operation, operations));
        app.MapMcp("/mcp");
    }

    private static bool IsRead(string operation) =>
        operation.StartsWith("get_", StringComparison.Ordinal) ||
        operation.StartsWith("list_", StringComparison.Ordinal) || operation == "search_records";

    private static async Task<IResult> CallHttp(HttpContext context, ApiOperation operation,
        OperationService service)
    {
        var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (Match parameter in Regex.Matches(operation.Path, @"\{(\w+)\}"))
        {
            var key = parameter.Groups[1].Value;
            args[key] = JsonSerializer.SerializeToElement(context.Request.RouteValues[key]?.ToString());
        }
        try
        {
            if (operation.Method is "GET" or "DELETE")
            {
                if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()
                    ?.CanHaveBody == true)
                    return Invalid();
            }
            else
            {
                if (!context.Request.HasJsonContentType())
                    return Send(OperationService.Error(415, "UNSUPPORTED_MEDIA_TYPE"));
                using var body = await JsonDocument.ParseAsync(context.Request.Body,
                    cancellationToken: context.RequestAborted);
                if (body.RootElement.ValueKind != JsonValueKind.Object)
                    return Invalid();
                foreach (var property in body.RootElement.EnumerateObject())
                    if (!args.TryAdd(property.Name, property.Value.Clone()))
                        return Invalid();
            }
            if (context.Request.Query.Count != 0)
                return Invalid();
            return Send(service.Invoke(operation, JsonSerializer.SerializeToElement(args),
                http: true, context.RequestAborted));
        }
        catch (JsonException) { return Invalid(); }
    }

    private static IResult Invalid() => Send(OperationService.Error(400, "INVALID_ARGUMENT"));
    private static IResult Send(ApiReply reply) => Results.Json(reply.Body, statusCode: reply.Status);
}
