using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Application.Features.Locales.Common;
using RestaurantOrdering.Application.Features.Locales.DTOs;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using SettingsEntity = RestaurantOrdering.Domain.Entities.RestaurantSettings;

namespace RestaurantOrdering.Application.Features.Locales.LanguagePreparation;

public sealed record GetLanguagePreparations(Guid RestaurantId)
    : IRequest<IReadOnlyList<LanguagePreparationDto>>, IRestaurantDashboardScopedRequest;

public enum LanguagePreparationAction { Prepare = 1, Resume, Activate, Deactivate }

public sealed record ChangeLanguagePreparation(
    Guid RestaurantId, string Locale, LanguagePreparationAction Action, bool AllowFallback)
    : IRequest<LanguagePreparationDto>, IRestaurantDashboardScopedRequest, ITranslationWriteRequest;

public sealed class ChangeLanguagePreparationValidator : AbstractValidator<ChangeLanguagePreparation>
{
    public ChangeLanguagePreparationValidator()
    {
        RuleFor(request => request.RestaurantId).NotEmpty();
        RuleFor(request => request.Locale).NotEmpty().MaximumLength(20);
        RuleFor(request => request.Action).IsInEnum();
    }
}

public sealed class LanguagePreparationHandler(
    IApplicationDbContext db, ICurrentUserService user, IRestaurantPermissionService permissions,
    IDateTimeService clock, ITranslationProvider provider, TranslationPublicationPolicy policy,
    LanguagePreparationWorkerAvailability worker)
    : IRequestHandler<GetLanguagePreparations, IReadOnlyList<LanguagePreparationDto>>,
      IRequestHandler<ChangeLanguagePreparation, LanguagePreparationDto>
{
    public async Task<IReadOnlyList<LanguagePreparationDto>> Handle(GetLanguagePreparations request, CancellationToken ct)
    {
        var userId = user.UserId ?? throw new UnauthorizedAccessException("Authentication is required.");
        if (!await permissions.HasPermissionAsync(userId, request.RestaurantId, RestaurantPermission.RestaurantSettingsManageLocales, ct))
        {
            await permissions.EnsurePermissionAsync(userId, request.RestaurantId, RestaurantPermission.RestaurantSettingsView, ct);
        }

        var settings = await GetSettingsAsync(request.RestaurantId, ct);
        var locales = await db.RestaurantSupportedLocales.AsNoTracking().Include(row => row.Locale)
            .Where(row => row.RestaurantId == request.RestaurantId && row.LocaleCode != settings.DefaultLocale)
            .OrderBy(row => row.SortOrder).ThenBy(row => row.LocaleCode).ToListAsync(ct);

        var results = new List<LanguagePreparationDto>(locales.Count);
        foreach (var locale in locales)
        {
            results.Add(await DescribeAsync(locale, settings, ct));
        }
        return results;
    }

    public async Task<LanguagePreparationDto> Handle(ChangeLanguagePreparation request, CancellationToken ct)
    {
        var userId = user.UserId ?? throw new UnauthorizedAccessException("Authentication is required.");
        await permissions.EnsurePermissionAsync(userId, request.RestaurantId, RestaurantPermission.RestaurantSettingsManageLocales, ct);
        var settings = await GetSettingsAsync(request.RestaurantId, ct);
        var code = request.Locale.Trim().ToLowerInvariant();
        if (code == settings.DefaultLocale)
        {
            throw new ConflictException("The primary language cannot be prepared, activated, or disabled as a target.");
        }

        var definition = await db.LocaleDefinitions.SingleOrDefaultAsync(row => row.Code == code, ct)
            ?? throw new NotFoundException("Locale", code);
        if (!definition.IsEnabled && request.Action != LanguagePreparationAction.Deactivate)
        {
            throw new ConflictException("The locale is disabled system-wide.");
        }

        var current = await db.RestaurantSupportedLocales.Include(row => row.Locale)
            .Where(row => row.RestaurantId == request.RestaurantId).ToListAsync(ct);
        var locale = current.SingleOrDefault(row => row.LocaleCode == code);
        var now = clock.UtcNow;
        TranslationAuditEventType? audit = null;
        switch (request.Action)
        {
            case LanguagePreparationAction.Prepare:
                if (current.Count == 0)
                {
                    // Preserve the implicit bilingual configuration used by pre-configuration public menus.
                    var legacy = await db.LocaleDefinitions.Where(row =>
                        row.IsEnabled && (row.Code == settings.DefaultLocale || row.Code == "ar" || row.Code == "en"))
                        .ToListAsync(ct);
                    foreach (var entry in legacy)
                    {
                        var registration = CreateRegistration(request.RestaurantId, entry, current.Count + 1, now);
                        db.RestaurantSupportedLocales.Add(registration);
                        current.Add(registration);
                        if (entry.Code == code)
                        {
                            locale = registration;
                        }
                    }
                }
                if (locale is null)
                {
                    var order = current.Count == 0 ? 1 : current.Max(row => row.SortOrder) + 1;
                    locale = CreateRegistration(request.RestaurantId, definition, order, now);
                    locale.IsEnabled = false;
                    db.RestaurantSupportedLocales.Add(locale);
                }
                if (!locale.IsEnabled)
                {
                    LanguagePreparationLifecycle.Start(locale, now);
                    audit = TranslationAuditEventType.LocalePreparationStarted;
                }
                break;

            case LanguagePreparationAction.Resume:
                if (locale is not { IsEnabled: true, IsPubliclyActive: false, PreparationStartedAt: not null })
                {
                    throw new ConflictException("There is no preparation to resume for this language.");
                }
                locale.PreparationRetryAt = now;
                locale.PreparationNextAt = now;
                audit = TranslationAuditEventType.LocalePreparationResumed;
                break;

            case LanguagePreparationAction.Activate:
                if (locale is not { IsEnabled: true })
                {
                    throw new ConflictException("Prepare this language before activating it.");
                }
                if (locale.IsPubliclyActive)
                {
                    return await DescribeAsync(locale, settings, ct);
                }

                var readiness = await ReadAsync(locale, settings, ct);
                if (!readiness.CanActivate && !(request.AllowFallback && readiness.CanActivateWithFallback))
                {
                    throw new ConflictException("The current content does not yet satisfy language activation requirements.");
                }
                locale.IsPubliclyActive = true;
                locale.PreparationNextAt = null;
                audit = TranslationAuditEventType.LocaleEnabled;
                break;

            case LanguagePreparationAction.Deactivate:
                if (locale is null)
                {
                    throw new NotFoundException("Restaurant locale", code);
                }
                if (locale.IsEnabled)
                {
                    LanguagePreparationLifecycle.Disable(locale);
                    audit = TranslationAuditEventType.LocaleDisabled;
                }
                break;
        }

        if (audit is { } eventType)
        {
            db.TranslationAuditLogs.Add(new TranslationAuditLog
            {
                RestaurantId = request.RestaurantId, ActorUserId = userId, EntityType = TranslatableEntityType.Restaurant,
                EntityId = request.RestaurantId, EventType = eventType, LocaleCode = code, CreatedAt = now,
                PayloadJson = request.Action == LanguagePreparationAction.Activate && request.AllowFallback
                    ? "{\"fallbackAccepted\":true}" : null
            });
        }
        await db.SaveChangesAsync(ct);
        return await DescribeAsync(locale!, settings, ct);
    }

    private static RestaurantSupportedLocale CreateRegistration(Guid id, LocaleDefinition definition, int sortOrder, DateTime now) =>
        new() { RestaurantId = id, Locale = definition, LocaleCode = definition.Code, SortOrder = sortOrder, CreatedAt = now };

    private async Task<SettingsEntity> GetSettingsAsync(Guid id, CancellationToken ct) =>
        await db.RestaurantSettings.AsNoTracking().SingleOrDefaultAsync(row => row.RestaurantId == id, ct)
            ?? throw new NotFoundException("Restaurant", id);

    private bool AutomaticAvailable(SettingsEntity settings) => worker.Enabled && policy.Enabled &&
        provider.UsesGenerativeValidation && settings.TranslationMode == TranslationMode.ValidatedAutoPublish;

    private Task<LanguagePreparationRead.Readiness> ReadAsync(
        RestaurantSupportedLocale locale, SettingsEntity settings, CancellationToken ct) =>
        LanguagePreparationRead.ReadAsync(db, settings.RestaurantId, settings.DefaultLocale,
            locale.LocaleCode, locale.PreparationSizesScanned, AutomaticAvailable(settings), locale.PreparationRetryAt, ct);

    private async Task<LanguagePreparationDto> DescribeAsync(
        RestaurantSupportedLocale locale, SettingsEntity settings, CancellationToken ct)
    {
        if (!locale.IsEnabled || !locale.Locale.IsEnabled)
        {
            return new(locale.LocaleCode, "Disabled", false, false, false, false, false, false, null, null);
        }
        if (locale.IsPubliclyActive)
        {
            return new(locale.LocaleCode, "Active", true, true, true, false, false, false, null, null);
        }

        var readiness = await ReadAsync(locale, settings, ct);
        var counts = readiness.Counts;
        var state = readiness.CanActivate ? "Ready" :
            !AutomaticAvailable(settings) ? "Unavailable" :
            !locale.PreparationSizesScanned || readiness.HasUnscheduledWork || counts.Pending > 0 || counts.Running > 0
                ? "Preparing" : "Exceptions";
        if (state == "Preparing" && locale.PreparationNextAt is { } next && next < clock.UtcNow.AddMinutes(-5))
        {
            state = "Interrupted";
        }

        return new(locale.LocaleCode, state, true, false, locale.PreparationSizesScanned,
            readiness.CanActivate, readiness.CanActivateWithFallback,
            state != "Ready" && state != "Preparing",
            locale.PreparationLastAt is { } last ? DateTime.SpecifyKind(last, DateTimeKind.Utc) : null, counts);
    }
}
