namespace McDarg;

/// <summary>
/// Tells each request to MCP which application's address it uses, before a tool runs. A name the
/// settings do not hold gets 404 with the reason, so that a wrong address shows when the
/// application connects. While the data folder is not read yet, the settings are not known, and
/// the tools themselves refuse until they are.
/// </summary>
internal static class ApplicationAddresses
{
    public static IApplicationBuilder UseApplicationAddresses(this IApplicationBuilder app, DataFolder data) => app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/mcp", out var rest))
        {
            string name = (rest.Value ?? "").Trim('/');
            var viewer = context.RequestServices.GetRequiredService<Viewer>();
            viewer.Set(name.Length == 0 ? null : name);
            if (name.Length > 0 && data.Store is { } store && !store.Settings.Applications.ContainsKey(name))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync(viewer.Unknown);
                return;
            }
        }
        await next(context);
    });
}
