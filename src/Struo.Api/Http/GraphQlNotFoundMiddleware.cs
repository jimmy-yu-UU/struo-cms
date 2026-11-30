using Microsoft.AspNetCore.Http;

namespace Struo.Api.Http;

/// <summary>
/// A request to <c>/graphql</c> itself that the GraphQL endpoint answers with a 404 and no body, such as a POST of
/// another media type, a GET without a <c>query</c>, or the schema route while it is closed, is given the
/// <c>{ errors: [...] }</c> shape of <see cref="GraphQlTransportError"/> with the code
/// <see cref="ErrorCodes.NotFound"/>. The status stays 404, nothing is logged, and a response that has started, a
/// path under <c>/graphql</c> and a 404 of any other path are left as they are.
/// </summary>
internal sealed class GraphQlNotFoundMiddleware(RequestDelegate next)
{
    /// <summary>The message of the 404 for a request to <c>/graphql</c> that no GraphQL handler takes.</summary>
    internal const string NotFoundMessage = "The GraphQL endpoint does not take this request.";

    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);
        if (context.Response.StatusCode == StatusCodes.Status404NotFound
            && !context.Response.HasStarted
            && context.Request.Path.Equals(GraphQlTransportError.EndpointPath, StringComparison.OrdinalIgnoreCase))
            await GraphQlTransportError.WriteAsync(context, StatusCodes.Status404NotFound, ErrorCodes.NotFound, NotFoundMessage);
    }
}
