using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Ordering.Application.Exceptions;

namespace Ordering.API.Extensions;

/// <summary>Maps the application's domain exceptions to proper HTTP responses (400 with field errors / 404) instead of a generic 500.</summary>
public sealed class OrderingExceptionHandler(IProblemDetailsService problemDetailsService, ILogger<OrderingExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem;

        switch (exception)
        {
            case ValidationException validation:
                logger.LogWarning("Validation failed for {Method} {Path}: {Errors}",
                    httpContext.Request.Method, httpContext.Request.Path, validation.Errors);
                problem = new ValidationProblemDetails(validation.Errors)
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "One or more validation errors occurred"
                };
                break;

            case NotFoundException notFound:
                logger.LogWarning("{Message}", notFound.Message);
                problem = new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Resource not found",
                    Detail = notFound.Message
                };
                break;

            default:
                return false;
        }

        problem.Instance = httpContext.Request.Path;
        httpContext.Response.StatusCode = problem.Status!.Value;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problem
        });
    }
}
