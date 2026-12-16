using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.GraphLoading;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Realization.Application;
using PulseStack.Abstractions.Workflows;
using PulseStack.Agents.Runtime.Application;
using Xunit;

namespace PulseStack.Tests.Runtime.Application;

public sealed class ApplicationPreparerTests
{
    [Fact]
    public void Constructor_ShouldRejectNullStageAuthorities()
    {
        var loader = new StubGraphLoader((_, _) => throw new NotSupportedException());
        var realizer = new StubRealizer((_, _) => throw new NotSupportedException());

        new Action(() => new ApplicationPreparer(null!, realizer))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("graphLoader");
        new Action(() => new ApplicationPreparer(loader, null!))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("realizer");
    }

    [Fact]
    public async Task PrepareAsync_ShouldStopAtLoadFailureAndPreserveExactResult()
    {
        var failure = new AIAssetGraphLoadResult.RootDefinitionUnavailable(
            new AIAssetGraphRootDefinitionUnavailableContext(Key(AssetType.Project)));
        var loader = new StubGraphLoader((_, _) => ValueTask.FromResult<AIAssetGraphLoadResult>(failure));
        var realizer = new StubRealizer((_, _) => throw new NotSupportedException());
        var preparer = new ApplicationPreparer(loader, realizer);

        var result = await preparer.PrepareAsync(Key(AssetType.Project));

        result.Should().BeOfType<ApplicationPreparationResult.LoadOutcome>()
            .Subject.Result.Should().BeSameAs(failure);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task PrepareAsync_ShouldStopAtRealizationFailureAndPreserveExactResult()
    {
        var graph = Graph();
        var failure = new ApplicationRealizationResult.UnsupportedRoot(
            new ApplicationRealizationUnsupportedRootContext(Key(AssetType.Library)));
        var loader = new StubGraphLoader((_, _) => Loaded(graph));
        var realizer = new StubRealizer((observedGraph, _) =>
        {
            observedGraph.Should().BeSameAs(graph);
            return Task.FromResult<ApplicationRealizationResult>(failure);
        });
        var preparer = new ApplicationPreparer(loader, realizer);

        var result = await preparer.PrepareAsync(Key(AssetType.Project));

        result.Should().BeOfType<ApplicationPreparationResult.RealizationOutcome>()
            .Subject.Result.Should().BeSameAs(failure);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task PrepareAsync_ShouldAwaitLoadingAndPreserveKeyGraphTokenAndApplication()
    {
        using var source = new CancellationTokenSource();
        var key = Key(AssetType.Project);
        var graph = Graph();
        var application = CreateApplication();
        var loading = new TaskCompletionSource<AIAssetGraphLoadResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var realizationEntered = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var realization = new TaskCompletionSource<ApplicationRealizationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var loader = new StubGraphLoader((observedKey, token) =>
        {
            observedKey.Should().Be(key);
            token.Should().Be(source.Token);
            return new ValueTask<AIAssetGraphLoadResult>(loading.Task);
        });
        var realizer = new StubRealizer((observedGraph, token) =>
        {
            observedGraph.Should().BeSameAs(graph);
            token.Should().Be(source.Token);
            realizationEntered.SetResult(true);
            return realization.Task;
        });
        var preparer = new ApplicationPreparer(loader, realizer);

        var pending = preparer.PrepareAsync(key, source.Token);

        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(0);
        pending.IsCompleted.Should().BeFalse();

        loading.SetResult(new AIAssetGraphLoadResult.Success(graph));
        await realizationEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        pending.IsCompleted.Should().BeFalse();

        realization.SetResult(new ApplicationRealizationResult.Success(application));
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10));

        result.Should().BeOfType<ApplicationPreparationResult.Success>()
            .Subject.Application.Should().BeSameAs(application);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(1);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task PrepareAsync_ShouldPropagateExactStageException(
        bool atLoad,
        bool synchronous)
    {
        var expected = new InvalidOperationException("stage failure");
        var loader = new StubGraphLoader((_, _) =>
        {
            if (!atLoad) return Loaded(Graph());
            if (synchronous) throw expected;
            return new ValueTask<AIAssetGraphLoadResult>(
                Task.FromException<AIAssetGraphLoadResult>(expected));
        });
        var realizer = new StubRealizer((_, _) =>
        {
            if (synchronous) throw expected;
            return Task.FromException<ApplicationRealizationResult>(expected);
        });
        var preparer = new ApplicationPreparer(loader, realizer);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => preparer.PrepareAsync(Key(AssetType.Project)));

        thrown.Should().BeSameAs(expected);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(atLoad ? 0 : 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareAsync_ShouldPreserveStageOwnedCancellation(bool atLoad)
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        var loader = new StubGraphLoader((_, token) =>
        {
            token.Should().Be(source.Token);
            return atLoad
                ? new ValueTask<AIAssetGraphLoadResult>(
                    Task.FromCanceled<AIAssetGraphLoadResult>(token))
                : Loaded(Graph());
        });
        var realizer = new StubRealizer((_, token) =>
        {
            token.Should().Be(source.Token);
            return Task.FromCanceled<ApplicationRealizationResult>(token);
        });
        var preparer = new ApplicationPreparer(loader, realizer);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => preparer.PrepareAsync(Key(AssetType.Project), source.Token));

        thrown.CancellationToken.Should().Be(source.Token);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(atLoad ? 0 : 1);
    }

    [Fact]
    public async Task PrepareAsync_ShouldNotAddCancellationChecksAheadOfCustomStages()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var graph = Graph();
        var application = CreateApplication();
        var loader = new StubGraphLoader((_, token) =>
        {
            token.Should().Be(source.Token);
            return Loaded(graph);
        });
        var realizer = new StubRealizer((observedGraph, token) =>
        {
            observedGraph.Should().BeSameAs(graph);
            token.Should().Be(source.Token);
            return Realized(application);
        });
        var preparer = new ApplicationPreparer(loader, realizer);

        var result = await preparer.PrepareAsync(Key(AssetType.Project), source.Token);

        result.Should().BeOfType<ApplicationPreparationResult.Success>()
            .Subject.Application.Should().BeSameAs(application);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(1);
    }

    [Fact]
    public async Task PrepareAsync_ShouldLoadAndRealizeIndependentlyOnEveryCall()
    {
        var key = Key(AssetType.Project);
        var graphA = Graph();
        var graphB = Graph();
        var applicationA = CreateApplication();
        var applicationB = CreateApplication();
        var graphs = new Queue<AIAssetGraph>(new[] { graphA, graphB });
        var loader = new StubGraphLoader((observedKey, _) =>
        {
            observedKey.Should().Be(key);
            return Loaded(graphs.Dequeue());
        });
        var observedGraphs = new List<AIAssetGraph>();
        var realizer = new StubRealizer((graph, _) =>
        {
            observedGraphs.Add(graph);
            return Realized(ReferenceEquals(graph, graphA) ? applicationA : applicationB);
        });
        var preparer = new ApplicationPreparer(loader, realizer);

        var first = await preparer.PrepareAsync(key);
        var second = await preparer.PrepareAsync(key);

        first.Should().BeOfType<ApplicationPreparationResult.Success>()
            .Subject.Application.Should().BeSameAs(applicationA);
        second.Should().BeOfType<ApplicationPreparationResult.Success>()
            .Subject.Application.Should().BeSameAs(applicationB);
        applicationA.Should().NotBeSameAs(applicationB);
        observedGraphs.Should().HaveCount(2);
        observedGraphs[0].Should().BeSameAs(graphA);
        observedGraphs[1].Should().BeSameAs(graphB);
        loader.CallCount.Should().Be(2);
        realizer.CallCount.Should().Be(2);
    }

    private static ValueTask<AIAssetGraphLoadResult> Loaded(AIAssetGraph graph) =>
        ValueTask.FromResult<AIAssetGraphLoadResult>(new AIAssetGraphLoadResult.Success(graph));

    private static Task<ApplicationRealizationResult> Realized(RealizedApplication application) =>
        Task.FromResult<ApplicationRealizationResult>(new ApplicationRealizationResult.Success(application));

    private static AIAssetGraph Graph() =>
        (AIAssetGraph)RuntimeHelpers.GetUninitializedObject(typeof(AIAssetGraph));

    private static RealizedApplication CreateApplication()
    {
        var constructor = typeof(RealizedApplication).GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single();

        return (RealizedApplication)constructor.Invoke(
            new object[]
            {
                Reference(AssetType.Project),
                Reference(AssetType.Workflow),
                new Workflow("entry")
            });
    }

    private static AssetDefinitionKey Key(AssetType type) =>
        new(type, AssetId.New(), AssetVersion.Initial);

    private static AssetReference Reference(AssetType type) =>
        new(type, AssetId.New(), new AssetUrn($"urn:pulsestack:test:{Guid.NewGuid():N}"), AssetVersion.Initial);

    private sealed class StubGraphLoader(
        Func<AssetDefinitionKey, CancellationToken, ValueTask<AIAssetGraphLoadResult>> load)
        : IAIAssetGraphLoader
    {
        public int CallCount { get; private set; }

        public ValueTask<AIAssetGraphLoadResult> LoadAsync(
            AssetDefinitionKey rootKey,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return load(rootKey, cancellationToken);
        }
    }

    private sealed class StubRealizer(
        Func<AIAssetGraph, CancellationToken, Task<ApplicationRealizationResult>> realize)
        : IApplicationRealizer
    {
        public int CallCount { get; private set; }

        public Task<ApplicationRealizationResult> RealizeAsync(
            AIAssetGraph graph,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return realize(graph, cancellationToken);
        }
    }
}
