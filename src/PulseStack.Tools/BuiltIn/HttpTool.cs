using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using PulseStack.Abstractions.Tools;

namespace PulseStack.Tools.BuiltIn;

public sealed class HttpTool : ITool
{
    private const int DefaultMaxResponseBytes = 1_048_576; // 1 MiB safety cap
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly int _maxResponseBytes;

    public HttpTool(
        IHttpClientFactory httpClientFactory,
        int maxResponseBytes = DefaultMaxResponseBytes)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResponseBytes);

        _httpClientFactory = httpClientFactory;
        _maxResponseBytes = maxResponseBytes;
    }

    public string Name => "http";

    public string Description => "Fetches text content from public HTTP or HTTPS endpoints.";

    public string Category => "Web";

    public bool IsEnabled => true;

    public IReadOnlyCollection<string> Tags => ["http", "web", "api"];

    public ToolDescriptor Descriptor => new()
    {
        Name = Name,
        Description = Description,
        ActionType = ToolActionType.Read,
        RequiredRoles = [],
        RequiredPermissions = [],
        AllowedScopes = [],
        IsDestructive = false,
        RequiresConfirmation = false
    };

    public async Task<IToolExecutionResult> ExecuteAsync(
        ToolExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        var input = context.Input?.ToString()?.Trim();

        if (string.IsNullOrWhiteSpace(input))
        {
            return ToolExecutionResult<string>.Failure(
                "Input is required. Provide an absolute http:// or https:// URL.");
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ToolExecutionResult<string>.Failure(
                "Invalid URL. Only absolute http:// and https:// URLs are permitted.");
        }

        if (await IsBlockedHostAsync(uri, cancellationToken).ConfigureAwait(false))
        {
            return ToolExecutionResult<string>.Failure(
                "Blocked URL host. Requests to localhost, link-local, or private network addresses are not allowed.");
        }

        try
        {
            var client = _httpClientFactory.CreateClient("PulseStack");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            var content = await ReadBoundedStringAsync(response, _maxResponseBytes, cancellationToken)
                .ConfigureAwait(false);

            return ToolExecutionResult<string>.Success(content);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ToolExecutionResult<string>.Failure($"HTTP request failed: {ex.Message}");
        }
    }

    private static async Task<bool> IsBlockedHostAsync(Uri uri, CancellationToken cancellationToken)
    {
        var host = uri.DnsSafeHost;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        if (IPAddress.TryParse(host, out var literalAddress))
            return IsPrivateOrReserved(literalAddress);

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            return addresses.Length == 0 || addresses.Any(IsPrivateOrReserved);
        }
        catch (SocketException)
        {
            return true;
        }
    }

    private static bool IsPrivateOrReserved(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
            return true;

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        var bytes = address.GetAddressBytes();
        if (bytes.Length == 4)
        {
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 => bytes[1] is >= 64 and <= 127,
                127 => true,
                169 => bytes[1] == 254,
                172 => bytes[1] is >= 16 and <= 31,
                192 => bytes[1] == 168,
                _ => false
            };
        }

        return address.IsIPv6LinkLocal ||
               address.IsIPv6SiteLocal ||
               address.IsIPv6Multicast ||
               (bytes.Length == 16 && (bytes[0] & 0xFE) == 0xFC);
    }

    private static async Task<string> ReadBoundedStringAsync(
        HttpResponseMessage response,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is long length && length > maxBytes)
            throw new InvalidOperationException($"Response exceeds the maximum allowed size of {maxBytes} bytes.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int totalRead = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;

            totalRead += read;
            if (totalRead > maxBytes)
                throw new InvalidOperationException($"Response exceeds the maximum allowed size of {maxBytes} bytes.");

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
