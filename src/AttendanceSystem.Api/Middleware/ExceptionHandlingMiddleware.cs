using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace AttendanceSystem.Api.Middleware;

public sealed class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IWebHostEnvironment _environment;

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IWebHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogDebug("Request was canceled by the client.");
        }
        catch (Exception exception)
        {
            if (context.Response.HasStarted)
            {
                _logger.LogError(
                    exception,
                    "Unhandled exception after the response started for {Method} {Path}",
                    context.Request.Method,
                    context.Request.Path);
                throw;
            }

            var (statusCode, title) = GetProblem(exception);
            _logger.LogError(
                exception,
                "Unhandled exception processing {Method} {Path}; returning {StatusCode}",
                context.Request.Method,
                context.Request.Path,
                statusCode);

            context.Response.Clear();
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/problem+json";

            var problem = new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Type = "about:blank",
                Instance = context.Request.Path
            };
            problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;

            if (statusCode >= StatusCodes.Status500InternalServerError)
            {
                problem.Detail = _environment.IsDevelopment()
                    ? exception.Message
                    : "An unexpected error occurred while processing the request.";
            }

            await JsonSerializer.SerializeAsync(
                context.Response.Body,
                problem,
                cancellationToken: context.RequestAborted);
        }
    }

    private static (int StatusCode, string Title) GetProblem(Exception exception)
    {
        var statusCode = exception switch
        {
            BadHttpRequestException badRequest => badRequest.StatusCode,
            ArgumentException => StatusCodes.Status400BadRequest,
            UnauthorizedAccessException => StatusCodes.Status403Forbidden,
            KeyNotFoundException => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status500InternalServerError
        };

        if (statusCode is < StatusCodes.Status400BadRequest or >= 600)
        {
            statusCode = StatusCodes.Status500InternalServerError;
        }

        return (statusCode, ReasonPhrases.GetReasonPhrase(statusCode));
    }
}
