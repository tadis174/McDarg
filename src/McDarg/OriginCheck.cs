namespace McDarg;

/// <summary>
/// The check of the Origin header that MCP requires of a server, against web pages that reach a
/// server on this machine through the browser. A browser names the page a request comes from in
/// that header, while a program such as an MCP client names none. A request without one passes,
/// and one from a page passes only where the page is McDarg's own; any other gets 403.
/// </summary>
internal static class OriginCheck
{
    public static IApplicationBuilder UseOriginCheck(this IApplicationBuilder app, int port)
    {
        string[] own = [$"http://127.0.0.1:{port}", $"http://localhost:{port}", $"http://[::1]:{port}"];
        return app.Use(async (context, next) =>
        {
            var origin = context.Request.Headers.Origin;
            if (origin.Count > 0 && !own.Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(context);
        });
    }
}
