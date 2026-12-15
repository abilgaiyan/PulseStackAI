using Microsoft.Extensions.AI;
using PulseStack.Abstractions.Models;

namespace PulseStack.Abstractions.Chat;

/// <summary>Optional provider capability for realizing a versioned model configuration.</summary>
public interface IConfiguredChatClientFactory : IChatClientFactory
{
    IChatClient Create(string model, ProviderModelConfiguration configuration);
}
