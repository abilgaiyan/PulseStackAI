using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Tools;
using PulseStack.Core.Tools;
using Xunit;

namespace PulseStack.Tests.Tools;

public sealed class ToolAttributeTests
{
    public sealed record AddRequest(int A, int B);

    public sealed record AddResult(int Sum);

    public sealed class Clock
    {
        public string Prefix => "sum=";
    }

    public sealed class MathTools(Clock clock)
    {
        [Tool("Adds two numbers.", Category = "Math", Tags = ["math"])]
        public async Task<AddResult> AddAsync(AddRequest request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return new AddResult(request.A + request.B);
        }

        [Tool("Adds synchronously.", Name = "plus")]
        public AddResult Plus(AddRequest request) => new(request.A + request.B);

        [Tool("Adds with a value task.")]
        public ValueTask<string> Describe(AddRequest request)
            => ValueTask.FromResult($"{clock.Prefix}{request.A + request.B}");

        [Tool("Static tool.", ActionType = ToolActionType.Delete, RequiresConfirmation = true)]
        public static string Wipe(AddRequest request) => "wiped";

        [Tool("Always fails.")]
        public AddResult Boom(AddRequest request) => throw new TimeoutException("slow");

        public void NotATool()
        {
        }
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddSingleton<Clock>();
        services.AddPulseStackTools<MathTools>();
        return services.BuildServiceProvider();
    }

    private static Task<IToolExecutionResult> Run(ITool tool, string json)
        => tool.ExecuteAsync(new ToolExecutionContext { ToolName = tool.Name, Input = json });

    [Fact]
    public void Registers_only_marked_methods_with_default_names_and_metadata()
    {
        using var provider = Build();
        var tools = provider.GetServices<ITool>().ToDictionary(t => t.Name);

        Assert.Equal(
            new[] { "Add", "Boom", "Describe", "Wipe", "plus" },
            tools.Keys.Order(StringComparer.Ordinal).ToArray());

        var add = tools["Add"];
        Assert.Equal("Adds two numbers.", add.Description);
        Assert.Equal("Math", add.Category);
        Assert.Contains("math", add.Tags);
        Assert.NotNull(add.InputSchema);

        var wipe = tools["Wipe"].Descriptor;
        Assert.True(wipe.IsDestructive);
        Assert.True(wipe.RequiresConfirmation);
    }

    [Fact]
    public async Task Executes_async_sync_valuetask_and_static_methods()
    {
        using var provider = Build();
        var tools = provider.GetServices<ITool>().ToDictionary(t => t.Name);
        const string json = """{"a":2,"b":3}""";

        Assert.Equal(5, ((AddResult)(await Run(tools["Add"], json)).Value!).Sum);
        Assert.Equal(5, ((AddResult)(await Run(tools["plus"], json)).Value!).Sum);
        Assert.Equal("sum=5", (await Run(tools["Describe"], json)).Value);
        Assert.Equal("wiped", (await Run(tools["Wipe"], json)).Value);
    }

    [Fact]
    public async Task Handler_exceptions_keep_their_original_type()
    {
        using var provider = Build();
        var boom = provider.GetServices<ITool>().Single(t => t.Name == "Boom");

        await Assert.ThrowsAsync<TimeoutException>(() => Run(boom, """{"a":1,"b":1}"""));
    }

    public sealed class NoTools
    {
        public void Nothing()
        {
        }
    }

    public sealed class BadSignature
    {
        [Tool("Returns nothing.")]
        public void Run(AddRequest request)
        {
        }
    }

    public sealed class TooManyParameters
    {
        [Tool("Too many.")]
        public string Run(AddRequest request, string other) => other;
    }

    public sealed class DuplicateNames
    {
        [Tool("One.", Name = "same")]
        public string One(AddRequest request) => "1";

        [Tool("Two.", Name = "SAME")]
        public string Two(AddRequest request) => "2";
    }

    [Theory]
    [InlineData(typeof(NoTools), "no public methods marked")]
    [InlineData(typeof(BadSignature), "must return a value")]
    [InlineData(typeof(TooManyParameters), "one input parameter")]
    [InlineData(typeof(DuplicateNames), "more than one tool named")]
    public void Invalid_declarations_fail_at_registration(Type type, string expectedMessage)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddPulseStackTools(type));

        Assert.Contains(expectedMessage, error.Message);
    }
}
