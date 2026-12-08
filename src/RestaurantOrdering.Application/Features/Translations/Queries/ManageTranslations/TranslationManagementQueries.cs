using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Features.Translations.Common;
using RestaurantOrdering.Application.Features.Translations.DTOs;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Queries.ManageTranslations;

public sealed record GetTranslationManagementQuery(
    Guid RestaurantId, string? Search, TranslationAttention? Attention, int Page, int PageSize,
    TranslatableEntityType? EntityType = null, string? Locale = null)
    : IRequest<TranslationManagementResult>, IRestaurantDashboardScopedRequest;

public sealed record GetTranslationManagementJobsQuery(
    Guid RestaurantId, TranslationJobFilter? Status, int Page, int PageSize,
    TranslatableEntityType? EntityType = null, string? Locale = null)
    : IRequest<TranslationManagementJobsResult>, IRestaurantDashboardScopedRequest;

public sealed record GetTranslationManagementItemQuery(
    Guid RestaurantId, TranslatableEntityType EntityType, Guid EntityId, string Locale)
    : IRequest<TranslationManagementItem>, IRestaurantDashboardScopedRequest;

public sealed class GetTranslationManagementQueryValidator : AbstractValidator<GetTranslationManagementQuery>
{
    public GetTranslationManagementQueryValidator()
    {
        RuleFor(q => q.RestaurantId).NotEmpty();
        RuleFor(q => q.Search).MaximumLength(160);
        RuleFor(q => q.Attention).IsInEnum();
        RuleFor(q => q.EntityType).IsInEnum();
        RuleFor(q => q.Locale).MaximumLength(20);
        RuleFor(q => q.Page).InclusiveBetween(1, 1_000_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 50);
    }
}

public sealed class GetTranslationManagementJobsQueryValidator : AbstractValidator<GetTranslationManagementJobsQuery>
{
    public GetTranslationManagementJobsQueryValidator()
    {
        RuleFor(q => q.RestaurantId).NotEmpty();
        RuleFor(q => q.Status).IsInEnum();
        RuleFor(q => q.EntityType).IsInEnum();
        RuleFor(q => q.Locale).MaximumLength(20);
        RuleFor(q => q.Page).InclusiveBetween(1, 1_000_000);
        RuleFor(q => q.PageSize).InclusiveBetween(1, 50);
    }
}

public sealed class GetTranslationManagementItemQueryValidator : AbstractValidator<GetTranslationManagementItemQuery>
{
    public GetTranslationManagementItemQueryValidator()
    {
        RuleFor(q => q.RestaurantId).NotEmpty();
        RuleFor(q => q.EntityType).IsInEnum();
        RuleFor(q => q.EntityId).NotEmpty();
        RuleFor(q => q.Locale).NotEmpty().MaximumLength(20);
    }
}

public sealed class TranslationManagementQueryHandler(
    IApplicationDbContext db, ICurrentUserService currentUser, IRestaurantPermissionService permissions)
    : IRequestHandler<GetTranslationManagementQuery, TranslationManagementResult>,
      IRequestHandler<GetTranslationManagementJobsQuery, TranslationManagementJobsResult>,
      IRequestHandler<GetTranslationManagementItemQuery, TranslationManagementItem>
{
    public async Task<TranslationManagementResult> Handle(
        GetTranslationManagementQuery request, CancellationToken cancellationToken)
    {
        var userId = await EnsureViewAsync(request.RestaurantId, cancellationToken);
        var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(db, request.RestaurantId, cancellationToken);
        var search = request.Search?.Trim().ToLowerInvariant();
        var counts = await TranslationManagementRead.Rows(db, request.RestaurantId, locales.Primary, false)
            .GroupBy(row => row.Attention)
            .Select(group => new { Attention = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Attention, row => row.Count, cancellationToken);

        var hasSearch = !string.IsNullOrEmpty(search);
        var query = TranslationManagementRead.Rows(db, request.RestaurantId, locales.Primary, hasSearch, request.EntityType);
        if (!hasSearch)
        {
            query = query.Where(row => row.Attention == TranslationAttention.Review ||
                row.Attention == TranslationAttention.Failed || row.Attention == TranslationAttention.Outdated ||
                row.Attention == TranslationAttention.Missing);
        }
        else
        {
            query = query.Where(row => (row.Source.Name ?? "").ToLower().Contains(search!) ||
                    (row.Source.ParentName ?? "").ToLower().Contains(search!) ||
                    (row.Source.Description ?? "").ToLower().Contains(search!) || (row.Source.Address ?? "").ToLower().Contains(search!) ||
                    (row.Target!.Name ?? "").ToLower().Contains(search!) || (row.Target.Description ?? "").ToLower().Contains(search!) ||
                    (row.Target.Address ?? "").ToLower().Contains(search!) || (row.Target.DraftName ?? "").ToLower().Contains(search!) ||
                    (row.Target.DraftDescription ?? "").ToLower().Contains(search!) ||
                    (row.Target.DraftAddress ?? "").ToLower().Contains(search!) || row.Locale.Code.ToLower().Contains(search!) ||
                    row.Locale.DisplayName.ToLower().Contains(search!) || row.Locale.NativeName.ToLower().Contains(search!));
        }

        if (request.Attention is { } attention)
        {
            query = query.Where(row => row.Attention == attention);
        }
        if (!string.IsNullOrWhiteSpace(request.Locale))
        {
            var locale = request.Locale.Trim().ToLowerInvariant();
            query = query.Where(row => row.Locale.Code == locale);
        }

        var total = await query.CountAsync(cancellationToken);
        var page = await query.OrderByDescending(row => row.UpdatedAt).ThenBy(row => row.Source.Type)
            .ThenBy(row => row.Source.Id).ThenBy(row => row.Locale.Code)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize)
            .Select(ProjectItem)
            .ToListAsync(cancellationToken);

        var items = page.Select(row => row.ToDto(locales.Primary)).ToList();

        var access = new TranslationManagementPermissions(
            await permissions.HasPermissionAsync(userId, request.RestaurantId, RestaurantPermission.TranslationsEdit, cancellationToken),
            await permissions.HasPermissionAsync(userId, request.RestaurantId, RestaurantPermission.TranslationsApprove, cancellationToken),
            await permissions.HasPermissionAsync(userId, request.RestaurantId, RestaurantPermission.TranslationsRetry, cancellationToken));

        return new(items, total, request.Page, request.PageSize, new(
            counts.GetValueOrDefault(TranslationAttention.Ready),
            counts.GetValueOrDefault(TranslationAttention.Review) + counts.GetValueOrDefault(TranslationAttention.Missing),
            counts.GetValueOrDefault(TranslationAttention.Failed),
            counts.GetValueOrDefault(TranslationAttention.Outdated)), access);
    }

    public async Task<TranslationManagementJobsResult> Handle(
        GetTranslationManagementJobsQuery request, CancellationToken cancellationToken)
    {
        var userId = await EnsureViewAsync(request.RestaurantId, cancellationToken);
        var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(db, request.RestaurantId, cancellationToken);
        var canRetry = await permissions.HasPermissionAsync(
            userId, request.RestaurantId, RestaurantPermission.TranslationsRetry, cancellationToken);
        var allowsSizeProcessing = await db.RestaurantSettings.AnyAsync(settings => settings.RestaurantId == request.RestaurantId &&
            settings.TranslationMode != TranslationMode.ManualOnly, cancellationToken);
        var jobs = db.TranslationJobs.AsNoTracking().Where(job => job.RestaurantId == request.RestaurantId);
        if (request.EntityType is { } entityType)
        {
            jobs = jobs.Where(job => job.EntityType == entityType);
        }
        if (!string.IsNullOrWhiteSpace(request.Locale))
        {
            var locale = request.Locale.Trim().ToLowerInvariant();
            jobs = jobs.Where(job => job.TargetLocaleCode == locale);
        }
        jobs = request.Status switch
        {
            TranslationJobFilter.Processing => jobs.Where(job =>
                job.Status == TranslationJobStatus.Queued || job.Status == TranslationJobStatus.Running),
            TranslationJobFilter.Completed => jobs.Where(job =>
                job.Status == TranslationJobStatus.Succeeded || job.Status == TranslationJobStatus.Skipped),
            TranslationJobFilter.Failed => jobs.Where(job => job.Status == TranslationJobStatus.Failed),
            _ => jobs
        };

        var total = await jobs.CountAsync(cancellationToken);
        var page = jobs.OrderByDescending(job => job.CreatedAt).ThenByDescending(job => job.Id)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize);
        var sources = TranslationManagementRead.Sources(db, request.RestaurantId, locales.Primary, request.EntityType);
        var rows = await (from job in page
            join source in sources on new { job.EntityType, job.EntityId }
                equals new { EntityType = source.Type, EntityId = source.Id } into entities
            from source in entities.DefaultIfEmpty()
            orderby job.CreatedAt descending, job.Id descending
            select new
            {
                job.Id, job.EntityId, job.EntityType, source.Name, source.ParentName, source.SourceLocale,
                CurrentVersion = (int?)source.Version,
                job.SourceVersion, job.SourceLocaleCode, job.TargetLocaleCode, job.Status,
                job.CreatedAt, job.ClaimedAt, job.CompletedAt, job.NextAttemptAt, job.AttemptCount, job.LastError
            }).ToListAsync(cancellationToken);

        var items = rows.Select(row => new TranslationManagementJob(
            row.Id, row.EntityId, row.EntityType.ToString(), row.Name, row.SourceLocaleCode, row.TargetLocaleCode,
            row.Status.ToString(), DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
            AsUtc(row.ClaimedAt), AsUtc(row.CompletedAt), AsUtc(row.NextAttemptAt), row.AttemptCount,
            TranslationReviewMappings.GetSafeReasonCode(row.LastError, row.Status == TranslationJobStatus.Failed),
            canRetry && row.Status == TranslationJobStatus.Failed && row.CurrentVersion == row.SourceVersion &&
            row.TargetLocaleCode != locales.Primary && locales.Enabled.Contains(row.TargetLocaleCode) &&
            (row.EntityType != TranslatableEntityType.MenuItemSize ||
                allowsSizeProcessing && row.SourceLocale == row.SourceLocaleCode && row.TargetLocaleCode != row.SourceLocale),
            row.ParentName)).ToList();

        return new(items, total, request.Page, request.PageSize);
    }

    public async Task<TranslationManagementItem> Handle(
        GetTranslationManagementItemQuery request, CancellationToken cancellationToken)
    {
        await EnsureViewAsync(request.RestaurantId, cancellationToken);
        var locales = await TranslationReviewLoader.LoadAvailableLocalesAsync(db, request.RestaurantId, cancellationToken);
        var item = await TranslationManagementRead.Rows(db, request.RestaurantId, locales.Primary, true, request.EntityType)
            .Where(row => row.Source.Type == request.EntityType && row.Source.Id == request.EntityId &&
                row.Locale.Code == request.Locale)
            .Select(ProjectItem).SingleOrDefaultAsync(cancellationToken);
        return item?.ToDto(locales.Primary) ?? throw new NotFoundException("Translation target", request.EntityId);
    }

    private static readonly System.Linq.Expressions.Expression<Func<TranslationManagementRead.ManagementRow, ProjectedItem>>
        ProjectItem = row => new ProjectedItem(
            row.TranslationId, row.Source.Id, row.Source.Type, row.Source.Name, row.Source.Description,
            row.Source.Address, row.Source.Version, row.Locale.Code, row.Target!.DraftName ?? row.Target.Name,
            row.Attention, row.Publication, row.Reason, row.UpdatedAt, row.Source.SourceLocale, row.Source.ParentName);

    private sealed record ProjectedItem(
        Guid? TranslationId, Guid EntityId, TranslatableEntityType Type, string? Name, string? Description,
        string? Address, int Version, string Locale, string? TranslatedName, TranslationAttention Attention,
        string Publication, string? Reason, DateTime UpdatedAt, string? SourceLocale, string? ParentName)
    {
        public TranslationManagementItem ToDto(string primary) => new(
            TranslationId, EntityId, Type.ToString(), SourceLocale ?? primary, Locale, Name, Description, Address, Version,
            TranslatedName, Attention.ToString(), Publication,
            TranslationReviewMappings.GetSafeReasonCode(Reason, Attention == TranslationAttention.Failed),
            DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc), ParentName);
    }

    private async Task<Guid> EnsureViewAsync(Guid restaurantId, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedAccessException("Authentication is required.");
        await permissions.EnsurePermissionAsync(userId, restaurantId, RestaurantPermission.TranslationsView, cancellationToken);
        return userId;
    }

    private static DateTime? AsUtc(DateTime? date) =>
        date is { } value ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : null;
}
