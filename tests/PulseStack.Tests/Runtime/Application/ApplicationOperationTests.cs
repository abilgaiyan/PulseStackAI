using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.GraphLoading;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Runtime.Realization.Application;
using PulseStack.Abstractions.Workflows;
using PulseStack.Agents.Runtime.Application;
using Xunit;

namespace PulseStack.Tests.Runtime.Application;

public sealed class ApplicationOperationTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldStopAtLoadFailureAndPreserveExactResult()
    {
        var loadFailure = new AIAssetGraphLoadResult.RootDefinitionUnavailable(
            new AIAssetGraphRootDefinitionUnavailableContext(Key(AssetType.Project)));
        var loader = new StubGraphLoader(loadFailure);
        var realizer = new StubRealizer(CreateRealizationSuccess());
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);

        var result = await operation.ExecuteAsync(Key(AssetType.Project), Request());

        var outcome = result.Should().BeOfType<ApplicationOperationResult.LoadOutcome>().Subject;
        outcome.Result.Should().BeSameAs(loadFailure);
        loader.CallCount.Should().Be(1);
        realizer.CallCount.Should().Be(0);
        invoker.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldStopAtRealizationFailureAndPreserveExactResult()
    {
        var graph = Graph();
        var realizationFailure = new ApplicationRealizationResult.UnsupportedRoot(
            new ApplicationRealizationUnsupportedRootContext(Key(AssetType.Library)));
        var loader = new StubGraphLoader(new AIAssetGraphLoadResult.Success(graph));
        var realizer = new StubRealizer(realizationFailure);
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);

        var result = await operation.ExecuteAsync(Key(AssetType.Project), Request());

        var outcome = result.Should().BeOfType<ApplicationOperationResult.RealizationOutcome>().Subject;
        outcome.Result.Should().BeSameAs(realizationFailure);
        realizer.ObservedGraph.Should().BeSameAs(graph);
        invoker.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_ShouldInvokeAndPreserveExactInvocationResult(bool success)
    {
        var graph = Graph();
        var application = RealizedApplication();
        var invocationResult = CreateInvocationResult(success);
        var loader = new StubGraphLoader(new AIAssetGraphLoadResult.Success(graph));
        var realizer = new StubRealizer(new ApplicationRealizationResult.Success(application));
        var invoker = new StubInvoker(invocationResult);
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);
        var request = Request();

        var result = await operation.ExecuteAsync(Key(AssetType.Project), request);

        var outcome = result.Should().BeOfType<ApplicationOperationResult.InvocationOutcome>().Subject;
        outcome.Result.Should().BeSameAs(invocationResult);
        realizer.ObservedGraph.Should().BeSameAs(graph);
        invoker.ObservedApplication.Should().BeSameAs(application);
        invoker.ObservedRequest.Should().BeSameAs(request);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPassTheSameCancellationTokenToEveryReachedStage()
    {
        using var source = new CancellationTokenSource();
        var loader = new StubGraphLoader(new AIAssetGraphLoadResult.Success(Graph()));
        var realizer = new StubRealizer(CreateRealizationSuccess());
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);

        await operation.ExecuteAsync(Key(AssetType.Project), Request(), source.Token);

        loader.ObservedToken.Should().Be(source.Token);
        realizer.ObservedToken.Should().Be(source.Token);
        invoker.ObservedToken.Should().Be(source.Token);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPropagateStageExceptionsWithoutReachingLaterStages()
    {
        var expected = new InvalidOperationException("load failure");
        var loader = new StubGraphLoader(expected);
        var realizer = new StubRealizer(CreateRealizationSuccess());
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operation.ExecuteAsync(Key(AssetType.Project), Request()));

        thrown.Should().BeSameAs(expected);
        realizer.CallCount.Should().Be(0);
        invoker.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPropagateRealizationExceptionWithoutInvoking()
    {
        var expected = new InvalidOperationException("realization failure");
        var loader = new StubGraphLoader(new AIAssetGraphLoadResult.Success(Graph()));
        var realizer = new StubRealizer(expected);
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operation.ExecuteAsync(Key(AssetType.Project), Request()));

        thrown.Should().BeSameAs(expected);
        invoker.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPropagateInvocationException()
    {
        var expected = new InvalidOperationException("invocation failure");
        var loader = new StubGraphLoader(new AIAssetGraphLoadResult.Success(Graph()));
        var realizer = new StubRealizer(CreateRealizationSuccess());
        var invoker = new StubInvoker(expected);
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operation.ExecuteAsync(Key(AssetType.Project), Request()));

        thrown.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPerformEveryStageAgainForRepeatedCalls()
    {
        var loader = new StubGraphLoader(new AIAssetGraphLoadResult.Success(Graph()));
        var realizer = new StubRealizer(CreateRealizationSuccess());
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(new ApplicationPreparer(loader, realizer), invoker);
        var key = Key(AssetType.Project);
        var request = Request();

        await operation.ExecuteAsync(key, request);
        await operation.ExecuteAsync(key, request);

        loader.CallCount.Should().Be(2);
        realizer.CallCount.Should().Be(2);
        invoker.CallCount.Should().Be(2);
    }

    [Fact]
    public void Constructor_ShouldRejectNullPreparationOrInvocationAuthority()
    {
        var preparer = new StubPreparer((_, _) => throw new NotSupportedException());
        var invoker = new StubInvoker(CreateInvocationResult(true));

        new Action(() => new ApplicationOperation(null!, invoker))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("preparer");

        new Action(() => new ApplicationOperation(preparer, null!))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("invoker");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_ShouldMapCustomPreparationTerminalResultWithoutInvoking(bool atLoad)
    {
        var loadFailure = new AIAssetGraphLoadResult.RootDefinitionUnavailable(
            new AIAssetGraphRootDefinitionUnavailableContext(Key(AssetType.Project)));
        var realizationFailure = new ApplicationRealizationResult.UnsupportedRoot(
            new ApplicationRealizationUnsupportedRootContext(Key(AssetType.Library)));
        ApplicationPreparationResult preparationResult = atLoad
            ? new ApplicationPreparationResult.LoadOutcome(loadFailure)
            : new ApplicationPreparationResult.RealizationOutcome(realizationFailure);
        var preparer = new StubPreparer((_, _) => Task.FromResult(preparationResult));
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(preparer, invoker);

        var result = await operation.ExecuteAsync(Key(AssetType.Project), Request());

        if (atLoad)
        {
            result.Should().BeOfType<ApplicationOperationResult.LoadOutcome>()
                .Subject.Result.Should().BeSameAs(loadFailure);
        }
        else
        {
            result.Should().BeOfType<ApplicationOperationResult.RealizationOutcome>()
                .Subject.Result.Should().BeSameAs(realizationFailure);
        }
        preparer.CallCount.Should().Be(1);
        invoker.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ShouldAwaitCustomPreparerAndForwardExactApplicationRequestAndToken(
        bool alreadyCanceled)
    {
        using var source = new CancellationTokenSource();
        if (alreadyCanceled) source.Cancel();

        var key = Key(AssetType.Project);
        var request = Request();
        var application = RealizedApplication();
        var invocationResult = CreateInvocationResult(true);
        var pendingPreparation = new TaskCompletionSource<ApplicationPreparationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var preparer = new StubPreparer((observedKey, token) =>
        {
            observedKey.Should().Be(key);
            token.Should().Be(source.Token);
            return pendingPreparation.Task;
        });
        var invoker = new StubInvoker(invocationResult);
        var operation = new ApplicationOperation(preparer, invoker);

        var pendingOperation = operation.ExecuteAsync(key, request, source.Token);

        preparer.CallCount.Should().Be(1);
        invoker.CallCount.Should().Be(0);
        pendingOperation.IsCompleted.Should().BeFalse();

        pendingPreparation.SetResult(new ApplicationPreparationResult.Success(application));
        var result = await pendingOperation.WaitAsync(TimeSpan.FromSeconds(10));

        result.Should().BeOfType<ApplicationOperationResult.InvocationOutcome>()
            .Subject.Result.Should().BeSameAs(invocationResult);
        invoker.CallCount.Should().Be(1);
        invoker.ObservedApplication.Should().BeSameAs(application);
        invoker.ObservedRequest.Should().BeSameAs(request);
        invoker.ObservedToken.Should().Be(source.Token);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldRejectMalformedCustomPreparationResultWithoutInvoking()
    {
        var preparer = new StubPreparer((_, _) =>
            Task.FromResult<ApplicationPreparationResult>(null!));
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(preparer, invoker);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operation.ExecuteAsync(Key(AssetType.Project), Request()));

        thrown.Message.Should().Be("The application preparer returned an invalid preparation result.");
        preparer.CallCount.Should().Be(1);
        invoker.CallCount.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPropagateExactCustomPreparationException()
    {
        var expected = new InvalidOperationException("preparation failure");
        var preparer = new StubPreparer((_, _) =>
            Task.FromException<ApplicationPreparationResult>(expected));
        var invoker = new StubInvoker(CreateInvocationResult(true));
        var operation = new ApplicationOperation(preparer, invoker);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operation.ExecuteAsync(Key(AssetType.Project), Request()));

        thrown.Should().BeSameAs(expected);
        invoker.CallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_ShouldPreserveDelegatedCancellation(bool atPreparation)
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var application = RealizedApplication();
        var preparer = new StubPreparer((_, token) =>
        {
            token.Should().Be(source.Token);
            return atPreparation
                ? Task.FromCanceled<ApplicationPreparationResult>(token)
                : Task.FromResult<ApplicationPreparationResult>(
                    new ApplicationPreparationResult.Success(application));
        });
        var invoker = new StubInvoker(new OperationCanceledException(source.Token));
        var operation = new ApplicationOperation(preparer, invoker);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => operation.ExecuteAsync(Key(AssetType.Project), Request(), source.Token));

        thrown.CancellationToken.Should().Be(source.Token);
        preparer.CallCount.Should().Be(1);
        invoker.CallCount.Should().Be(atPreparation ? 0 : 1);
        if (!atPreparation) invoker.ObservedToken.Should().Be(source.Token);
    }

    private sealed class StubPreparer(
        Func<AssetDefinitionKey, CancellationToken, Task<ApplicationPreparationResult>> prepare)
        : IApplicationPreparer
    {
        public int CallCount { get; private set; }

        public Task<ApplicationPreparationResult> PrepareAsync(
            AssetDefinitionKey projectKey,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return prepare(projectKey, cancellationToken);
        }
    }

    private static AIAssetGraph Graph() =>
        (AIAssetGraph)RuntimeHelpers.GetUninitializedObject(typeof(AIAssetGraph));

    private static ApplicationRealizationResult.Success CreateRealizationSuccess() =>
        new(RealizedApplication());

    private static RealizedApplication RealizedApplication()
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

    private static ApplicationInvocationResult CreateInvocationResult(bool success) =>
        new(
            Reference(AssetType.Project),
            Reference(AssetType.Workflow),
            success,
            "output",
            Array.Empty<PulseStack.Abstractions.Workflows.Steps.StepExecutionResult>());

    private static ApplicationInvocationRequest Request() => new("input");

    private static AssetDefinitionKey Key(AssetType type) =>
        new(type, AssetId.New(), AssetVersion.Initial);

    private static AssetReference Reference(AssetType type) =>
        new(type, AssetId.New(), new AssetUrn($"urn:pulsestack:test:{Guid.NewGuid():N}"), AssetVersion.Initial);

    private sealed class StubGraphLoader : IAIAssetGraphLoader
    {
        private readonly AIAssetGraphLoadResult? _result;
        private readonly Exception? _exception;

        public StubGraphLoader(AIAssetGraphLoadResult result) => _result = result;
        public StubGraphLoader(Exception exception) => _exception = exception;

        public int CallCount { get; private set; }
        public CancellationToken ObservedToken { get; private set; }

        public ValueTask<AIAssetGraphLoadResult> LoadAsync(
            AssetDefinitionKey rootKey,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            ObservedToken = cancellationToken;
            if (_exception is not null) throw _exception;
            return ValueTask.FromResult(_result!);
        }
    }

    private sealed class StubRealizer : IApplicationRealizer
    {
        private readonly ApplicationRealizationResult? _result;
        private readonly Exception? _exception;

        public StubRealizer(ApplicationRealizationResult result) => _result = result;
        public StubRealizer(Exception exception) => _exception = exception;

        public int CallCount { get; private set; }
        public AIAssetGraph? ObservedGraph { get; private set; }
        public CancellationToken ObservedToken { get; private set; }

        public Task<ApplicationRealizationResult> RealizeAsync(
            AIAssetGraph graph,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            ObservedGraph = graph;
            ObservedToken = cancellationToken;
            if (_exception is not null) throw _exception;
            return Task.FromResult(_result!);
        }
    }

    private sealed class StubInvoker : IApplicationInvoker
    {
        private readonly ApplicationInvocationResult? _result;
        private readonly Exception? _exception;

        public StubInvoker(ApplicationInvocationResult result) => _result = result;
        public StubInvoker(Exception exception) => _exception = exception;

        public int CallCount { get; private set; }
        public RealizedApplication? ObservedApplication { get; private set; }
        public ApplicationInvocationRequest? ObservedRequest { get; private set; }
        public CancellationToken ObservedToken { get; private set; }

        public Task<ApplicationInvocationResult> InvokeAsync(
            RealizedApplication application,
            ApplicationInvocationRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            ObservedApplication = application;
            ObservedRequest = request;
            ObservedToken = cancellationToken;
            if (_exception is not null) throw _exception;
            return Task.FromResult(_result!);
        }
    }
}
