using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.GraphLoading;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Realization.Application;
using PulseStack.Abstractions.Workflows;
using Xunit;

namespace PulseStack.Tests.Runtime.Application;

public sealed class ApplicationPreparationContractTests
{
    [Fact]
    public void PreparerContract_ShouldExposeExactlyTheFrozenPrepareAsyncSignature()
    {
        var methods = typeof(IApplicationPreparer).GetMethods();

        methods.Should().ContainSingle();
        var method = methods[0];
        method.Name.Should().Be("PrepareAsync");
        method.ReturnType.Should().Be<Task<ApplicationPreparationResult>>();

        var parameters = method.GetParameters();
        parameters.Should().HaveCount(2);
        parameters[0].ParameterType.Should().Be<AssetDefinitionKey>();
        parameters[0].Name.Should().Be("projectKey");
        parameters[1].ParameterType.Should().Be<CancellationToken>();
        parameters[1].Name.Should().Be("cancellationToken");
        parameters[1].HasDefaultValue.Should().BeTrue();
        parameters[1].DefaultValue.Should().BeNull();
    }

    [Fact]
    public void ResultAlgebra_ShouldExposeExactlyTheFrozenClosedVariants()
    {
        var baseType = typeof(ApplicationPreparationResult);
        baseType.IsAbstract.Should().BeTrue();

        var authorizedVariants = new[]
        {
            typeof(ApplicationPreparationResult.LoadOutcome),
            typeof(ApplicationPreparationResult.RealizationOutcome),
            typeof(ApplicationPreparationResult.Success)
        }
        .OrderBy(static type => type.FullName, StringComparer.Ordinal)
        .ToArray();

        var publicNestedVariants = baseType
            .GetNestedTypes(BindingFlags.Public)
            .Where(type => type.BaseType == baseType)
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        publicNestedVariants.Should().Equal(authorizedVariants);
        authorizedVariants.Should().OnlyContain(static type => type.IsSealed);

        var allDerivedTypes = baseType.Assembly
            .GetTypes()
            .Where(type => type != baseType && baseType.IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        allDerivedTypes.Should().Equal(authorizedVariants);

        var constructors = baseType.GetConstructors(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        constructors.Should().ContainSingle();
        constructors[0].IsPrivate.Should().BeTrue();
    }

    [Fact]
    public void ResultVariants_ShouldExposeOnlyTheirFrozenReadOnlyPayload()
    {
        AssertPayload(
            typeof(ApplicationPreparationResult.LoadOutcome),
            "Result",
            typeof(AIAssetGraphLoadResult));
        AssertPayload(
            typeof(ApplicationPreparationResult.RealizationOutcome),
            "Result",
            typeof(ApplicationRealizationResult));
        AssertPayload(
            typeof(ApplicationPreparationResult.Success),
            "Application",
            typeof(RealizedApplication));
    }

    [Fact]
    public void LoadOutcome_ShouldRejectNullAndSuccessfulLoadResult()
    {
        new Action(() => new ApplicationPreparationResult.LoadOutcome(null!))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("result");

        // Only the upstream positive variant is needed here; graph construction
        // semantics remain owned by the graph-loading contract.
        var graph = (AIAssetGraph)RuntimeHelpers.GetUninitializedObject(typeof(AIAssetGraph));
        var success = new AIAssetGraphLoadResult.Success(graph);

        new Action(() => new ApplicationPreparationResult.LoadOutcome(success))
            .Should().Throw<ArgumentException>()
            .Which.ParamName.Should().Be("result");
    }

    [Fact]
    public void LoadOutcome_ShouldPreserveExactNonSuccessResult()
    {
        AIAssetGraphLoadResult result = new AIAssetGraphLoadResult.RootDefinitionUnavailable(
            new AIAssetGraphRootDefinitionUnavailableContext(Key(AssetType.Project)));

        var outcome = new ApplicationPreparationResult.LoadOutcome(result);

        outcome.Result.Should().BeSameAs(result);
    }

    [Fact]
    public void RealizationOutcome_ShouldRejectNullAndSuccessfulRealizationResult()
    {
        new Action(() => new ApplicationPreparationResult.RealizationOutcome(null!))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("result");

        var success = new ApplicationRealizationResult.Success(CreateApplication());

        new Action(() => new ApplicationPreparationResult.RealizationOutcome(success))
            .Should().Throw<ArgumentException>()
            .Which.ParamName.Should().Be("result");
    }

    [Fact]
    public void RealizationOutcome_ShouldPreserveExactNonSuccessResult()
    {
        ApplicationRealizationResult result = new ApplicationRealizationResult.UnsupportedRoot(
            new ApplicationRealizationUnsupportedRootContext(Key(AssetType.Library)));

        var outcome = new ApplicationPreparationResult.RealizationOutcome(result);

        outcome.Result.Should().BeSameAs(result);
    }

    [Fact]
    public void Success_ShouldRejectNullApplication()
    {
        new Action(() => new ApplicationPreparationResult.Success(null!))
            .Should().Throw<ArgumentNullException>()
            .Which.ParamName.Should().Be("application");
    }

    [Fact]
    public void Success_ShouldPreserveExactRealizedApplication()
    {
        var application = CreateApplication();

        var outcome = new ApplicationPreparationResult.Success(application);

        outcome.Application.Should().BeSameAs(application);
    }

    private static void AssertPayload(Type variant, string name, Type payloadType)
    {
        var properties = variant.GetProperties(BindingFlags.Instance | BindingFlags.Public);
        properties.Should().ContainSingle();
        properties[0].Name.Should().Be(name);
        properties[0].PropertyType.Should().Be(payloadType);
        properties[0].CanRead.Should().BeTrue();
        properties[0].CanWrite.Should().BeFalse();
    }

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
}
