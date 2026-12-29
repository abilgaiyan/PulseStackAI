using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace PulseStack.Support.Web;

/// <summary>
/// A deliberately simple scheme for the sample: callers send the configured key in <c>X-Api-Key</c>.
/// Replace it with JWT bearer, OAuth or your identity provider in a real application.
/// </summary>
internal sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<ApiKeyOptions>(options, logger, encoder)
{
    public const string Scheme = "ApiKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var expected = Options.Key;
        if (string.IsNullOrEmpty(expected) || !Request.Headers.TryGetValue("X-Api-Key", out var supplied))
            return Task.FromResult(AuthenticateResult.NoResult());

        // Compared in constant time so the key cannot be guessed from response timing.
        var matches = CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(supplied.ToString())),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

        if (!matches)
            return Task.FromResult(AuthenticateResult.Fail("The API key is not valid."));

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "api-key-client")], Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}

internal sealed class ApiKeyOptions : AuthenticationSchemeOptions
{
    public string? Key { get; set; }
}
