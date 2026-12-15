using PulseStack.Abstractions.Models;
using Xunit;

namespace PulseStack.Tests.Providers;

public sealed class NamedModelRegistrationTests
{
    [Fact]
    public void Registration_preserves_distinct_identities()
    {
        var registration = new NamedModelRegistration("research", "OpenRouter", "openai/gpt-4.1");
        Assert.Equal("research", registration.Name);
        Assert.Equal("OpenRouter", registration.Provider);
        Assert.Equal("openai/gpt-4.1", registration.Model);
    }

    [Fact]
    public void Same_provider_model_can_have_distinct_names()
    {
        var research = new NamedModelRegistration("research", "OpenRouter", "openai/gpt-4.1");
        var extraction = new NamedModelRegistration("extraction", "OpenRouter", "openai/gpt-4.1");
        Assert.NotEqual(research, extraction);
        Assert.Equal(research.Model, extraction.Model);
    }

    [Theory]
    [InlineData(null, "provider", "model", "name")]
    [InlineData("", "provider", "model", "name")]
    [InlineData(" ", "provider", "model", "name")]
    [InlineData("name", null, "model", "provider")]
    [InlineData("name", "", "model", "provider")]
    [InlineData("name", " ", "model", "provider")]
    [InlineData("name", "provider", null, "model")]
    [InlineData("name", "provider", "", "model")]
    [InlineData("name", "provider", " ", "model")]
    public void Invalid_identity_is_rejected(string? name, string? provider, string? model, string parameter)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(
            () => new NamedModelRegistration(name!, provider!, model!));
        Assert.Equal(parameter, exception.ParamName);
    }
}
