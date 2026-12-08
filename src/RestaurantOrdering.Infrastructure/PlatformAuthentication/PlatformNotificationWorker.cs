using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication;

public sealed class PlatformScheduledNotice
{
    public Guid Id { get; set; }
    public Guid EntityId { get; set; }
    public string Category { get; set; } = "";
    public string Event { get; set; } = "";
    public DateTime OccurredUtc { get; set; }
}

public sealed class PlatformMailDelivery
{
    public Guid UserId { get; set; }
    public Guid EventId { get; set; }
    public int Attempts { get; set; }
    public Guid? Lease { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime? AcceptedUtc { get; set; }
    public DateTime? FailedUtc { get; set; }
}

public sealed class PlatformNotificationOptions
{
    public bool WorkerEnabled { get; set; }
    public int? SubscriptionReminderDays { get; set; }
    public int? InvoiceReminderDays { get; set; }
    public int? AiFailureThreshold { get; set; }
    public int? AiFailureWindowMinutes { get; set; }
    public int? SupportWarningMinutes { get; set; }
    public int PollSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 5;
    public int RetrySeconds { get; set; } = 60;
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool RequireTls { get; set; } = true;
    public string? FromAddress { get; set; }
    public string? SmtpUser { get; set; }
    public string? SmtpPassword { get; set; }
    public bool MailConfigured => !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(FromAddress) &&
        (RequireTls || SmtpHost is "localhost" or "127.0.0.1" or "::1" or "mailpit");
}

public sealed class PlatformNotificationWorker(IServiceScopeFactory scopes, IOptions<PlatformNotificationOptions> options,
    ILogger<PlatformNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.WorkerEnabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(settings.PollSeconds, 15, 3600)));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PlatformNotificationDelivery>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning("Platform notification cycle failed ({ErrorType}); persisted events remain available.", error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

public sealed class PlatformNotificationDelivery(ApplicationDbContext business, PlatformIdentityDbContext identity,
    PlatformNotifications notifications, PlatformTeam team, IDateTimeService clock, IOptions<PlatformNotificationOptions> options,
    IOptions<PlatformJwtOptions> platform, IPlatformInvitationProtection protection, ILogger<PlatformNotificationDelivery> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        if (!platform.Value.Enabled) return;
        var settings = options.Value;
        await Schedule(settings, ct);
        if (!settings.MailConfigured) return;
        await SendInvitations(settings, ct);
        var recipients = await (from preference in identity.Set<PlatformNotificationPreference>()
            join user in identity.Users on preference.UserId equals user.Id
            where preference.Email && user.IsActive && user.EmailConfirmed && user.Email != null
            select new { User = user, preference.Language, preference.EmailOptedInUtc }).AsNoTracking().ToListAsync(ct);
        foreach (var recipient in recipients)
        {
            if (await team.Profile(recipient.User, ct) is not { } profile ||
                !profile.Permissions.Contains(PlatformAccess.ReadNotifications)) continue;
            var (events, states) = await notifications.Feed(profile, ct);
            var unarchived = events.Where(x => recipient.EmailOptedInUtc != null && x.OccurredUtc >= recipient.EmailOptedInUtc &&
                states.GetValueOrDefault(x.Id)?.ArchivedUtc == null).ToArray();
            var ids = unarchived.Select(x => x.Id).ToArray();
            var existing = await identity.Set<PlatformMailDelivery>().AsNoTracking()
                .Where(x => x.UserId == profile.Id && ids.Contains(x.EventId)).ToDictionaryAsync(x => x.EventId, ct);
            foreach (var notice in unarchived.Where(x => !existing.TryGetValue(x.Id, out var row) ||
                (row.AcceptedUtc == null && row.FailedUtc == null && row.NextAttemptUtc <= clock.UtcNow)).Take(50))
            {
                await Deliver(profile, recipient.Language, notice, settings, ct);
            }
        }
    }

    private async Task Schedule(PlatformNotificationOptions settings, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var horizon = today.AddDays(Math.Clamp(settings.SubscriptionReminderDays ?? 0, 0, 90));
        var terms = await business.Set<CommercialSubscription>().AsNoTracking()
            .Where(x => (x.State == SubscriptionState.Active || x.State == SubscriptionState.Trial) &&
                x.EndsBefore >= today.AddDays(-30) && x.EndsBefore <= horizon)
            .Select(x => new { x.Id, x.State, x.EndsBefore }).ToListAsync(ct);
        var candidates = new List<PlatformScheduledNotice>();
        void Append(Guid id, string category, string action, DateOnly date)
        {
            var key = SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{id:N}:{action}:{date:yyyy-MM-dd}")));
            candidates.Add(new() { Id = new Guid(key.AsSpan(0, 16)), EntityId = id, Event = action, Category = category, OccurredUtc = now });
        }
        foreach (var term in terms)
        {
            if (term.EndsBefore > today && settings.SubscriptionReminderDays is null or <= 0) continue;
            var prefix = term.State == SubscriptionState.Trial ? "subscription.trial-" : "subscription.";
            Append(term.Id, "commercial", prefix + (term.EndsBefore <= today ? "expired" : "expiring"), term.EndsBefore);
        }
        var latest = today.AddDays(Math.Clamp(settings.InvoiceReminderDays ?? 0, 0, 90));
        var invoices = await business.Set<CommercialInvoice>().AsNoTracking()
            .Where(x => x.Lifecycle == InvoiceLifecycle.Issued && x.DueOn >= today.AddDays(-30) && x.DueOn <= latest &&
                x.Total > business.Set<CommercialFinancialEntry>().Where(e => e.InvoiceId == x.Id)
                    .Sum(e => (decimal?)(e.Kind == FinancialEntryKind.AllocationReversal ? -e.Amount : e.Amount)).GetValueOrDefault())
            .Select(x => new { x.Id, x.DueOn }).ToListAsync(ct);
        foreach (var invoice in invoices)
        {
            if (invoice.DueOn >= today && settings.InvoiceReminderDays is null or <= 0) continue;
            Append(invoice.Id, "finance", invoice.DueOn < today ? "invoice.overdue" : "invoice.due-soon", invoice.DueOn);
        }
        if (settings.AiFailureThreshold is >= 2 && settings.AiFailureWindowMinutes is >= 1 and <= 1440)
        {
            var start = now.AddMinutes(-settings.AiFailureWindowMinutes.Value);
            var restaurants = await business.Set<AiUsageOperation>().AsNoTracking()
                .Where(x => x.CompletedAt >= start && (x.Outcome == AiOperationOutcome.ProviderError ||
                    x.Outcome == AiOperationOutcome.RateLimited || x.Outcome == AiOperationOutcome.TimedOut ||
                    x.Outcome == AiOperationOutcome.NetworkError))
                .GroupBy(x => x.RestaurantId).Where(group => group.Count() >= settings.AiFailureThreshold.Value)
                .Select(group => group.Key).ToListAsync(ct);
            foreach (var restaurant in restaurants) Append(restaurant, "ai", "ai.repeated-failures", today);
        }
        var supportTargets = await (from ticket in business.Set<SupportTicket>().AsNoTracking()
            join category in business.Set<SupportCategory>() on ticket.CategoryId equals category.Id
            where ticket.Status != SupportTicketStatus.Resolved && ticket.Status != SupportTicketStatus.Closed &&
                (category.FirstResponseMinutes != null || category.ResolutionMinutes != null)
            select new { Ticket = ticket, category.FirstResponseMinutes, category.ResolutionMinutes }).ToListAsync(ct);
        foreach (var target in supportTargets)
        {
            var ticket = target.Ticket;
            var elapsed = (now - ticket.CreatedUtc).TotalMinutes;
            var date = DateOnly.FromDateTime(ticket.CreatedUtc);
            void Check(string action, double remaining)
            {
                if (remaining <= 0) Append(ticket.Id, "support", action + "-breached", date);
                else if (settings.SupportWarningMinutes is > 0 && remaining <= settings.SupportWarningMinutes.Value)
                    Append(ticket.Id, "support", action + "-due-soon", date);
            }
            if (ticket.FirstResponseUtc == null && target.FirstResponseMinutes is int response)
                Check("support.first-response", response - elapsed);
            if (target.ResolutionMinutes is int resolution)
            {
                var waiting = ticket.WaitingSeconds / 60d +
                    (ticket.WaitingSinceUtc is DateTime since ? Math.Max(0, (now - since).TotalMinutes) : 0);
                Check("support.resolution", resolution - elapsed + waiting);
            }
        }
        if (candidates.Count == 0) return;
        var ids = candidates.Select(x => x.Id).ToArray();
        await using var transaction = await identity.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var existing = (await identity.Set<PlatformScheduledNotice>().Where(x => ids.Contains(x.Id))
            .Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        identity.AddRange(candidates.Where(x => existing.Add(x.Id)));
        await identity.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task Deliver(PlatformProfile profile, string language, PlatformNotice notice, PlatformNotificationOptions settings,
        CancellationToken ct)
    {
        var now = clock.UtcNow;
        var query = identity.Set<PlatformMailDelivery>().Where(x => x.UserId == profile.Id && x.EventId == notice.Id);
        var lease = Guid.NewGuid();
        var max = Math.Clamp(settings.MaxAttempts, 1, 12);
        await using (var transaction = await identity.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct))
        {
            if (!await query.AnyAsync(ct))
            {
                identity.Add(new PlatformMailDelivery { UserId = profile.Id, EventId = notice.Id, NextAttemptUtc = now });
                await identity.SaveChangesAsync(ct);
            }
            var claimed = await query.Where(x => x.AcceptedUtc == null && x.FailedUtc == null && x.NextAttemptUtc <= now && x.Attempts < max)
                .ExecuteUpdateAsync(change => change.SetProperty(x => x.Lease, lease)
                    .SetProperty(x => x.Attempts, x => x.Attempts + 1)
                    .SetProperty(x => x.NextAttemptUtc, now.AddMinutes(2)), ct);
            await query.Where(x => x.AcceptedUtc == null && x.FailedUtc == null && x.NextAttemptUtc <= now && x.Attempts >= max)
                .ExecuteUpdateAsync(change => change.SetProperty(x => x.FailedUtc, now), ct);
            await transaction.CommitAsync(ct);
            if (claimed == 0) return;
        }
        var current = await identity.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == profile.Id && x.IsActive && x.EmailConfirmed, ct);
        if (current == null || await team.Profile(current, ct) is not { } resolved ||
            !resolved.Permissions.Contains(PlatformAccess.ReadNotifications) ||
            !await identity.Set<PlatformNotificationPreference>().AnyAsync(x => x.UserId == profile.Id && x.Email, ct) ||
            !(await notifications.Feed(resolved, ct)).Events.Any(x => x.Id == notice.Id))
        {
            await query.Where(x => x.Lease == lease).ExecuteUpdateAsync(change => change.SetProperty(x => x.FailedUtc, clock.UtcNow), ct);
            return;
        }
        var accepted = false;
        try
        {
            var arabic = language == "ar";
            var support = notice.Category == "support";
            using var message = new MailMessage(settings.FromAddress!, current.Email!)
            {
                Subject = support ? (arabic ? "تحديث على تذكرة دعم" : "Support ticket update") :
                    (arabic ? "تنبيه من إدارة المنصة" : "Platform administration notification"),
                Body = (support ? (arabic ? "راجع تذاكر الدعم في إدارة المنصة للاطلاع على التحديث." : "Open Platform Admin support to review the update.") :
                    (arabic ? "راجع مركز الإشعارات لمزيد من التفاصيل." : "Open the notification center for details.")) +
                    "\n" + (platform.Value.PublicOrigin?.TrimEnd('/') + "/admin/notifications")
            };
            message.Headers.Add("Message-ID", $"<{notice.Id:N}.{profile.Id:N}@{message.From!.Host}>");
            await Send(message, settings, ct);
            accepted = true;
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Platform mail attempt failed for event {NotificationId} ({ErrorType}).", notice.Id, error.GetType().Name);
        }
        var updated = clock.UtcNow;
        var next = updated.AddSeconds(Math.Clamp(settings.RetrySeconds, 15, 3600));
        await query.Where(x => x.Lease == lease).ExecuteUpdateAsync(change => change
            .SetProperty(x => x.Lease, (Guid?)null)
            .SetProperty(x => x.AcceptedUtc, accepted ? updated : (DateTime?)null)
            .SetProperty(x => x.FailedUtc, x => !accepted && x.Attempts >= max ? updated : (DateTime?)null)
            .SetProperty(x => x.NextAttemptUtc, next), ct);
    }

    private async Task SendInvitations(PlatformNotificationOptions settings, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var max = Math.Clamp(settings.MaxAttempts, 1, 12);
        var origin = platform.Value.PublicOrigin;
        if (origin is null) return;
        var invitations = identity.Set<PlatformPasswordInvitation>();
        await invitations.Where(x => x.EncryptedMailToken != null && (x.ExpiresUtc <= now ||
                x.MailAttempts >= max && x.NextMailUtc <= now))
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.EncryptedMailToken, (byte[]?)null)
                .SetProperty(x => x.NextMailUtc, (DateTime?)null), ct);
        var candidates = await (from row in invitations
            join user in identity.Users on row.UserId equals user.Id
            where row.EncryptedMailToken != null && row.MailAttempts < max && row.NextMailUtc <= now &&
                row.ExpiresUtc > now && user.Email != null && (user.IsActive || row.EnableOnAcceptance)
            orderby row.NextMailUtc
            select new { Row = row, user.Email }).AsNoTracking().Take(40).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            var invitation = candidate.Row;
            var query = invitations.Where(x => x.UserId == invitation.UserId && x.TokenHash == invitation.TokenHash);
            var claimed = await query.Where(x => x.NextMailUtc <= now && x.MailAttempts == invitation.MailAttempts &&
                    x.EncryptedMailToken != null && x.ExpiresUtc > now)
                .ExecuteUpdateAsync(change => change.SetProperty(x => x.NextMailUtc, now.AddMinutes(2))
                    .SetProperty(x => x.MailAttempts, x => x.MailAttempts + 1), ct);
            if (claimed == 0) continue;
            var accepted = false;
            try
            {
                var token = protection.Unprotect(invitation.UserId, invitation.EncryptedMailToken!);
                var url = origin.TrimEnd('/') + "/set-password#" + Encoding.UTF8.GetString(token);
                CryptographicOperations.ZeroMemory(token);
                var ar = invitation.Language == "ar";
                using var message = new MailMessage(settings.FromAddress!, candidate.Email!)
                {
                    Subject = ar ? "إعداد كلمة مرور إدارة المنصة" : "Set your platform password",
                    Body = (ar ? "استخدم رابط الإعداد مرة واحدة قبل انتهاء صلاحيته." :
                        "Use this setup link once before it expires.") + "\n" + url
                };
                await Send(message, settings, ct);
                accepted = true;
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Platform invitation email attempt failed ({ErrorType}).", error.GetType().Name);
            }
            var retry = clock.UtcNow.AddSeconds(Math.Clamp(settings.RetrySeconds, 15, 3600));
            await query.Where(x => x.MailAttempts == invitation.MailAttempts + 1)
                .ExecuteUpdateAsync(change => change
                    .SetProperty(x => x.SmtpAcceptedUtc, accepted ? clock.UtcNow : (DateTime?)null)
                    .SetProperty(x => x.NextMailUtc, accepted ? (DateTime?)null : retry)
                    .SetProperty(x => x.EncryptedMailToken, x => accepted ? null : x.EncryptedMailToken), ct);
        }
    }

    private static async Task Send(MailMessage message, PlatformNotificationOptions settings, CancellationToken ct)
    {
        using var smtp = new SmtpClient(settings.SmtpHost!, settings.SmtpPort) { EnableSsl = settings.RequireTls };
        if (!string.IsNullOrEmpty(settings.SmtpUser)) smtp.Credentials = new NetworkCredential(settings.SmtpUser, settings.SmtpPassword);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await smtp.SendMailAsync(message, timeout.Token);
    }
}
