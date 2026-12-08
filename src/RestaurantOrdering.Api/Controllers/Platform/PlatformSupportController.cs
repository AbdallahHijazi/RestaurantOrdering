using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;
using RestaurantOrdering.Infrastructure.Services;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/support")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlatformSupportController(SupportService support, IOptions<PlatformJwtOptions> settings) : ControllerBase
{
    [HttpGet("categories")]
    [Authorize(Policy = PlatformAccess.ReadSupport)]
    public Task<object> Categories(CancellationToken ct) => support.Categories(Scope(), ct);

    [HttpPost("categories")]
    [HttpPost("categories/{id:guid}")]
    [Authorize(Policy = PlatformAccess.ConfigureSupport)]
    public Task<object> SaveCategory(Guid? id, SupportCategory input, CancellationToken ct) =>
        support.SaveCategory(Scope(mutation: true), id, input, ct);

    [HttpGet("tickets")]
    [Authorize(Policy = PlatformAccess.ReadSupport)]
    public Task<object> List(string? search, SupportTicketStatus? status, Guid? customer, Guid? restaurant,
        Guid? assignee, bool unassigned = false, int page = 1, CancellationToken ct = default) =>
        support.List(Scope(), search, status, customer, restaurant, assignee, unassigned, page, ct);

    [HttpGet("dashboard")]
    [Authorize(Policy = PlatformAccess.ReadSupport)]
    public Task<object> Dashboard(DateTimeOffset? since, DateTimeOffset? until, Guid? customer, Guid? restaurant,
        Guid? assignee, CancellationToken ct) => support.Dashboard(Scope(), since, until, customer, restaurant, assignee, ct);

    [HttpGet("tickets/{id:guid}")]
    [Authorize(Policy = PlatformAccess.ReadSupport)]
    public Task<object> Details(Guid id, CancellationToken ct) => support.Details(Scope(), id, ct);

    [HttpPost("tickets")]
    [Authorize(Policy = PlatformAccess.WriteSupport)]
    public async Task<object> Create(SupportTicketInput input, CancellationToken ct) =>
        new { Id = await support.Create(Scope(mutation: true), input, ct) };

    [HttpPost("tickets/{id:guid}/actions")]
    [Authorize(Policy = PlatformAccess.WriteSupport)]
    public async Task<IActionResult> Change(Guid id, SupportAction input, CancellationToken ct)
    {
        await support.Change(Scope(mutation: true), id, input, ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/attachments")]
    [RequestSizeLimit(SupportService.MaxAttachmentBytes + 16384)]
    [RequestFormLimits(MultipartBodyLengthLimit = SupportService.MaxAttachmentBytes + 16384)]
    [Authorize(Policy = PlatformAccess.WriteSupport)]
    public async Task<IActionResult> Upload(Guid id, IFormFile file, CancellationToken ct)
    {
        if (file.Length is 0 or > SupportService.MaxAttachmentBytes) return BadRequest();
        using var contents = new MemoryStream((int)file.Length);
        await file.CopyToAsync(contents, ct);
        return Ok(new { Id = await support.Attach(Scope(mutation: true), id, file.FileName, contents.ToArray(), ct) });
    }

    [HttpGet("tickets/{id:guid}/attachments/{fileId:guid}")]
    [Authorize(Policy = PlatformAccess.ReadSupport)]
    public async Task<IActionResult> Download(Guid id, Guid fileId, CancellationToken ct)
    {
        var file = await support.Download(Scope(), id, fileId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Content, "application/octet-stream", file.FileName);
    }

    private SupportContext Scope(bool mutation = false)
    {
        if (mutation && (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, settings.Value)))
            throw new ForbiddenException("Platform mutation origin was rejected.");
        return new SupportContext(HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile ??
            throw new ForbiddenException("Platform identity is required."), null);
    }
}
