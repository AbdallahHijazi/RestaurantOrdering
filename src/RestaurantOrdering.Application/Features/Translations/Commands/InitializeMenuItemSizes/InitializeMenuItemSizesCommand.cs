using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Application.Common.Translation;
using RestaurantOrdering.Domain.Enums;

namespace RestaurantOrdering.Application.Features.Translations.Commands.InitializeMenuItemSizes;

public sealed record InitializeMenuItemSizesCommand(Guid RestaurantId, Guid MenuItemId, Guid? AfterSizeId, int BatchSize)
    : IRequest<InitializeMenuItemSizesResult>, IRestaurantDashboardScopedRequest, ITranslationWriteRequest;

public sealed record InitializeMenuItemSizesResult(int ProcessedCount, int InitializedCount, Guid? NextAfterSizeId);

public sealed class InitializeMenuItemSizesValidator : AbstractValidator<InitializeMenuItemSizesCommand>
{
    public InitializeMenuItemSizesValidator()
    {
        RuleFor(request => request.RestaurantId).NotEmpty();
        RuleFor(request => request.MenuItemId).NotEmpty();
        RuleFor(request => request.BatchSize).InclusiveBetween(1, 20);
    }
}

public sealed class InitializeMenuItemSizesHandler(
    IApplicationDbContext db, ICurrentUserService user, IRestaurantPermissionService permissions,
    IDateTimeService clock, ITranslationJobEnqueuer enqueuer)
    : IRequestHandler<InitializeMenuItemSizesCommand, InitializeMenuItemSizesResult>
{
    public async Task<InitializeMenuItemSizesResult> Handle(InitializeMenuItemSizesCommand request, CancellationToken cancellationToken)
    {
        var userId = user.UserId ?? throw new UnauthorizedAccessException("Authentication is required.");
        await permissions.EnsurePermissionAsync(userId, request.RestaurantId, RestaurantPermission.TranslationsRetry, cancellationToken);
        var item = await db.MenuItems.AsNoTracking().SingleOrDefaultAsync(row =>
            row.RestaurantId == request.RestaurantId && row.Id == request.MenuItemId && !row.IsDeleted, cancellationToken)
            ?? throw new NotFoundException("MenuItem", request.MenuItemId);
        if (!item.UsesSizes || item.Sizes is not { Count: > 0 } sizes)
        {
            return new(0, 0, null);
        }

        var batch = sizes.Where(size => size.Id is { } id &&
                (!request.AfterSizeId.HasValue || id.CompareTo(request.AfterSizeId.Value) > 0))
            .OrderBy(size => size.Id).Take(request.BatchSize + 1).ToArray();
        var ids = batch.Take(request.BatchSize).Select(size => size.Id!.Value).ToArray();
        var existing = await MenuItemSizeLocalization.ForRestaurant(db, request.RestaurantId)
            .Where(row => row.MenuItemId == item.Id && ids.Contains(row.SizeId))
            .ToDictionaryAsync(row => row.SizeId, cancellationToken);
        var primary = await db.RestaurantSettings.Where(row => row.RestaurantId == request.RestaurantId)
            .Select(row => row.DefaultLocale).SingleAsync(cancellationToken);
        var initialized = 0;
        foreach (var size in batch.Take(request.BatchSize))
        {
            if (!existing.TryGetValue(size.Id!.Value, out var row))
            {
                row = MenuItemSizeLocalization.AddSource(db, item.Id, size, primary, clock.UtcNow);
                initialized++;
            }
            if (!row.IsRetired && row.SourceLocaleCode == primary)
            {
                await MenuItemSizeLocalization.EnqueueAsync(enqueuer, request.RestaurantId, row, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new(ids.Length, initialized, batch.Length > request.BatchSize ? ids[^1] : null);
    }
}
