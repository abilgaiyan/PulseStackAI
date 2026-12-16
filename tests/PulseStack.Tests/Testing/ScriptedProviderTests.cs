using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Models;
using PulseStack.Abstractions.Providers;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Runtime.Realization;
using PulseStack.Core.Testing;
using Xunit;

namespace PulseStack.Tests.Testing;

public sealed class ScriptedProviderTests
{
    [Fact]
    public async Task Registered_model_realizes_and_executes_independent_clients()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["answer"]));
        using var provider = services.BuildServiceProvider();
        Assert.True(provider.GetRequiredService<IModelCatalog>().Contains("Scripted", "offline"));
        var asset = provider.GetRequiredService<ModelAssetFactory>()
            .Create(new ModelAssetOptions("Scripted", "offline"));
        var realizer = provider.GetRequiredService<ModelRealizer>();
        using var first = realizer.Realize(asset);
        using var second = realizer.Realize(asset);
        Assert.NotSame(first, second);
        ChatMessage[] messages = [new(ChatRole.User, "inspect")];
        Assert.Equal("answer", (await first.GetResponseAsync(messages)).Text);
        Assert.Equal("answer", (await second.GetResponseAsync(messages)).Text);
        Assert.Equal(0, Assert.IsType<ScriptedChatClient>(first).RemainingResponses);
        Assert.Single(Assert.IsType<ScriptedChatClient>(second).Requests);
    }

    [Fact]
    public void Unknown_model_is_rejected_by_catalog_and_factory()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["answer"]));
        using var provider = services.BuildServiceProvider();
        Assert.Throws<ArgumentException>(() => provider.GetRequiredService<ModelAssetFactory>()
            .Create(new ModelAssetOptions("Scripted", "unknown")));
        var factory = provider.GetRequiredService<IProviderResolver>().Resolve("Scripted");
        Assert.Throws<ArgumentException>(() => factory.Create("unknown"));
    }

    [Fact]
    public void Duplicate_registration_is_rejected()
    {
        var services = new ServiceCollection();
        services.UseScriptedModel("offline", () => new ScriptedChatClient(["answer"]));
        Assert.Throws<InvalidOperationException>(() =>
            services.UseScriptedModel("another", () => new ScriptedChatClient(["answer"])));
    }

    [Fact]
    public void Null_factory_result_is_rejected()
    {
        var services = new ServiceCollection();
        services.AddPulseStack();
        services.UseScriptedModel("offline", () => null!);
        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IProviderResolver>().Resolve("Scripted");
        Assert.Throws<InvalidOperationException>(() => factory.Create("offline"));
    }
}
