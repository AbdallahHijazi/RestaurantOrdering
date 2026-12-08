using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Services;

namespace RestaurantOrdering.Api.Controllers.Admin;

[ApiController]
[Authorize(Policy = ApplicationPolicies.RestaurantOwnerOnly)]
[Route("api/v1/admin/restaurants/{restaurantId:guid}/support")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RestaurantSupportController(SupportService support) : ControllerBase
{
    [HttpGet("categories")]
    public Task<object> Categories(Guid restaurantId, CancellationToken ct) => support.Categories(new(null, restaurantId), ct);

    [HttpGet("tickets")]
    public Task<object> List(Guid restaurantId, string? search, SupportTicketStatus? status, int page = 1,
        CancellationToken ct = default) =>
        support.List(new(null, restaurantId), search, status, null, null, null, false, page, ct);

    [HttpGet("tickets/{id:guid}")]
    public Task<object> Details(Guid restaurantId, Guid id, CancellationToken ct) =>
        support.Details(new(null, restaurantId), id, ct);

    [HttpPost("tickets")]
    public async Task<object> Create(Guid restaurantId, RestaurantTicketInput input, CancellationToken ct) =>
        new { Id = await support.Create(new(null, restaurantId),
            new(null, restaurantId, input.CategoryId, input.Title, input.Description), ct) };

    [HttpPost("tickets/{id:guid}/actions")]
    public async Task<IActionResult> Change(Guid restaurantId, Guid id, RestaurantTicketAction input, CancellationToken ct)
    {
        await support.Change(new(null, restaurantId), id, new(input.Version, input.Action, input.Message, null, null, null), ct);
        return NoContent();
    }

    [HttpPost("tickets/{id:guid}/attachments")]
    [RequestSizeLimit(SupportService.MaxAttachmentBytes + 16384)]
    [RequestFormLimits(MultipartBodyLengthLimit = SupportService.MaxAttachmentBytes + 16384)]
    public async Task<IActionResult> Upload(Guid restaurantId, Guid id, IFormFile file, CancellationToken ct)
    {
        if (file.Length is 0 or > SupportService.MaxAttachmentBytes) return BadRequest();
        using var contents = new MemoryStream((int)file.Length);
        await file.CopyToAsync(contents, ct);
        return Ok(new { Id = await support.Attach(new(null, restaurantId), id, file.FileName, contents.ToArray(), ct) });
    }

    [HttpGet("tickets/{id:guid}/attachments/{fileId:guid}")]
    public async Task<IActionResult> Download(Guid restaurantId, Guid id, Guid fileId, CancellationToken ct)
    {
        var file = await support.Download(new(null, restaurantId), id, fileId, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Content, "application/octet-stream", file.FileName);
    }

    public sealed record RestaurantTicketInput(Guid CategoryId, string Title, string Description);
    public sealed record RestaurantTicketAction(Guid Version, string Action, string? Message);
}
