namespace PulseStack.Providers.OpenRouter.Options;

public sealed class OpenRouterModelOptions
{
    public string Id { get; set; } = string.Empty;

    public float? Temperature { get; set; }

    public int? MaxOutputTokens { get; set; }

    public OpenRouterRoutingOptions Routing { get; } = new();
}

public sealed class OpenRouterRoutingOptions
{
    public bool? AllowFallbacks { get; set; }
}
