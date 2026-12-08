using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Text;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Infrastructure.Services;

public sealed record SupportContext(PlatformProfile? Platform, Guid? RestaurantId);
public sealed record SupportTicketInput(Guid? CustomerId, Guid? RestaurantId, Guid CategoryId, string Title, string Description);
public sealed record SupportAction(Guid Version, string Action, string? Message, SupportTicketStatus? Status,
    SupportPriority? Priority, Guid? AssigneeId);

public sealed class SupportService(ApplicationDbContext db, IDateTimeService clock, IRestaurantAuthorizationService restaurantAccess,
    ICurrentUserService currentUser, UserManager<PlatformUser> users, PlatformTeam team)
{
    public async Task<object> Categories(SupportContext scope, CancellationToken ct)
    {
        await Authorize(scope, PlatformAccess.ReadSupport, ct);
        return await db.Set<SupportCategory>().AsNoTracking().Where(x => scope.Platform != null || x.Enabled)
            .OrderBy(x => x.NameEn).ToListAsync(ct);
    }

    public async Task<object> List(SupportContext scope, string? search, SupportTicketStatus? status,
        Guid? customer, Guid? restaurant, Guid? assignee, bool unassigned, int page, CancellationToken ct)
    {
        await Authorize(scope, PlatformAccess.ReadSupport, ct);
        search = search?.Trim();
        var rows = Scoped(scope).AsNoTracking().Where(x =>
            (search == null || x.Title.Contains(search)) && (status == null || x.Status == status) &&
            (customer == null || x.CustomerId == customer) && (restaurant == null || x.RestaurantId == restaurant) &&
            (assignee == null || x.AssigneeId == assignee) && (!unassigned || x.AssigneeId == null));
        if (scope.Platform is null && (assignee.HasValue || unassigned))
            throw new ForbiddenException("Assignment filters require platform access.");
        return new { TotalCount = await rows.CountAsync(ct), PageSize = 25,
            Items = await rows.OrderByDescending(x => x.UpdatedUtc).ThenBy(x => x.Id)
                .Skip((Math.Clamp(page, 1, 4000) - 1) * 25).Take(25)
                .Select(x => new { x.Id, x.Title, x.Status, x.Priority, x.RestaurantId, x.UpdatedUtc,
                    AssigneeId = scope.Platform != null ? x.AssigneeId : null }).ToListAsync(ct) };
    }

    public async Task<object> Details(SupportContext scope, Guid id, CancellationToken ct)
    {
        await Authorize(scope, PlatformAccess.ReadSupport, ct);
        var row = await Find(scope, id, ct);
        var entries = db.Set<SupportTicketEntry>().AsNoTracking().Where(x => x.TicketId == id &&
            (scope.Platform != null || !x.Internal && (x.Event == "created" || x.Event == "reply")));
        return new { row.Id, Reference = row.Id.ToString("N").ToUpperInvariant(), row.Version, row.Title, row.CategoryId,
            row.RestaurantId, row.Status, row.Priority, row.CreatedUtc, row.UpdatedUtc, row.FirstResponseUtc,
            row.ResolvedUtc, row.ClosedUtc, AssigneeId = scope.Platform != null ? row.AssigneeId : null,
            Attachments = await db.Set<SupportAttachment>().Where(x => x.TicketId == id)
                .Select(x => new { x.Id, x.FileName, x.CreatedUtc }).ToListAsync(ct),
            Entries = await entries.OrderBy(x => x.OccurredUtc).ThenBy(x => x.Id).Select(x => new
            { x.Id, x.Event, x.Body, x.OccurredUtc, x.PlatformActor, x.Internal,
                ActorId = scope.Platform == null ? (Guid?)null : x.ActorId }).ToListAsync(ct) };
    }

    public const int MaxAttachmentBytes = 128 * 1024;

    public async Task<Guid> Attach(SupportContext scope, Guid id, string name, byte[] contents, CancellationToken ct)
    {
        var actor = await Authorize(scope, PlatformAccess.WriteSupport, ct);
        if (name.Length is < 5 or > 120 || !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or ' ')) || name.Contains("..") ||
            contents.Length is 0 or > MaxAttachmentBytes)
            throw new ConflictException("Only plain-text attachments up to 128 KiB are accepted.");
        try
        {
            var text = new UTF8Encoding(false, true).GetString(contents);
            if (text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                throw new ConflictException("Invalid plain-text content.");
        }
        catch (DecoderFallbackException) { throw new ConflictException("Invalid UTF-8 attachment."); }

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var ticket = await Find(scope, id, ct);
        if (ticket.Status is SupportTicketStatus.Resolved or SupportTicketStatus.Closed ||
            await db.Set<SupportAttachment>().CountAsync(x => x.TicketId == id, ct) >= 5)
            throw new ConflictException("Attachments are unavailable on closed tickets or after five files.");
        var file = new SupportAttachment { TicketId = id, ActorId = actor, FileName = name, Content = contents, CreatedUtc = clock.UtcNow };
        db.Add(file);
        AddEntry(ticket, actor, scope, "attachment.added", "", true);
        await SupportDomainModel.SaveChanges(db, ct);
        await transaction.CommitAsync(ct);
        return file.Id;
    }

    public async Task<SupportAttachment> Download(SupportContext scope, Guid id, Guid fileId, CancellationToken ct)
    {
        await Authorize(scope, PlatformAccess.ReadSupport, ct);
        await Find(scope, id, ct);
        return await db.Set<SupportAttachment>().AsNoTracking().SingleOrDefaultAsync(x => x.TicketId == id && x.Id == fileId, ct)
            ?? throw new NotFoundException("Support attachment", fileId);
    }

    public async Task<object> Dashboard(SupportContext scope, DateTimeOffset? since, DateTimeOffset? until,
        Guid? customer, Guid? restaurant, Guid? assignee, CancellationToken ct)
    {
        await Authorize(scope, PlatformAccess.ReadSupport, ct);
        if (scope.Platform is null) throw new ForbiddenException("Support reporting requires platform access.");
        var start = since?.UtcDateTime ?? clock.UtcNow.AddDays(-30);
        var end = until?.UtcDateTime ?? clock.UtcNow;
        if (start >= end || (end - start).TotalDays > 366) throw new ConflictException("Select a period of up to one year.");
        var rows = await (from ticket in db.Set<SupportTicket>().AsNoTracking()
            join category in db.Set<SupportCategory>() on ticket.CategoryId equals category.Id
            where ticket.CreatedUtc >= start && ticket.CreatedUtc < end && (customer == null || ticket.CustomerId == customer)
                && (restaurant == null || ticket.RestaurantId == restaurant) && (assignee == null || ticket.AssigneeId == assignee)
            select new { Ticket = ticket, Category = category }).ToListAsync(ct);
        var ongoing = rows.Where(x => x.Ticket.Status is not (SupportTicketStatus.Resolved or SupportTicketStatus.Closed)).ToArray();
        var now = clock.UtcNow;
        return new
        {
            Total = rows.Count, Open = rows.Count(x => x.Ticket.Status == SupportTicketStatus.Open),
            InProgress = rows.Count(x => x.Ticket.Status == SupportTicketStatus.InProgress),
            Unassigned = ongoing.Count(x => x.Ticket.AssigneeId == null),
            Resolved = rows.Count(x => x.Ticket.Status == SupportTicketStatus.Resolved),
            Closed = rows.Count(x => x.Ticket.Status == SupportTicketStatus.Closed),
            Overdue = ongoing.Count(x =>
                (x.Ticket.FirstResponseUtc == null && x.Category.FirstResponseMinutes is int response &&
                    (now - x.Ticket.CreatedUtc).TotalMinutes >= response) ||
                (x.Category.ResolutionMinutes is int resolution &&
                    (now - x.Ticket.CreatedUtc).TotalSeconds - x.Ticket.WaitingSeconds -
                    (x.Ticket.WaitingSinceUtc is DateTime waiting ? (now - waiting).TotalSeconds : 0) >= resolution * 60L)),
            FirstResponseMinutes = Timing(rows.Where(x => x.Ticket.FirstResponseUtc.HasValue)
                .Select(x => (x.Ticket.FirstResponseUtc!.Value - x.Ticket.CreatedUtc).TotalMinutes)),
            ResolutionMinutes = Timing(rows.Where(x => x.Ticket.ResolvedUtc.HasValue)
                .Select(x => Math.Max(0, (x.Ticket.ResolvedUtc!.Value - x.Ticket.CreatedUtc).TotalMinutes - x.Ticket.WaitingSeconds / 60d))),
            Priority = rows.GroupBy(x => x.Ticket.Priority).Select(group => new { Key = group.Key, Count = group.Count() }),
            Categories = rows.GroupBy(x => x.Ticket.CategoryId).Select(group => new { Key = group.Key, Count = group.Count() }),
            Workload = ongoing.GroupBy(x => x.Ticket.AssigneeId).Select(group => new { Key = group.Key, Count = group.Count() })
        };
    }

    private static object Timing(IEnumerable<double> minutes)
    {
        var sorted = minutes.Order().ToArray();
        return new { Samples = sorted.Length, Average = sorted.Length == 0 ? (double?)null : sorted.Average(),
            Median = sorted.Length == 0 ? (double?)null : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2 };
    }

    public async Task<Guid> Create(SupportContext scope, SupportTicketInput input, CancellationToken ct)
    {
        var actor = await Authorize(scope, PlatformAccess.WriteSupport, ct);
        var restaurant = scope.RestaurantId ?? input.RestaurantId;
        var customer = input.CustomerId;
        if (restaurant is Guid restaurantId)
        {
            var link = await db.Set<CommercialRestaurant>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.RestaurantId == restaurantId, ct);
            if (link is null || customer.HasValue && customer != link.CustomerId)
                throw new ConflictException("The restaurant must belong to the selected commercial customer.");
            customer = link.CustomerId;
        }
        if (!customer.HasValue || !await db.Set<CommercialCustomer>().AnyAsync(x => x.Id == customer, ct))
            throw new ConflictException("Select a commercial customer.");
        if (!await db.Set<SupportCategory>().AnyAsync(x => x.Id == input.CategoryId && x.Enabled, ct))
            throw new ConflictException("Select an active support category.");

        var now = clock.UtcNow;
        var row = new SupportTicket { CustomerId = customer.Value, RestaurantId = restaurant, CategoryId = input.CategoryId,
            CreatedBy = actor, CreatedByPlatform = scope.Platform != null, Title = Required(input.Title, 200),
            CreatedUtc = now, UpdatedUtc = now };
        db.Add(row);
        AddEntry(row, actor, scope, "created", Required(input.Description, 6000), false);
        await SupportDomainModel.SaveChanges(db, ct);
        return row.Id;
    }

    public async Task Change(SupportContext scope, Guid id, SupportAction input, CancellationToken ct)
    {
        var permission = input.Action == "assign" ? PlatformAccess.AssignSupport : PlatformAccess.WriteSupport;
        var actor = await Authorize(scope, permission, ct);
        if (scope.Platform is null && input.Action is not ("reply" or "reopen"))
            throw new ForbiddenException("This action requires a platform operator.");
        var row = await Find(scope, id, ct);
        if (row.Version != input.Version) throw new ConflictException("Reload the ticket and retry.");
        var now = clock.UtcNow;
        var internalEntry = false;
        var activity = input.Action;
        string message;
        switch (input.Action)
        {
            case "assign":
                if (input.AssigneeId is Guid assignee &&
                    (await users.FindByIdAsync(assignee.ToString()) is not { IsActive: true } user ||
                     (await team.Profile(user, ct))?.Permissions.Contains(PlatformAccess.WriteSupport) != true))
                    throw new ConflictException("Select an active support operator.");
                message = $"{row.AssigneeId} → {input.AssigneeId}";
                activity = input.AssigneeId == null ? "unassigned" : row.AssigneeId.HasValue ? "reassigned" : "assign";
                row.AssigneeId = input.AssigneeId;
                internalEntry = true;
                break;
            case "priority" when input.Priority is { } priority && Enum.IsDefined(priority):
                message = $"{row.Priority} → {priority}";
                row.Priority = priority;
                internalEntry = true;
                break;
            case "note":
                message = Required(input.Message, 6000);
                internalEntry = true;
                break;
            case "reply" when row.Status is not (SupportTicketStatus.Closed or SupportTicketStatus.Resolved):
                message = Required(input.Message, 6000);
                if (scope.Platform != null) row.FirstResponseUtc ??= now;
                else if (row.Status == SupportTicketStatus.WaitingForCustomer)
                    ChangeStatus(row, SupportTicketStatus.WaitingForSupport, now);
                break;
            case "reopen" when row.Status is SupportTicketStatus.Closed or SupportTicketStatus.Resolved:
                message = $"{row.Status} → {SupportTicketStatus.WaitingForSupport}";
                ChangeStatus(row, SupportTicketStatus.WaitingForSupport, now);
                break;
            case "status" when input.Status is { } status && CanTransition(row.Status, status):
                message = $"{row.Status} → {status}";
                ChangeStatus(row, status, now);
                activity = status switch { SupportTicketStatus.Resolved => "resolved", SupportTicketStatus.Closed => "closed", _ => "status" };
                break;
            default:
                throw new ConflictException("This ticket action or status transition is unavailable.");
        }
        row.Version = Guid.NewGuid();
        row.UpdatedUtc = now;
        AddEntry(row, actor, scope, activity, message, internalEntry);
        await SupportDomainModel.SaveChanges(db, ct);
    }

    public async Task<object> SaveCategory(SupportContext scope, Guid? id, SupportCategory input, CancellationToken ct)
    {
        await Authorize(scope, PlatformAccess.ConfigureSupport, ct);
        if (input.FirstResponseMinutes is <= 0 or > 525600 || input.ResolutionMinutes is <= 0 or > 525600)
            throw new ConflictException("SLA targets must be positive minutes within one year.");
        var row = id is Guid key ? await db.Set<SupportCategory>().FindAsync([key], ct)
            ?? throw new NotFoundException("Support category", key) : new SupportCategory();
        row.NameAr = Required(input.NameAr, 120);
        row.NameEn = Required(input.NameEn, 120);
        row.Enabled = input.Enabled;
        row.FirstResponseMinutes = input.FirstResponseMinutes;
        row.ResolutionMinutes = input.ResolutionMinutes;
        if (!id.HasValue) db.Add(row);
        await SupportDomainModel.SaveChanges(db, ct);
        return row;
    }

    private IQueryable<SupportTicket> Scoped(SupportContext scope) => scope.RestaurantId is Guid restaurant
        ? db.Set<SupportTicket>().Where(x => x.RestaurantId == restaurant &&
            db.Set<CommercialRestaurant>().Any(link => link.RestaurantId == restaurant && link.CustomerId == x.CustomerId))
        : db.Set<SupportTicket>();

    private async Task<SupportTicket> Find(SupportContext scope, Guid id, CancellationToken ct) =>
        await Scoped(scope).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Support ticket", id);

    private async Task<Guid> Authorize(SupportContext scope, string permission, CancellationToken ct)
    {
        if (scope is { Platform: { } profile, RestaurantId: null } && profile.Permissions.Contains(permission))
            return profile.Id;
        if (scope is { Platform: null, RestaurantId: Guid restaurant } &&
            permission is PlatformAccess.ReadSupport or PlatformAccess.WriteSupport)
        {
            await restaurantAccess.EnsureCurrentUserOwnsRestaurantAsync(restaurant, ct);
            return currentUser.UserId ?? throw new ForbiddenException("Restaurant identity is required.");
        }
        throw new ForbiddenException("Support access was denied.");
    }

    private void AddEntry(SupportTicket row, Guid actor, SupportContext scope, string action, string body, bool internalEntry) =>
        db.Add(new SupportTicketEntry { TicketId = row.Id, ActorId = actor, PlatformActor = scope.Platform != null,
            Event = action, Body = body, Internal = internalEntry, OccurredUtc = clock.UtcNow });

    private static string Required(string? value, int max) => value?.Trim() is { Length: > 0 } trimmed && trimmed.Length <= max
        ? trimmed : throw new ConflictException($"A value of at most {max} characters is required.");

    private static bool CanTransition(SupportTicketStatus from, SupportTicketStatus to) => from switch
    {
        SupportTicketStatus.Open or SupportTicketStatus.WaitingForSupport =>
            to is SupportTicketStatus.InProgress or SupportTicketStatus.WaitingForCustomer or SupportTicketStatus.Resolved,
        SupportTicketStatus.InProgress => to is SupportTicketStatus.WaitingForCustomer or SupportTicketStatus.WaitingForSupport or SupportTicketStatus.Resolved,
        SupportTicketStatus.WaitingForCustomer => to is SupportTicketStatus.WaitingForSupport or SupportTicketStatus.InProgress or SupportTicketStatus.Resolved,
        SupportTicketStatus.Resolved => to is SupportTicketStatus.Closed,
        _ => false
    };

    private static void ChangeStatus(SupportTicket row, SupportTicketStatus next, DateTime now)
    {
        if (row.WaitingSinceUtc is DateTime waiting) row.WaitingSeconds += Math.Max(0, (long)(now - waiting).TotalSeconds);
        row.WaitingSinceUtc = next == SupportTicketStatus.WaitingForCustomer ? now : null;
        row.ResolvedUtc = next switch { SupportTicketStatus.Resolved => now, SupportTicketStatus.Closed => row.ResolvedUtc, _ => null };
        row.ClosedUtc = next == SupportTicketStatus.Closed ? now : null;
        row.Status = next;
    }
}
