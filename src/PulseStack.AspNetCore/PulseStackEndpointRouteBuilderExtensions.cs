using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using PulseStack.Agents.Applications;

namespace PulseStack.AspNetCore;

/// <summary>Maps an application declared with <c>AddPulseStackApp</c> to HTTP endpoints.</summary>
public static class PulseStackEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the application under <paramref name="pattern"/>: <c>POST {pattern}</c> runs it with a JSON body
    /// <c>{ "input": "..." }</c>, and <c>GET {pattern}/health</c> checks that it can be prepared without
    /// calling a model. The returned group lets the host add authorization, CORS or rate limiting.
    /// </summary>
    /// <remarks>
    /// A step that fails is reported as <c>200</c> with <c>success: false</c>. <c>400</c> means the input was
    /// missing or too long. <c>500</c> means the application could not run; the cause is logged and the
    /// response carries only a trace id.
    /// </remarks>
    public static RouteGroupBuilder MapPulseStackApp(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        Action<PulseStackEndpointOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(pattern);

        var options = new PulseStackEndpointOptions();
        configure?.Invoke(options);
        if (options.MaxInputLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(configure), "MaxInputLength must be positive.");

        var group = endpoints.MapGroup(pattern);

        group.MapPost("", (Delegate)(async (
            [FromBody] PulseStackRunRequest request,
            [FromServices] IPulseStackApp app,
            [FromServices] ILoggerFactory loggerFactory,
            HttpContext http,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Input))
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "The input is required.");

            if (request.Input.Length > options.MaxInputLength)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: $"The input is longer than the {options.MaxInputLength} characters allowed.");
            }

            try
            {
                var result = await app.RunAsync(request.Input, cancellationToken).ConfigureAwait(false);

                return Results.Ok(new PulseStackRunResponse(
                    result.Success,
                    result.Output,
                    result.Error,
                    result.Usage,
                    result.Cost,
                    result.Duration?.TotalMilliseconds));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                return Failure(loggerFactory, http, exception, StatusCodes.Status500InternalServerError, "The application could not run.");
            }
        }));

        group.MapGet("health", (Delegate)(async (
            [FromServices] IPulseStackApp app,
            [FromServices] ILoggerFactory loggerFactory,
            HttpContext http,
            CancellationToken cancellationToken) =>
        {
            try
            {
                await app.InitializeAsync(cancellationToken).ConfigureAwait(false);
                return Results.Ok(new { status = "healthy" });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                return Failure(loggerFactory, http, exception, StatusCodes.Status503ServiceUnavailable, "The application is not ready.");
            }
        }));

        return group;
    }

    private static IResult Failure(
        ILoggerFactory loggerFactory,
        HttpContext http,
        Exception exception,
        int statusCode,
        string title)
    {
        loggerFactory.CreateLogger("PulseStack.AspNetCore").LogError(
            exception, "{Title} Trace id {TraceId}.", title, http.TraceIdentifier);

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            extensions: new Dictionary<string, object?> { ["traceId"] = http.TraceIdentifier });
    }
}
