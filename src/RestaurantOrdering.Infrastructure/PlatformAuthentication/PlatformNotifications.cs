using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed class PlatformNotificationState
{
    public Guid UserId { get; set; }
    public Guid EventId { get; set; }
    public DateTime? ReadUtc { get; set; }
    public DateTime? ArchivedUtc { get; set; }
}

public sealed class PlatformNotificationPreference
{
    public Guid UserId { get; set; }
    public bool Commercial { get; set; } = true;
    public bool Finance { get; set; } = true;
    public bool Ai { get; set; } = true;
    public bool Support { get; set; } = true;
    public bool Email { get; set; }
    public string Language { get; set; } = "en";
    public DateTime? EmailOptedInUtc { get; set; }
}

public sealed record NotificationPreferenceInput(bool Commercial, bool Finance, bool Ai, bool Email = false,
    string Language = "en", bool Support = true);
public sealed record PlatformNotice(Guid Id, string Category, string Event, string Severity, DateTime OccurredUtc, Guid? EntityId);

public sealed class PlatformNotifications(ApplicationDbContext business, PlatformIdentityDbContext identity, IDateTimeService clock)
{
    public async Task<object> List(PlatformProfile user, string? category, string? severity, string? search,
        DateTimeOffset? since, DateTimeOffset? until, bool? unread, bool archived, int page, CancellationToken ct)
    {
        if (search?.Length > 120) throw new ConflictException("Shorten the search term.");
        var (events, states) = await Feed(user, ct);
        var matching = events.Where(x => (category == null || x.Category == category) && (severity == null || x.Severity == severity) &&
            (search == null || x.Event.Contains(search, StringComparison.OrdinalIgnoreCase)) &&
            (since == null || x.OccurredUtc >= since.Value.UtcDateTime) && (until == null || x.OccurredUtc < until.Value.UtcDateTime) &&
            (states.GetValueOrDefault(x.Id)?.ArchivedUtc != null) == archived &&
            (unread == null || (states.GetValueOrDefault(x.Id)?.ReadUtc == null) == unread)).ToArray();
        var visible = matching.OrderByDescending(x => x.OccurredUtc).ThenBy(x => x.Id)
            .Skip((Math.Clamp(page, 1, 100000) - 1) * 25).Take(25).ToArray();
        var ids = visible.Select(x => x.Id).ToArray();
        var delivery = await identity.Set<PlatformMailDelivery>().AsNoTracking()
            .Where(x => x.UserId == user.Id && ids.Contains(x.EventId))
            .ToDictionaryAsync(x => x.EventId, ct);
        return new { TotalCount = matching.Length, PageSize = 25,
            Items = visible.Select(x => new { Notice = x, IsRead = states.GetValueOrDefault(x.Id)?.ReadUtc != null,
                MailStatus = delivery.GetValueOrDefault(x.Id) switch
                {
                    { AcceptedUtc: not null } => "accepted",
                    { FailedUtc: not null } => "failed",
                    not null => "pending",
                    _ => null
                } }) };
    }

    public async Task<int> CountUnread(PlatformProfile user, CancellationToken ct)
    {
        var (events, states) = await Feed(user, ct);
        return events.Count(x => states.GetValueOrDefault(x.Id) is not { ReadUtc: not null } and not { ArchivedUtc: not null });
    }

    public async Task Mark(PlatformProfile user, Guid? id, bool archive, CancellationToken ct)
    {
        var (events, _) = await Feed(user, ct);
        var candidates = id == null ? events : events.Where(x => x.Id == id).ToArray();
        if (id is Guid noticeId && candidates.Length == 0) throw new NotFoundException("Notification", noticeId);
        await using var transaction = await identity.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var ids = candidates.Select(x => x.Id).ToArray();
        var states = await identity.Set<PlatformNotificationState>().Where(x => x.UserId == user.Id && ids.Contains(x.EventId))
            .ToDictionaryAsync(x => x.EventId, ct);
        foreach (var notice in candidates)
        {
            if (!states.TryGetValue(notice.Id, out var state))
                identity.Add(state = new PlatformNotificationState { UserId = user.Id, EventId = notice.Id });
            state.ReadUtc ??= clock.UtcNow;
            if (archive) state.ArchivedUtc ??= clock.UtcNow;
        }
        await identity.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<NotificationPreferenceInput> Preferences(Guid userId, CancellationToken ct)
    {
        var row = await identity.Set<PlatformNotificationPreference>().AsNoTracking().SingleOrDefaultAsync(x => x.UserId == userId, ct);
        return row is null ? new(true, true, true) : new(row.Commercial, row.Finance, row.Ai, row.Email, row.Language, row.Support);
    }

    public async Task SavePreferences(Guid userId, NotificationPreferenceInput input, CancellationToken ct)
    {
        await using var transaction = await identity.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var row = await identity.Set<PlatformNotificationPreference>().FindAsync([userId], ct);
        if (row is null) identity.Add(row = new PlatformNotificationPreference { UserId = userId });
        if (input.Language is not ("ar" or "en")) throw new ConflictException("Select a supported email language.");
        if (input.Email && !await identity.Users.AnyAsync(x => x.Id == userId && x.EmailConfirmed && x.Email != null, ct))
            throw new ConflictException("Email notifications require a verified address.");
        if (input.Email && !row.Email) row.EmailOptedInUtc = clock.UtcNow;
        row.Email = input.Email;
        row.Language = input.Language;
        row.Commercial = input.Commercial;
        row.Finance = input.Finance;
        row.Ai = input.Ai;
        row.Support = input.Support;
        await identity.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    internal async Task<(PlatformNotice[] Events, Dictionary<Guid, PlatformNotificationState> States)> Feed(PlatformProfile user,
        CancellationToken ct)
    {
        var cutoff = clock.UtcNow.AddDays(-30);
        var prefs = await Preferences(user.Id, ct);
        var result = new List<PlatformNotice>();
        var teamAudit = user.Permissions.Contains(PlatformAccess.ReadAccountAudit);
        var finance = prefs.Finance && user.Permissions.Contains(PlatformAccess.FinanceRead);
        result.AddRange(await identity.Set<PlatformTeamAudit>().AsNoTracking()
            .Where(x => x.OccurredUtc >= cutoff && (x.Action == "finance.failed" ? finance : teamAudit || x.SubjectId == user.Id))
            .Select(x => new PlatformNotice(x.Id, x.Action == "finance.failed" ? "finance" : "security", x.Action,
                x.Action == "finance.failed" ? "critical" : "warning", x.OccurredUtc, null)).ToListAsync(ct));

        var customers = prefs.Commercial && user.Permissions.Contains(PlatformAccess.Customers);
        var restaurants = prefs.Commercial && user.Permissions.Contains(PlatformAccess.Restaurants);
        var subscriptions = prefs.Commercial && user.Permissions.Contains(PlatformAccess.Subscriptions);
        var ai = prefs.Ai && user.Permissions.Contains(PlatformAccess.ReadAiOperations);
        var support = prefs.Support && user.Permissions.Contains(PlatformAccess.ReadSupport);
        if (subscriptions || finance || ai || support)
            result.AddRange(await identity.Set<PlatformScheduledNotice>().AsNoTracking()
                .Where(x => x.OccurredUtc >= cutoff && (subscriptions && x.Category == "commercial" ||
                    finance && x.Category == "finance" || ai && x.Category == "ai" || support && x.Category == "support"))
                .Select(x => new PlatformNotice(x.Id, x.Category, x.Event, "warning", x.OccurredUtc, x.EntityId)).ToListAsync(ct));
        if (customers || restaurants || subscriptions || finance)
        {
            var events = await business.Set<CommercialAudit>().AsNoTracking().Where(x => x.OccurredUtc >= cutoff &&
                (customers && x.Action == "customer.created" || restaurants && x.Action == "restaurant.created" ||
                 subscriptions && (x.Action == "subscription.created" || x.Action == "subscription.trial" ||
                     x.Action == "subscription.renew" || x.Action == "subscription.suspend" ||
                     x.Action == "subscription.cancel" || x.Action == "subscription.change-plan") ||
                 finance && (x.Action == "invoice.issued" || x.Action == "payment.opening-credit-verified" ||
                     (x.Action == "payment.recorded" || x.Action == "finance.Refund") &&
                         business.Set<CommercialPayment>().Any(p => p.Id == x.SubjectId) ||
                     x.Action == "finance.CreditNote")))
                .Select(x => new { x.Id, x.Action, x.OccurredUtc, x.SubjectId }).ToListAsync(ct);
            result.AddRange(events.Select(x => new PlatformNotice(x.Id,
                x.Action.StartsWith("invoice.") || x.Action.StartsWith("payment.") || x.Action.StartsWith("finance.") ?
                    "finance" : "commercial", x.Action, "info", x.OccurredUtc, x.SubjectId)));
        }
        if (ai)
        {
            var events = await business.Set<AiBudgetEvent>().AsNoTracking().Where(x => x.OccurredAt >= cutoff &&
                (x.Kind == AiBudgetEventKind.Threshold || x.Kind == AiBudgetEventKind.Exhausted ||
                 x.Kind == AiBudgetEventKind.Blocked || x.Kind == AiBudgetEventKind.Uncertain || x.Kind == AiBudgetEventKind.Overrun))
                .Select(x => new { x.Id, x.Kind, x.OccurredAt }).ToListAsync(ct);
            result.AddRange(events.Select(x => new PlatformNotice(x.Id, "ai", "ai." + x.Kind,
                x.Kind == AiBudgetEventKind.Threshold ? "warning" : "critical", x.OccurredAt, null)));
        }
        if (support)
        {
            result.AddRange(await business.Set<SupportTicketEntry>().AsNoTracking()
                .Where(x => x.OccurredUtc >= cutoff && x.Event != "note" && x.Event != "attachment.added")
                .Select(x => new PlatformNotice(x.Id, "support", "support." + x.Event, "info", x.OccurredUtc, x.TicketId))
                .ToListAsync(ct));
        }
        var states = await identity.Set<PlatformNotificationState>().AsNoTracking().Where(x => x.UserId == user.Id)
            .ToDictionaryAsync(x => x.EventId, ct);
        return (result.ToArray(), states);
    }
}
