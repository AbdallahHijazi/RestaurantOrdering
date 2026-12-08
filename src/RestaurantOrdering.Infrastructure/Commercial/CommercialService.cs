using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Application.Common.Interfaces;
using RestaurantOrdering.Application.Common.Security;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Domain.Enums;
using RestaurantOrdering.Infrastructure.Identity;
using RestaurantOrdering.Infrastructure.Persistence;

namespace RestaurantOrdering.Infrastructure.Commercial;

public sealed partial class CommercialService(ApplicationDbContext db, UserManager<ApplicationUser> users,
    IPublishedTranslationWriter catalog, IDateTimeService clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.UtcNow);

    public async Task<object> ListAsync(string kind, string? search, bool? active, int page, CancellationToken ct)
    {
        search = (search ?? "").Trim();
        return kind switch
        {
            "customers" => await PageAsync(db.Set<CommercialCustomer>().AsNoTracking()
                .Where(x => (active == null || x.Active == active) && (x.Name.Contains(search) || x.Email.Contains(search)))
                .OrderBy(x => x.Name).ThenBy(x => x.Id), page, ct),
            "plans" => await PageAsync(db.Set<CommercialPlan>().AsNoTracking()
                .Where(x => (active == null || x.Available == active) && x.Name.Contains(search))
                .OrderBy(x => x.Name).ThenBy(x => x.Id), page, ct),
            "restaurants" => await PageAsync(RestaurantRows()
                .Where(x => (active == null || x.Active == active) &&
                    (x.NameAr.Contains(search) || (x.NameEn != null && x.NameEn.Contains(search)) || x.Slug.Contains(search)))
                .OrderBy(x => x.Slug).ThenBy(x => x.Id), page, ct),
            "subscriptions" => await PageAsync(db.Set<CommercialSubscription>().AsNoTracking()
                .Where(x => ((x.State == SubscriptionState.Active || x.State == SubscriptionState.Trial)
                        && x.StartsOn <= Today && x.EndsBefore > Today) == (active ?? true) || active == null)
                .Where(x => x.PlanName.Contains(search) || db.Restaurants.Any(r => r.Id == x.RestaurantId && r.Slug.Contains(search)))
                .OrderByDescending(x => x.StartsOn).ThenBy(x => x.Id), page, ct),
            _ => throw new NotFoundException("Commercial section", kind)
        };
    }

    public async Task<object> CustomerDetailsAsync(Guid id, CancellationToken ct)
    {
        var customer = await FindAsync<CommercialCustomer>(id, ct);
        return new
        {
            Customer = customer,
            Restaurants = await RestaurantRows().Where(x => x.CustomerId == id).OrderBy(x => x.Slug).ToListAsync(ct),
            Subscriptions = await SubscriptionSummaries().Where(x => x.CustomerId == id).ToListAsync(ct)
        };
    }

    public async Task<object> RestaurantDetailsAsync(Guid id, CancellationToken ct)
    {
        var restaurant = await RestaurantRows().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Restaurant", id);
        return new
        {
            Restaurant = restaurant,
            Subscription = await SubscriptionSummaries().SingleOrDefaultAsync(x => x.RestaurantId == id, ct)
        };
    }

    public async Task<object> SubscriptionDetailsAsync(Guid id, bool showPayments, CancellationToken ct)
    {
        var subscription = await FindAsync<CommercialSubscription>(id, ct);
        return new
        {
            Subscription = subscription,
            EffectiveState = DisplayState(subscription, Today),
            History = await db.Set<CommercialAudit>().AsNoTracking().Where(x => x.SubjectId == id)
                .OrderByDescending(x => x.OccurredUtc).ThenByDescending(x => x.Id).ToListAsync(ct),
            Payments = showPayments ? await db.Set<CommercialPayment>().AsNoTracking().Where(x => x.SubscriptionId == id)
                .OrderByDescending(x => x.PaidOn)
                .Select(x => new { x.Id, x.SubscriptionId, x.Reference, x.Amount, x.Currency, x.PaidOn, x.ActorId })
                .ToListAsync(ct) : null
        };
    }

    public Task<CommercialCustomer> SaveCustomerAsync(Guid? id, CustomerInput input, Guid actor, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var row = id.HasValue ? await FindAsync<CommercialCustomer>(id.Value, ct) : Add(new CommercialCustomer());
            CheckVersion(row, id, input.Version);
            row.Name = Required(input.Name);
            row.Email = Email(input.Email);
            row.Phone = input.Phone?.Trim();
            row.Active = input.Active;
            Audit(row.Id, id is null ? "customer.created" : "customer.updated", actor, new { row.Active });
            return row;
        }, ct);

    public Task<CommercialPlan> SavePlanAsync(Guid? id, PlanInput input, Guid actor, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            if (!Enum.IsDefined(input.Cycle) || input.MonthlyAiOperations < 0)
                throw new ConflictException("Supply a valid billing cycle and AI limit.");
            if (input.Price is decimal price) ValidateAmount(price);
            var row = id.HasValue ? await FindAsync<CommercialPlan>(id.Value, ct) : Add(new CommercialPlan());
            CheckVersion(row, id, input.Version);
            row.Name = Required(input.Name);
            row.DescriptionAr = input.DescriptionAr?.Trim() ?? "";
            row.DescriptionEn = input.DescriptionEn?.Trim() ?? "";
            row.Price = input.Price;
            row.Currency = Currency(input.Currency);
            row.Cycle = input.Cycle;
            row.Available = input.Available;
            row.OnlineOrders = input.OnlineOrders;
            row.AiTranslation = input.AiTranslation;
            row.MonthlyAiOperations = input.AiTranslation ? input.MonthlyAiOperations : null;
            Audit(row.Id, id is null ? "plan.created" : "plan.updated", actor,
                new { row.Price, row.Currency, row.Cycle, row.Available, row.OnlineOrders, row.AiTranslation, row.MonthlyAiOperations });
            return row;
        }, ct);

    public Task<Guid> SaveRestaurantAsync(Guid? id, RestaurantInput input, Guid actor, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var customer = await FindAsync<CommercialCustomer>(input.CustomerId, ct);
            if (!customer.Active && id is null) throw new ConflictException("The customer is inactive.");
            var slug = (input.Slug ?? "").Trim().ToLowerInvariant();
            if (!Regex.IsMatch(slug, "^[a-z0-9]+(?:-[a-z0-9]+)*$"))
                throw new ConflictException("Use a slug with letters, digits, and single hyphens.");

            CommercialRestaurant link;
            Restaurant restaurant;
            if (id.HasValue)
            {
                restaurant = await FindAsync<Restaurant>(id.Value, ct);
                var existing = await db.Set<CommercialRestaurant>().SingleOrDefaultAsync(x => x.RestaurantId == id, ct);
                if (existing is null)
                {
                    if (!input.EnrollLegacy) throw new ConflictException("Explicit enrollment is required for an existing restaurant.");
                    link = Add(new CommercialRestaurant { RestaurantId = restaurant.Id, CustomerId = customer.Id });
                }
                else
                {
                    link = existing;
                    CheckVersion(link, link.Id, input.Version);
                    if (link.CustomerId != customer.Id && await db.Set<CommercialSubscription>().AnyAsync(x => x.RestaurantId == id, ct))
                        throw new ConflictException("A subscribed restaurant cannot be transferred by editing its profile.");
                }
            }
            else
            {
                var email = Email(input.OwnerEmail);
                var owner = new ApplicationUser
                {
                    Id = Guid.NewGuid(), UserName = email, Email = email, FullName = Required(input.OwnerName),
                    LockoutEnabled = true, CreatedAt = clock.UtcNow
                };
                EnsureIdentity(await users.CreateAsync(owner));
                restaurant = Add(new Restaurant { OwnerId = owner.Id, CreatedAt = clock.UtcNow, IsActive = true });
                link = Add(new CommercialRestaurant { RestaurantId = restaurant.Id, CustomerId = customer.Id });
                db.RestaurantSettings.Add(new RestaurantSettings
                {
                    RestaurantId = restaurant.Id, CreatedAt = clock.UtcNow, TranslationMode = TranslationMode.ManualOnly
                });
            }

            var namesChanged = restaurant.NameAr != input.NameAr?.Trim() || restaurant.NameEn != input.NameEn?.Trim();
            restaurant.Slug = slug;
            restaurant.NameAr = Required(input.NameAr);
            restaurant.NameEn = input.NameEn?.Trim();
            restaurant.PhoneNumber = Required(input.Phone);
            if (id is null)
            {
                await catalog.InitializeRegistrationCatalogAsync(restaurant, ct);
                await db.SaveChangesAsync(ct);
                var owner = await users.FindByIdAsync(restaurant.OwnerId.ToString()) ?? throw new InvalidOperationException();
                owner.RestaurantId = restaurant.Id;
                EnsureIdentity(await users.UpdateAsync(owner));
                EnsureIdentity(await users.AddToRoleAsync(owner, ApplicationRoles.RestaurantOwner));
            }


            if (id.HasValue && namesChanged)
            {
                await catalog.EnsureLegacyBilingualWriteSupportedAsync(restaurant.Id, ct);
                restaurant.ContentVersion++;
                await catalog.UpsertRestaurantPublishedTranslationsAsync(restaurant, isManualEdit: true, ct);
            }
            link.CustomerId = customer.Id;
            link.Enabled = input.Enabled;
            restaurant.IsActive = input.Enabled;
            restaurant.UpdatedAt = clock.UtcNow;
            Audit(restaurant.Id, id is null ? "restaurant.created" : "restaurant.updated", actor,
                new { link.CustomerId, link.Enabled, restaurant.OwnerId });
            return restaurant.Id;
        }, ct);

    public Task<CommercialSubscription> CreateSubscriptionAsync(SubscriptionInput input, Guid actor, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var link = await db.Set<CommercialRestaurant>().SingleOrDefaultAsync(x => x.RestaurantId == input.RestaurantId, ct)
                ?? throw new NotFoundException("Managed restaurant", input.RestaurantId);
            var customer = await FindAsync<CommercialCustomer>(link.CustomerId, ct);
            if (link.CustomerId != input.CustomerId || !customer.Active)
                throw new ConflictException("Select the restaurant's active commercial customer.");
            var row = Add(new CommercialSubscription { RestaurantId = link.RestaurantId, CustomerId = link.CustomerId });
            await ApplyPlanAsync(row, input.PlanId, input.CustomPrice, ct);
            SetTerm(row, input.StartsOn, input.EndsBefore);
            if (input.Trial && input.EndsBefore <= Today)
                throw new ConflictException("A trial cannot start with an expired term.");
            row.State = input.Trial ? SubscriptionState.Trial : SubscriptionState.Draft;
            if (!input.Trial)
                await InvoiceSubscriptionTermAsync(row, actor, ct);
            AuditSubscription(row, input.Trial ? "subscription.trial" : "subscription.created", actor);
            return row;
        }, ct);

    public Task<CommercialSubscription> ChangeSubscriptionAsync(Guid id, SubscriptionChange input, Guid actor, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var row = await FindAsync<CommercialSubscription>(id, ct);
            CheckVersion(row, id, input.Version);
            var customer = await FindAsync<CommercialCustomer>(row.CustomerId, ct);
            switch (input.Action)
            {
                case "activate" when customer.Active && (row.State is SubscriptionState.Draft or SubscriptionState.Trial or SubscriptionState.Suspended)
                    && row.EndsBefore > Today:
                    row.State = SubscriptionState.Active;
                    break;
                case "renew" when customer.Active && row.State != SubscriptionState.Draft:
                    if (input.EndsBefore is not DateOnly newEnd || newEnd <= row.EndsBefore || newEnd <= Today)
                        throw new ConflictException("A renewal must extend the current term.");
                    // Extend a running term and keep the purchased snapshot. Restart an expired term today.
                    if (row.EndsBefore <= Today) row.StartsOn = Today;
                    row.EndsBefore = newEnd;
                    row.State = SubscriptionState.Active;
                    await InvoiceSubscriptionTermAsync(row, actor, ct);
                    break;
                case "change-plan" when customer.Active && row.State is not SubscriptionState.Cancelled && input.PlanId.HasValue:
                    await ApplyPlanAsync(row, input.PlanId.Value, input.CustomPrice, ct);
                    break;
                case "suspend" when row.State is SubscriptionState.Active or SubscriptionState.Trial:
                    row.State = SubscriptionState.Suspended;
                    break;
                case "cancel" when row.State != SubscriptionState.Cancelled:
                    row.State = SubscriptionState.Cancelled;
                    break;
                default:
                    throw new ConflictException("This transition is unavailable for the current subscription.");
            }
            if (row.Covers(Today) && row.AiTranslation && input.Action is "activate" or "renew" or "change-plan")
            {
                await db.TranslationJobs.Where(x => x.RestaurantId == row.RestaurantId && x.Status == TranslationJobStatus.Queued &&
                        x.BudgetDeferred && x.NextAttemptAt > clock.UtcNow)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.NextAttemptAt, clock.UtcNow), ct);
            }
            AuditSubscription(row, "subscription." + input.Action, actor);
            return row;
        }, ct);

    public Task<CommercialPayment> RecordPaymentAsync(Guid id, PaymentInput input, Guid actor, CancellationToken ct) =>
        WriteAsync(() => AddPaymentAsync(id, input, actor, ct), ct);

    private async Task<CommercialPayment> AddPaymentAsync(Guid id, PaymentInput input, Guid actor, CancellationToken ct)
    {
        var row = await FindAsync<CommercialSubscription>(id, ct);
        var reference = Required(input.Reference).ToUpperInvariant();
        var currency = Currency(input.Currency);
        var method = string.IsNullOrWhiteSpace(input.Method) ? null : input.Method.Trim().ToLowerInvariant();
        var note = string.IsNullOrWhiteSpace(input.InternalNote) ? null : input.InternalNote.Trim();
        ValidateFinancialAmount(input.Amount, currency);
        if (reference.Length > 150 || method?.Length > 40 || note?.Length > 300)
            throw new ConflictException("The payment details exceed their allowed length.");
        if (ContainsCardNumber(reference) || ContainsCardNumber(note))
            throw new ConflictException("Do not include card numbers in payment details.");
        if (currency != row.Currency || input.PaidOn == default || input.PaidOn > Today)
            throw new ConflictException("Use the contracted currency and a payment date no later than today.");
        var existing = await db.Set<CommercialPayment>().SingleOrDefaultAsync(x => x.SubscriptionId == id && x.Reference == reference, ct);
        if (existing is not null)
        {
            if (existing.Amount != input.Amount || existing.Currency != currency || existing.PaidOn != input.PaidOn ||
                existing.Method != method || existing.InternalNote != note)
                throw new ConflictException("The payment reference is already used with different details.");
            return existing;
        }
        var references = from receipt in db.Set<CommercialPayment>()
                         join subscription in db.Set<CommercialSubscription>() on receipt.SubscriptionId equals subscription.Id
                         where subscription.CustomerId == row.CustomerId && receipt.Reference == reference && receipt.Currency == currency
                         select receipt.Id;
        if (await references.AnyAsync(ct))
            throw new ConflictException("The payment reference is already used for this customer and currency.");
        var payment = Add(new CommercialPayment { SubscriptionId = id, Amount = input.Amount,
            Currency = currency, Reference = reference, PaidOn = input.PaidOn, ActorId = actor, Method = method,
            InternalNote = note });
        var snapshot = new { PaymentId = payment.Id, payment.Amount, payment.Currency, payment.PaidOn };
        Audit(id, "payment.recorded", actor, snapshot);
        FinancialAudit(payment.Id, "payment.recorded", actor, snapshot);
        return payment;
    }

    public Task<object> IssueOwnerAccessAsync(Guid restaurantId, Guid actor, CancellationToken ct) =>
        WriteAsync<object>(async () =>
        {
            var restaurant = await FindAsync<Restaurant>(restaurantId, ct);
            if (!await db.Set<CommercialRestaurant>().AnyAsync(x => x.RestaurantId == restaurantId, ct))
                throw new NotFoundException("Managed restaurant", restaurantId);
            var user = await users.FindByIdAsync(restaurant.OwnerId.ToString());
            if (user is not { IsActive: true, IsDeleted: false } || user.RestaurantId != restaurantId ||
                !await users.IsInRoleAsync(user, ApplicationRoles.RestaurantOwner))
                throw new ConflictException("No eligible restaurant owner is linked.");
            EnsureIdentity(await users.UpdateSecurityStampAsync(user));
            var code = await users.GeneratePasswordResetTokenAsync(user);
            Audit(restaurantId, "owner.access-issued", actor, new { OwnerId = user.Id });
            return new { UserId = user.Id, user.Email, Code = code };
        }, ct);

    public Task<bool> CompleteOwnerAccessAsync(Guid userId, string code, string password, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var user = await users.FindByIdAsync(userId.ToString());
            if (user is not { IsActive: true, IsDeleted: false, RestaurantId: Guid restaurantId } ||
                !await db.Set<CommercialRestaurant>().AnyAsync(x => x.RestaurantId == restaurantId, ct) ||
                !await db.Restaurants.AnyAsync(x => x.Id == restaurantId && x.OwnerId == userId, ct) ||
                !await users.IsInRoleAsync(user, ApplicationRoles.RestaurantOwner))
                return false;
            var result = await users.ResetPasswordAsync(user, code, password);
            if (!result.Succeeded) return false;
            Audit(restaurantId, "owner.access-redeemed", userId, new { OwnerId = userId });
            return true;
        }, ct);

    public async Task<object> DashboardAsync(bool showRevenue, CancellationToken ct, bool showLedger = false)
    {
        var today = Today;
        var soon = today.AddDays(30);
        var eligible = from subscription in db.Set<CommercialSubscription>().AsNoTracking()
            join restaurant in db.Set<CommercialRestaurant>() on subscription.RestaurantId equals restaurant.RestaurantId
            where restaurant.Enabled && restaurant.Customer.Active && restaurant.Restaurant.IsActive
            select subscription;
        var active = eligible.Where(x => x.State == SubscriptionState.Active && x.StartsOn <= today && x.EndsBefore > today);
        var trials = eligible.Where(x => x.State == SubscriptionState.Trial && x.StartsOn <= today && x.EndsBefore > today);
        return new
        {
            Restaurants = await db.Restaurants.CountAsync(ct),
            ActiveRestaurants = await RestaurantRows().CountAsync(x => x.Active, ct),
            Customers = await db.Set<CommercialCustomer>().CountAsync(ct),
            ActiveSubscriptions = await active.CountAsync(ct),
            TrialSubscriptions = await trials.CountAsync(ct),
            ExpiringSubscriptions = await active.Concat(trials).CountAsync(x => x.EndsBefore <= soon, ct),
            ExpiredSubscriptions = await db.Set<CommercialSubscription>()
                .CountAsync(x => x.State != SubscriptionState.Cancelled && x.EndsBefore <= today, ct),
            Plans = await active.Concat(trials).GroupBy(x => new { x.PlanId, x.PlanName })
                .Select(x => new { Id = x.Key.PlanId, Name = x.Key.PlanName, Count = x.Count() }).OrderBy(x => x.Name).ToListAsync(ct),
            Collected = showRevenue ? await db.Set<CommercialPayment>().GroupBy(x => x.Currency)
                .Select(x => new { Currency = x.Key, Amount = x.Sum(p => p.Amount) }).OrderBy(x => x.Currency).ToListAsync(ct) : null,
            FinancialTotals = showLedger ? await FinancialTotalsAsync(null, ct) : null,
            Arr = showLedger ? await active.GroupBy(x => x.Currency)
                .Select(x => new { Currency = x.Key, Amount = x.Sum(p => p.Cycle == BillingCycle.Annual ? p.Price : p.Price * 12m) })
                .OrderBy(x => x.Currency).ToListAsync(ct) : null,
            Mrr = showRevenue ? await active.GroupBy(x => x.Currency)
                .Select(x => new { Currency = x.Key,
                    Amount = x.Sum(p => p.Cycle == BillingCycle.Annual ? p.Price / 12m : p.Price) })
                .OrderBy(x => x.Currency).ToListAsync(ct) : null
        };
    }

    private IQueryable<SubscriptionSummary> SubscriptionSummaries() => db.Set<CommercialSubscription>().AsNoTracking()
        .Select(x => new SubscriptionSummary
        {
            Id = x.Id, CustomerId = x.CustomerId, RestaurantId = x.RestaurantId, PlanName = x.PlanName,
            StartsOn = x.StartsOn, EndsBefore = x.EndsBefore, State = x.State
        });

    private IQueryable<RestaurantRow> RestaurantRows() =>
        from restaurant in db.Restaurants.AsNoTracking()
        join entry in db.Set<CommercialRestaurant>().AsNoTracking() on restaurant.Id equals entry.RestaurantId into entries
        from entry in entries.DefaultIfEmpty()
        select new RestaurantRow
        {
            Id = restaurant.Id, OwnerId = restaurant.OwnerId, Slug = restaurant.Slug, NameAr = restaurant.NameAr,
            NameEn = restaurant.NameEn, Phone = restaurant.PhoneNumber,
            Active = restaurant.IsActive && (entry == null || entry.Enabled && entry.Customer.Active),
            CustomerId = entry == null ? null : entry.CustomerId, Version = entry == null ? null : entry.Version,
            Enabled = entry == null || entry.Enabled
        };

    private async Task ApplyPlanAsync(CommercialSubscription row, Guid planId, decimal? customPrice, CancellationToken ct)
    {
        var plan = await FindAsync<CommercialPlan>(planId, ct);
        if (!plan.Available) throw new ConflictException("The selected plan is unavailable.");
        if (plan.Price.HasValue && customPrice.HasValue)
            throw new ConflictException("A catalog plan uses its published price.");
        var price = plan.Price ?? customPrice ?? throw new ConflictException("A contracted price is required for this plan.");
        ValidateAmount(price);
        row.PlanId = plan.Id;
        row.PlanName = plan.Name;
        row.Price = price;
        row.Currency = plan.Currency;
        row.Cycle = plan.Cycle;
        row.OnlineOrders = plan.OnlineOrders;
        row.AiTranslation = plan.AiTranslation;
        row.MonthlyAiOperations = plan.MonthlyAiOperations;
    }

    private static string DisplayState(CommercialSubscription row, DateOnly today) =>
        row.State != SubscriptionState.Cancelled && row.EndsBefore <= today ? "Expired" :
        row.StartsOn > today && row.State is SubscriptionState.Active or SubscriptionState.Trial ? "Scheduled" : row.State.ToString();

    private static void SetTerm(CommercialSubscription row, DateOnly start, DateOnly end)
    {
        if (start == default || start >= end)
            throw new ConflictException("The end date must follow the start date.");
        row.StartsOn = start;
        row.EndsBefore = end;
    }

    private async Task<T> WriteAsync<T>(Func<Task<T>> run, CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var result = await run();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The record changed. Reload it and retry.");
        }
        catch (Exception ex) when (ex.GetBaseException() is SqlException { Number: 1205 or 2601 or 2627 })
        {
            throw new ConflictException("A conflicting change was detected. Reload it and retry.");
        }
    }

    private void AuditSubscription(CommercialSubscription row, string action, Guid actor) =>
        Audit(row.Id, action, actor, row);

    private void Audit(Guid id, string action, Guid actor, object snapshot) =>
        db.Add(new CommercialAudit { SubjectId = id, ActorId = actor, Action = action,
            OccurredUtc = clock.UtcNow, Snapshot = JsonSerializer.Serialize(snapshot) });

    private T Add<T>(T value) where T : class { db.Add(value); return value; }

    private async Task<T> FindAsync<T>(Guid id, CancellationToken ct) where T : class =>
        await db.Set<T>().FindAsync([id], ct) ?? throw new NotFoundException(typeof(T).Name, id);

    private static async Task<object> PageAsync<T>(IQueryable<T> query, int page, CancellationToken ct)
    {
        const int size = 25;
        page = Math.Clamp(page, 1, 100000);
        var total = await query.CountAsync(ct);
        return new { Page = page, TotalCount = total, PageSize = size, Items = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct) };
    }

    private static void CheckVersion(CommercialRecord row, Guid? id, Guid? expected)
    {
        if (id.HasValue && row.Version != expected)
            throw new ConflictException("The record changed. Reload it and retry.");
        row.Version = Guid.NewGuid();
    }

    private static string Required(string? value) => !string.IsNullOrWhiteSpace(value)
        ? value.Trim() : throw new ConflictException("A required field is blank.");

    private static string Email(string? value)
    {
        var email = Required(value).ToLowerInvariant();
        return new EmailAddressAttribute().IsValid(email) ? email : throw new ConflictException("Supply a valid email.");
    }

    private static string Currency(string? value)
    {
        var currency = Required(value).ToUpperInvariant();
        return currency is { Length: 3 } && currency.All(c => c is >= 'A' and <= 'Z')
            ? currency : throw new ConflictException("Supply a three-letter currency code.");
    }

    private static void ValidateAmount(decimal amount, bool positive = false)
    {
        if (amount < 0 || (positive && amount == 0) || amount > 999999999999999m || decimal.Round(amount, 4) != amount)
            throw new ConflictException("Supply a valid amount with at most four decimal places.");
    }

    private static void EnsureIdentity(IdentityResult result)
    {
        if (!result.Succeeded) throw new ConflictException("The owner account could not be saved. Check its email and retry.");
    }

    public sealed class SubscriptionSummary
    {
        public Guid Id { get; init; }
        public Guid CustomerId { get; init; }
        public Guid RestaurantId { get; init; }
        public string PlanName { get; init; } = "";
        public DateOnly StartsOn { get; init; }
        public DateOnly EndsBefore { get; init; }
        public SubscriptionState State { get; init; }
    }

    public sealed class RestaurantRow
    {
        public Guid Id { get; init; }
        public Guid OwnerId { get; init; }
        public string Slug { get; init; } = "";
        public string NameAr { get; init; } = "";
        public string? NameEn { get; init; }
        public string Phone { get; init; } = "";
        public bool Active { get; init; }
        public Guid? CustomerId { get; init; }
        public Guid? Version { get; init; }
        public bool Enabled { get; init; }
    }
}

public sealed record CustomerInput([Required, MaxLength(150)] string Name, [Required, EmailAddress, MaxLength(254)] string Email,
    [MaxLength(30)] string? Phone, bool Active, Guid? Version);
public sealed record PlanInput([Required, MaxLength(100)] string Name, [MaxLength(1000)] string? DescriptionAr,
    [MaxLength(1000)] string? DescriptionEn, decimal? Price, [Required, StringLength(3)] string Currency,
    BillingCycle Cycle, bool Available, bool OnlineOrders, bool AiTranslation, int? MonthlyAiOperations, Guid? Version);
public sealed record RestaurantInput(Guid CustomerId, [Required, MaxLength(150)] string Slug, [Required, MaxLength(150)] string NameAr,
    [MaxLength(150)] string? NameEn, [Required, MaxLength(20)] string Phone,
    [EmailAddress, MaxLength(254)] string? OwnerEmail, [MaxLength(150)] string? OwnerName, bool Enabled, Guid? Version, bool EnrollLegacy = false);
public sealed record SubscriptionInput(Guid RestaurantId, Guid CustomerId, Guid PlanId, decimal? CustomPrice, DateOnly StartsOn,
    DateOnly EndsBefore, bool Trial);
public sealed record SubscriptionChange([Required, MaxLength(20)] string Action, Guid Version, DateOnly? EndsBefore,
    Guid? PlanId, decimal? CustomPrice);
public sealed record PaymentInput([Required, MaxLength(150)] string Reference, decimal Amount,
    [Required, StringLength(3)] string Currency, DateOnly PaidOn, [MaxLength(40)] string? Method = null,
    [MaxLength(300)] string? InternalNote = null);

