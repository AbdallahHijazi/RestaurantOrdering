using System.Net;
using RestaurantOrdering.Infrastructure.Services;

namespace RestaurantOrdering.Api.Extensions;

internal static class CustomDomainIngress
{
    private static readonly object TrustedGateway = new();

    public static Task CaptureProxyAsync(HttpContext context, RequestDelegate next)
    {
        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        context.Items[TrustedGateway] = IPAddress.TryParse(config["Deployment:ProxyAddress"], out var gateway) &&
            Equals(context.Connection.RemoteIpAddress?.MapToIPv6(), gateway.MapToIPv6());
        return next(context);
    }

    public static async Task CheckAsync(HttpContext context, RequestDelegate next)
    {
        var config = context.RequestServices.GetRequiredService<IConfiguration>();
        var host = context.Request.Host.Host.ToLowerInvariant();
        if (!config.GetSection("Domains:EdgeCertificates").GetChildren().Any(record =>
            string.Equals(record["Host"], host, StringComparison.OrdinalIgnoreCase)))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (context.Items[TrustedGateway] is not true || !context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var domain = await context.RequestServices.GetRequiredService<RestaurantDomains>()
            .ResolvePublic(host, context.RequestAborted);
        if (domain is not { } restaurant)
        {
            context.Response.StatusCode = context.Request.Path == "/api/v1/public/domain/check"
                ? StatusCodes.Status403Forbidden : StatusCodes.Status404NotFound;
            return;
        }

        var path = context.Request.Path;
        var menuPath = $"/r/{Uri.EscapeDataString(restaurant.Slug)}/menu";
        if (path == "/" && HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.Redirect(menuPath);
            return;
        }
        if (path == "/api/v1/public/domain/check" && HttpMethods.IsGet(context.Request.Method))
        {
            var source = context.Request.Headers["X-Custom-Menu-Path"].ToString();
            context.Response.StatusCode = string.Equals(source.Split('?')[0], menuPath, StringComparison.Ordinal)
                ? StatusCodes.Status204NoContent : StatusCodes.Status403Forbidden;
            return;
        }

        var allowedApi = path.StartsWithSegments($"/api/v1/public/restaurants/{restaurant.Slug}", out var rest) &&
            ((HttpMethods.IsGet(context.Request.Method) && (rest == "" || rest == "/menu" || rest == "/tables/resolve")) ||
            (HttpMethods.IsPost(context.Request.Method) && rest == "/orders"));
        var allowedImage = HttpMethods.IsGet(context.Request.Method) &&
            path.StartsWithSegments($"/uploads/{restaurant.Id:N}", out var image) &&
            image.Value is { } filename && filename.Count(c => c == '/') == 1;
        if (allowedApi || allowedImage) await next(context);
        else context.Response.StatusCode = StatusCodes.Status404NotFound;
    }
}
