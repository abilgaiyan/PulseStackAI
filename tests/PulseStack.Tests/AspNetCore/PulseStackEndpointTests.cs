using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PulseStack.AspNetCore;
using PulseStack.Agents.Applications;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.AspNetCore;

public sealed class PulseStackEndpointTests
{
    private static ChatResponse Text(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private static async Task<WebApplication> StartAsync(
        Func<ScriptedChatClient> createClient,
        Action<PulseStackEndpointOptions>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.UseScriptedModel("offline", createClient);
        builder.Services.AddPulseStackApp("Web App", app => app
            .Agent("Support", agent => agent.Model("Scripted", "offline").Instructions("Answer."))
            .Run("Support"));

        var web = builder.Build();
        web.MapPulseStackApp("/api/support", configure);
        await web.StartAsync();
        return web;
    }

    [Fact]
    public async Task Two_simultaneous_requests_both_succeed()
    {
        // Both model calls wait for each other, so the requests are provably in flight together.
        using var barrier = new Barrier(2);
        ChatResponse Gate()
        {
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(20)), "The two requests never overlapped.");
            return Text("answered");
        }

        await using var web = await StartAsync(() => ScriptedChatClient.FromResponses([Gate, Gate]));
        var client = web.GetTestClient();

        var first = client.PostAsJsonAsync("/api/support", new { input = "one" });
        var second = client.PostAsJsonAsync("/api/support", new { input = "two" });
        var responses = await Task.WhenAll(first, second);

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("success").GetBoolean(), body.ToString());
            Assert.Equal("answered", body.GetProperty("output").GetString());
        }
    }

    [Fact]
    public async Task Post_runs_the_application_and_returns_the_result()
    {
        await using var web = await StartAsync(() => new ScriptedChatClient(["hello from the model"]));

        var response = await web.GetTestClient().PostAsJsonAsync("/api/support", new { input = "hi" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("success").GetBoolean());
        Assert.Equal("hello from the model", body.GetProperty("output").GetString());
        Assert.True(body.TryGetProperty("durationMs", out _));
    }

    [Fact]
    public async Task A_failed_step_is_a_200_with_success_false()
    {
        await using var web = await StartAsync(() => ScriptedChatClient.FromResponses(
            [() => throw new InvalidOperationException("the model failed")]));

        var response = await web.GetTestClient().PostAsJsonAsync("/api/support", new { input = "hi" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Missing_input_is_a_400(string input)
    {
        await using var web = await StartAsync(() => new ScriptedChatClient(["unused"]));

        var response = await web.GetTestClient().PostAsJsonAsync("/api/support", new { input });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Input_over_the_limit_is_a_400()
    {
        await using var web = await StartAsync(
            () => new ScriptedChatClient(["unused"]), options => options.MaxInputLength = 10);

        var response = await web.GetTestClient().PostAsJsonAsync("/api/support", new { input = new string('x', 11) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Health_is_healthy_without_calling_the_model()
    {
        var calls = 0;
        await using var web = await StartAsync(() => ScriptedChatClient.FromResponses(
            [() => { calls++; return Text("unused"); }]));

        var response = await web.GetTestClient().GetAsync("/api/support/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, calls);
    }
}

public sealed class PulseStackStreamEndpointTests
{
    private static async Task<WebApplication> StartAsync(Func<ScriptedChatClient> createClient)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.UseScriptedModel("offline", createClient);
        builder.Services.AddPulseStackApp("Web App", app => app
            .Agent("Support", agent => agent.Model("Scripted", "offline").Instructions("Answer."))
            .Run("Support"));

        var web = builder.Build();
        web.MapPulseStackApp("/api/support");
        await web.StartAsync();
        return web;
    }

    private static async Task<List<(string Event, JsonElement Data)>> ReadEventsAsync(HttpResponseMessage response)
    {
        var events = new List<(string, JsonElement)>();
        var eventType = "message";
        var data = new List<string>();

        foreach (var raw in (await response.Content.ReadAsStringAsync()).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                if (data.Count > 0)
                    events.Add((eventType, JsonDocument.Parse(string.Join("\n", data)).RootElement.Clone()));
                eventType = "message";
                data.Clear();
            }
            else if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                eventType = line["event:".Length..].Trim();
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                data.Add(line["data:".Length..].TrimStart());
            }
        }

        return events;
    }

    private static HttpRequestMessage Post(string url, string input) => new(HttpMethod.Post, url)
    {
        Content = JsonContent.Create(new { input })
    };

    [Fact]
    public async Task Stream_sends_progress_events_in_order_and_ends_with_the_result()
    {
        await using var web = await StartAsync(() => new ScriptedChatClient(["streamed answer"]));

        var response = await web.GetTestClient().SendAsync(Post("/api/support/stream", "hi"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var events = await ReadEventsAsync(response);
        Assert.Equal(
            ["workflow-started", "step-started", "step-completed", "completed"],
            events.Select(e => e.Event).ToArray());
        var completed = events[^1].Data;
        Assert.True(completed.GetProperty("success").GetBoolean());
        Assert.Equal("streamed answer", completed.GetProperty("output").GetString());
        Assert.Equal("Support", events[1].Data.GetProperty("step").GetString());
    }

    [Fact]
    public async Task Stream_with_text_true_includes_the_model_text_as_deltas()
    {
        await using var web = await StartAsync(() => new ScriptedChatClient(["the model text"]));

        var response = await web.GetTestClient().SendAsync(Post("/api/support/stream?text=true", "hi"));

        var events = await ReadEventsAsync(response);
        var text = string.Concat(events
            .Where(e => e.Event == "text-delta")
            .Select(e => e.Data.GetProperty("text").GetString()));
        Assert.Equal("the model text", text);
        Assert.Equal("completed", events[^1].Event);
    }

    [Fact]
    public async Task Stream_reports_a_failed_step_in_the_completed_event()
    {
        await using var web = await StartAsync(() => ScriptedChatClient.FromResponses(
            [() => throw new InvalidOperationException("the model failed")]));

        var response = await web.GetTestClient().SendAsync(Post("/api/support/stream", "hi"));

        var events = await ReadEventsAsync(response);
        var completed = events[^1];
        Assert.Equal("completed", completed.Event);
        Assert.False(completed.Data.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(completed.Data.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task Stream_rejects_missing_input_with_a_400_before_streaming()
    {
        await using var web = await StartAsync(() => new ScriptedChatClient(["unused"]));

        var response = await web.GetTestClient().SendAsync(Post("/api/support/stream", ""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEqual("text/event-stream", response.Content.Headers.ContentType?.MediaType);
    }
}
