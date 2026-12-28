using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PulseStack.Abstractions.Security;
using PulseStack.Abstractions.Tools;
using PulseStack.Agents.Applications;
using PulseStack.AspNetCore;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.AspNetCore;

public sealed class PulseStackMcpServerTests
{
    public sealed record GreetRequest(string Name);

    public sealed class GreetingTools
    {
        [Tool("Greets someone by name.")]
        public string Greet(GreetRequest request) => $"Hello, {request.Name}!";

        [Tool("Reads the visitor count.", Name = "visitors")]
        public int Visitors(GreetRequest request) => 7;
    }

    public sealed class DangerousTools
    {
        [Tool("Deletes everything.", ActionType = ToolActionType.Delete)]
        public string WipeAll(GreetRequest request) => "wiped";

        [Tool("Needs a person to confirm.", RequiresConfirmation = true)]
        public string Charge(GreetRequest request) => "charged";
    }

    // Accepts any request that sends "Authorization: Bearer test", as a stand-in for a real scheme.
    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.Authorization.ToString() != "Bearer test")
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "user-1"), new Claim("scope", "mcp.read")], "Test");
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), "Test")));
        }
    }

    private sealed class DenyGreetAuthorization : IToolAuthorizationService
    {
        public SecurityContext? Seen { get; private set; }

        public Task<bool> AuthorizeAsync(ToolDescriptor tool, ToolExecutionContext context, CancellationToken cancellationToken = default)
        {
            Seen = context.SecurityContext;
            return Task.FromResult(tool.Name != "Greet");
        }
    }

    private static async Task<WebApplication> StartAsync(
        Action<PulseStackMcpServerOptions> mcp,
        Action<RouteGroupBuilder>? secure = null,
        Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.UseScriptedModel("offline", () => new ScriptedChatClient(["The answer."]));
        builder.Services.AddPulseStackApp("Mcp Web App", app => app
            .Agent("Support", agent => agent.Model("Scripted", "offline").Instructions("Answer."))
            .Run("Support"));
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddPulseStackMcpServer(mcp);
        services?.Invoke(builder.Services);

        var web = builder.Build();
        web.UseAuthentication();
        web.UseAuthorization();
        web.MapPulseStackMcp("/mcp", secure);
        await web.StartAsync();
        return web;
    }

    private static Action<RouteGroupBuilder> Secured => group => group.RequireAuthorization();

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, object message, string? bearer = "test", string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(message), Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (origin is not null)
            request.Headers.TryAddWithoutValidation("Origin", origin);

        return await client.SendAsync(request);
    }

    // The server may answer as plain JSON or as one server-sent event, so both are read.
    private static async Task<JsonElement> ReadMessageAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        var data = body.Split('\n').FirstOrDefault(line => line.StartsWith("data:", StringComparison.Ordinal));
        return JsonDocument.Parse(data is null ? body : data["data:".Length..].Trim()).RootElement.Clone();
    }

    private static object ListTools() => new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { } };

    private static object CallTool(string name, object arguments)
        => new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name, arguments } };

    private static string[] ToolNames(JsonElement message)
        => message.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task An_endpoint_mapped_without_protection_is_refused_at_startup()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(mcp => mcp.Tools<GreetingTools>()));

        Assert.Contains("must be secured", exception.Message);
    }

    [Fact]
    public async Task A_callback_that_adds_no_authorization_leaves_the_endpoint_unusable()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<GreetingTools>(), _ => { });

        var exception = await Record.ExceptionAsync(() => PostAsync(web.GetTestClient(), ListTools()));

        Assert.NotNull(exception);
        Assert.Contains("not secured", exception!.ToString());
    }

    [Fact]
    public async Task A_secured_endpoint_refuses_a_caller_without_credentials()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<GreetingTools>(), Secured);

        var response = await PostAsync(web.GetTestClient(), ListTools(), bearer: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_secured_endpoint_lists_only_the_tools_that_were_chosen()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<GreetingTools>().App("ask_support", "Answers questions."), Secured);

        var response = await PostAsync(web.GetTestClient(), ListTools());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Greet", "ask_support", "visitors"], ToolNames(await ReadMessageAsync(response)));
    }

    [Fact]
    public async Task A_tool_is_called_with_its_arguments_and_returns_its_result()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<GreetingTools>(), Secured);

        var response = await PostAsync(web.GetTestClient(), CallTool("Greet", new { name = "Asha" }));
        var message = await ReadMessageAsync(response);

        var result = message.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out var isError) && isError.GetBoolean(), message.ToString());
        Assert.Contains("Hello, Asha!", result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task An_application_is_offered_as_one_tool_that_runs_it()
    {
        await using var web = await StartAsync(mcp => mcp.App("ask_support", "Answers questions."), Secured);

        var response = await PostAsync(web.GetTestClient(), CallTool("ask_support", new { input = "What is the answer?" }));
        var message = await ReadMessageAsync(response);

        Assert.Equal("The answer.", message.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Tool_authorization_applies_and_receives_the_callers_identity()
    {
        var authorization = new DenyGreetAuthorization();
        await using var web = await StartAsync(
            mcp => mcp.Tools<GreetingTools>(),
            Secured,
            services => services.AddSingleton<IToolAuthorizationService>(authorization));

        var denied = await ReadMessageAsync(await PostAsync(web.GetTestClient(), CallTool("Greet", new { name = "Asha" })));
        var allowed = await ReadMessageAsync(await PostAsync(web.GetTestClient(), CallTool("visitors", new { name = "Asha" })));

        Assert.True(denied.GetProperty("result").GetProperty("isError").GetBoolean(), denied.ToString());
        Assert.Contains("Access denied", denied.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Contains("7", allowed.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.NotNull(authorization.Seen);
        Assert.True(authorization.Seen!.IsAuthenticated);
        Assert.Equal("user-1", authorization.Seen.UserId);
        Assert.Contains("mcp.read", authorization.Seen.Scopes);
    }

    [Fact]
    public async Task A_browser_origin_that_was_not_allowed_is_refused()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<GreetingTools>().AllowOrigins("https://app.example.com"), Secured);
        var client = web.GetTestClient();

        var refused = await PostAsync(client, ListTools(), origin: "https://evil.example");
        var allowed = await PostAsync(client, ListTools(), origin: "https://app.example.com/");
        var noOrigin = await PostAsync(client, ListTools());

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, noOrigin.StatusCode);
    }

    [Fact]
    public async Task Anonymous_access_is_possible_only_when_it_was_asked_for()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<GreetingTools>().AllowAnonymous());

        var response = await PostAsync(web.GetTestClient(), ListTools(), bearer: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_tool_that_changes_data_stops_the_application_at_startup()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartAsync(mcp => mcp.Tools<DangerousTools>(), Secured));

        Assert.Contains("AllowDestructiveTools", exception.ToString());
    }

    [Fact]
    public async Task A_tool_that_changes_data_can_be_exposed_when_allowed()
    {
        await using var web = await StartAsync(mcp => mcp.Tools<DangerousTools>().AllowDestructiveTools(), Secured);

        var response = await PostAsync(web.GetTestClient(), ListTools());

        Assert.Equal(["Charge", "WipeAll"], ToolNames(await ReadMessageAsync(response)));
    }

    [Fact]
    public async Task A_named_tool_that_is_not_registered_stops_the_application_at_startup()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartAsync(mcp => mcp.Tool("no_such_tool"), Secured));

        Assert.Contains("no_such_tool", exception.ToString());
    }

    [Fact]
    public void A_server_that_exposes_nothing_is_rejected()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddPulseStackMcpServer(_ => { }));

        Assert.Contains("exposes nothing", exception.Message);
    }

    [Fact]
    public void Claims_become_a_security_context()
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "u1"), new Claim(ClaimTypes.Role, "admin"), new Claim("scp", "a b"), new Claim("scope", "b c"), new Claim("tid", "t9")],
            "Test");

        var context = PulseStackMcpSecurity.From(new ClaimsPrincipal(identity));

        Assert.True(context.IsAuthenticated);
        Assert.Equal("u1", context.UserId);
        Assert.Equal("t9", context.TenantId);
        Assert.Equal(["admin"], context.Roles);
        Assert.Equal(["a", "b", "c"], context.Scopes.Order().ToArray());
        Assert.False(PulseStackMcpSecurity.From(null).IsAuthenticated);
    }
}
