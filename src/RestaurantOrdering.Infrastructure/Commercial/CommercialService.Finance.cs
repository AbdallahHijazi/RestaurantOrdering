using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Commercial;

public sealed record InvoiceLineInput(string Description, decimal Quantity, decimal UnitPrice,
    decimal FixedDiscount, decimal PercentDiscount, decimal TaxRate);
public sealed record InvoiceInput(Guid SubscriptionId, DateOnly DueOn, IReadOnlyList<InvoiceLineInput> Lines);
public sealed record InvoiceTransition(Guid Version, string Reason);
public sealed record OpeningCreditReview(Guid? Version, decimal? ApprovedAmount, string EvidenceReference, string Reason);
public sealed record InvoiceDocument(CommercialInvoice Invoice, decimal Paid, decimal Credited, decimal Outstanding, string Status);
public sealed record FinancialEntryInput(Guid? InvoiceId, Guid? InvoiceVersion, Guid? PaymentId,
    Guid? PaymentVersion, Guid? ReversesEntryId, decimal Amount, string Reason);
public sealed record FinancialStatementRow(Guid Id, DateOnly Day, string Kind, string Currency, decimal Amount, string Reference);
public sealed record FinancialTotals(string Currency, decimal Invoiced, decimal Collected, decimal Refunded,
    decimal Outstanding, decimal Overdue, int OverdueInvoices, decimal CustomerCredit, decimal NetReceipts);
public sealed record FinancialReportRow(string Metric, string Group, string Currency, decimal Amount);

public sealed partial class CommercialService
{
    public Task<object> InvoicesAsync(Guid? customerId, Guid? subscriptionId, string? currency, string? search, int page, CancellationToken ct) =>
        PageAsync(db.Set<CommercialInvoice>().AsNoTracking()
            .Where(x => customerId == null || x.CustomerId == customerId)
            .Where(x => subscriptionId == null || x.SubscriptionId == subscriptionId)
            .Where(x => currency == null || x.Currency == currency)
            .Where(x => search == null || x.Number.Contains(search) || x.CustomerName.Contains(search))
            .OrderByDescending(x => x.CreatedUtc).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Number, x.CustomerId, x.CustomerName, x.SubscriptionId, x.RestaurantId,
                x.Currency, x.Total, x.Lifecycle, x.DueOn, x.IssuedUtc }), page, ct);

    public Task<object> PaymentsAsync(Guid? customerId, Guid? subscriptionId, string? currency, string? search, int page, CancellationToken ct) =>
        PageAsync((from payment in db.Set<CommercialPayment>().AsNoTracking()
                   join subscription in db.Set<CommercialSubscription>() on payment.SubscriptionId equals subscription.Id
                   where (customerId == null || subscription.CustomerId == customerId)
                       && (subscriptionId == null || payment.SubscriptionId == subscriptionId)
                       && (currency == null || payment.Currency == currency)
                       && (search == null || payment.Reference.Contains(search))
                   orderby payment.PaidOn descending, payment.Id
                   select new { payment.Id, payment.SubscriptionId, subscription.CustomerId, subscription.RestaurantId,
                       payment.Reference, payment.Amount, payment.Currency, payment.PaidOn }),
            page, ct);

    public async Task<object> InvoiceAsync(Guid id, CancellationToken ct)
    {
        var (document, entries) = await ReadInvoiceAsync(id, ct);
        return new { document.Invoice, document.Paid, document.Credited, document.Outstanding, document.Status,
            Entries = entries, History = await FinanceHistory(id, ct) };
    }

    public async Task<InvoiceDocument> InvoiceDocumentAsync(Guid id, CancellationToken ct)
    {
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var (document, _) = await ReadInvoiceAsync(id, ct);
        if (document.Invoice.IssuedUtc == null)
            throw new ConflictException("Issue the invoice before downloading it.");
        await snapshot.CommitAsync(ct);
        return document;
    }

    private async Task<(InvoiceDocument Document, List<CommercialFinancialEntry> Entries)> ReadInvoiceAsync(Guid id, CancellationToken ct)
    {
        var invoice = await db.Set<CommercialInvoice>().AsNoTracking()
            .Include(x => x.Lines.OrderBy(line => line.Position)).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Invoice", id);
        var entries = await FinancialEntries().Where(x => x.InvoiceId == id).ToListAsync(ct);
        var (paid, credited) = InvoiceAmounts(entries);
        var outstanding = invoice.Lifecycle == InvoiceLifecycle.Issued ? invoice.Total - paid - credited : 0;
        var status = invoice.Lifecycle switch
        {
            InvoiceLifecycle.Draft => "draft",
            InvoiceLifecycle.Void => "void",
            _ when outstanding == 0 => "paid",
            _ when invoice.DueOn < Today => "overdue",
            _ when paid > 0 => "partiallyPaid",
            _ => "unpaid"
        };
        return (new(invoice, paid, credited, outstanding, status), entries);
    }

    public async Task<object> PaymentAsync(Guid id, CancellationToken ct)
    {
        var payment = await db.Set<CommercialPayment>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Payment", id);
        var subscription = await FindAsync<CommercialSubscription>(payment.SubscriptionId, ct);
        var entries = await FinancialEntries().Where(x => x.PaymentId == id).ToListAsync(ct);
        var (allocated, refunded) = PaymentAmounts(entries);
        var requiresReview = payment.Version == Guid.Empty;
        var openingCredit = await db.Set<CommercialOpeningCredit>().AsNoTracking().SingleOrDefaultAsync(x => x.PaymentId == id, ct);
        return new { Payment = payment, subscription.CustomerId, subscription.RestaurantId, Allocated = allocated,
            Refunded = refunded, Available = requiresReview ? (decimal?)null :
                (openingCredit?.ApprovedAmount ?? payment.Amount) - allocated - refunded,
            RequiresReview = requiresReview, OpeningCredit = openingCredit, Entries = entries,
            History = await FinanceHistory(id, ct) };
    }

    public Task<Guid> CreateInvoiceAsync(Guid requestId, InvoiceInput input, Guid actor, CancellationToken ct) =>
        FinancialWriteAsync(requestId, "invoice.created", input, actor, async () =>
        {
            var subscription = await FindAsync<CommercialSubscription>(input.SubscriptionId, ct);
            if (input.Lines is not { Count: > 0 and <= 100 } || input.DueOn < Today)
                throw new ConflictException("Provide invoice lines and a current or future due date.");
            return (await AddInvoiceAsync(subscription, input.DueOn, input.Lines, actor, issue: false, ct)).Id;
        }, ct);

    public Task<Guid> CreateFinancialPaymentAsync(Guid requestId, Guid subscriptionId, PaymentInput input, Guid actor,
        CancellationToken ct) => FinancialWriteAsync(requestId, "payment.recorded", new { subscriptionId, input }, actor,
            async () =>
            {
                ValidateFinancialAmount(input.Amount, Currency(input.Currency));
                return (await AddPaymentAsync(subscriptionId, input, actor, ct)).Id;
            }, ct);

    public Task<Guid> ReviewLegacyPaymentAsync(Guid requestId, Guid id, OpeningCreditReview input, Guid actor,
        CancellationToken ct) => FinancialWriteAsync(requestId, "payment.opening-credit-verified", new { id, input }, actor,
        async () =>
        {
            var payment = await FindAsync<CommercialPayment>(id, ct);
            if (payment.Version != Guid.Empty || input.Version != Guid.Empty)
                throw new ConflictException("Only an unreviewed historical payment can be verified.");
            if (input.ApprovedAmount is not decimal amount || amount < 0 || amount > payment.Amount)
                throw new ConflictException("The opening credit cannot exceed the historical receipt.");
            if (amount != 0) ValidateFinancialAmount(amount, payment.Currency);
            var evidence = input.EvidenceReference?.Trim();
            if (string.IsNullOrWhiteSpace(evidence) || evidence.Length > 150 || ContainsCardNumber(evidence))
                throw new ConflictException("Provide a reconciliation reference without card information.");
            var reason = FinancialReason(input.Reason);
            if (ContainsCardNumber(reason))
                throw new ConflictException("Do not include card information in the reconciliation reason.");
            Add(new CommercialOpeningCredit { PaymentId = id, ApprovedAmount = amount,
                EvidenceReference = evidence, Reason = reason, ActorId = actor, ReviewedUtc = clock.UtcNow });
            payment.Version = Guid.NewGuid();
            FinancialAudit(id, "payment.opening-credit-verified", actor,
                new { ReceiptAmount = payment.Amount, input.ApprovedAmount, payment.Currency, EvidenceReference = evidence, Reason = reason });
            return id;
        }, ct);

    public async Task<IReadOnlyList<FinancialStatementRow>> StatementAsync(Guid customerId, DateOnly from, DateOnly through,
        string? currency, CancellationToken ct)
    {
        await FindAsync<CommercialCustomer>(customerId, ct);
        if (from == default || through < from || through == DateOnly.MaxValue || through.DayNumber - from.DayNumber > 366)
            throw new ConflictException("Select a statement period of no more than 367 days.");
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = through.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var invoices = db.Set<CommercialInvoice>().AsNoTracking()
            .Where(x => x.CustomerId == customerId && (currency == null || x.Currency == currency));
        var payments = from p in db.Set<CommercialPayment>().AsNoTracking()
                       join s in db.Set<CommercialSubscription>() on p.SubscriptionId equals s.Id
                       where s.CustomerId == customerId && (currency == null || p.Currency == currency)
                       select p;
        var invoiceRows = await invoices.Where(x => x.IssuedUtc >= start && x.IssuedUtc < end)
            .Select(x => new { x.Id, x.IssuedUtc, x.Currency, x.Total, x.Number }).ToListAsync(ct);
        var voided = await (from audit in db.Set<CommercialAudit>().AsNoTracking()
                            join invoice in invoices on audit.SubjectId equals invoice.Id
                            where audit.Action == "invoice.voided" && invoice.IssuedUtc != null &&
                                audit.OccurredUtc >= start && audit.OccurredUtc < end
                            select new { audit.Id, audit.OccurredUtc, invoice.Currency, invoice.Total, invoice.Number }).ToListAsync(ct);
        var paymentRows = await payments.Where(x => x.PaidOn >= from && x.PaidOn <= through)
            .Select(x => new { x.Id, x.PaidOn, x.Currency, x.Amount, x.Reference }).ToListAsync(ct);
        var entries = await FinancialEntries().Where(x => x.OccurredUtc >= start && x.OccurredUtc < end &&
            (x.InvoiceId.HasValue && invoices.Select(i => i.Id).Contains(x.InvoiceId.Value) ||
             x.PaymentId.HasValue && payments.Select(p => p.Id).Contains(x.PaymentId.Value))).ToListAsync(ct);
        return invoiceRows.Select(x => new FinancialStatementRow(x.Id, DateOnly.FromDateTime(x.IssuedUtc!.Value),
                "invoice", x.Currency, x.Total, x.Number))
            .Concat(paymentRows.Select(x => new FinancialStatementRow(x.Id, x.PaidOn, "payment", x.Currency, x.Amount, x.Reference)))
            .Concat(voided.Select(x => new FinancialStatementRow(x.Id, DateOnly.FromDateTime(x.OccurredUtc),
                "invoiceVoid", x.Currency, x.Total, x.Number)))
            .Concat(entries.Select(x => new FinancialStatementRow(x.Id, DateOnly.FromDateTime(x.OccurredUtc),
                x.Kind.ToString(), x.Currency, x.Amount, "")))
            .OrderBy(x => x.Day).ThenBy(x => x.Id).ToArray();
    }

    public async Task<IReadOnlyList<FinancialTotals>> FinancialTotalsAsync(Guid? customerId, CancellationToken ct)
    {
        if (customerId.HasValue) await FindAsync<CommercialCustomer>(customerId.Value, ct);
        var entries = db.Set<CommercialFinancialEntry>().AsNoTracking();
        var today = Today;
        var invoiceReductions = entries.Where(e => e.InvoiceId != null).GroupBy(e => e.InvoiceId)
            .Select(g => new { InvoiceId = g.Key, Amount = g.Sum(e =>
                (decimal?)(e.Kind == FinancialEntryKind.AllocationReversal ? -e.Amount : e.Amount)) });
        var balances = from invoice in db.Set<CommercialInvoice>().AsNoTracking()
                       where invoice.Lifecycle == InvoiceLifecycle.Issued &&
                           (customerId == null || invoice.CustomerId == customerId)
                       join reduction in invoiceReductions on invoice.Id equals reduction.InvoiceId into reductions
                       from reduction in reductions.DefaultIfEmpty()
                       select new { invoice.Currency, invoice.Total, invoice.DueOn, Outstanding = invoice.Total - (reduction.Amount ?? 0) };
        var invoiceTotals = await balances.GroupBy(x => x.Currency).Select(g => new
        {
            Currency = g.Key, Invoiced = g.Sum(x => x.Total), Outstanding = g.Sum(x => x.Outstanding),
            Overdue = g.Sum(x => x.DueOn < today ? x.Outstanding : 0),
            OverdueCount = g.Count(x => x.DueOn < today && x.Outstanding > 0)
        }).ToDictionaryAsync(x => x.Currency, ct);
        var paymentMovements = entries.Where(e => e.PaymentId != null).GroupBy(e => e.PaymentId).Select(g => new
        {
            PaymentId = g.Key,
            Refunds = g.Sum(e => e.Kind == FinancialEntryKind.Refund ? (decimal?)e.Amount : 0),
            Allocated = g.Sum(e => e.Kind == FinancialEntryKind.Allocation ? (decimal?)e.Amount :
                e.Kind == FinancialEntryKind.AllocationReversal ? -e.Amount : 0)
        });
        var receipts = from payment in db.Set<CommercialPayment>().AsNoTracking()
                       join subscription in db.Set<CommercialSubscription>() on payment.SubscriptionId equals subscription.Id
                       where customerId == null || subscription.CustomerId == customerId
                       join movement in paymentMovements on payment.Id equals movement.PaymentId into movements
                       from movement in movements.DefaultIfEmpty()
                       join opening in db.Set<CommercialOpeningCredit>().AsNoTracking() on payment.Id equals opening.PaymentId into openings
                       from opening in openings.DefaultIfEmpty()
                       select new { payment.Currency, payment.Amount, Refunds = movement.Refunds ?? 0,
                           Credit = payment.Version == Guid.Empty ? 0 : ((decimal?)opening.ApprovedAmount ?? payment.Amount)
                               - (movement.Refunds ?? 0) - (movement.Allocated ?? 0) };
        var paymentTotals = await receipts.GroupBy(x => x.Currency).Select(g => new
        {
            Currency = g.Key, Collected = g.Sum(x => x.Amount), Refunded = g.Sum(x => x.Refunds), Credit = g.Sum(x => x.Credit)
        }).ToDictionaryAsync(x => x.Currency, ct);
        return invoiceTotals.Keys.Union(paymentTotals.Keys).Order(StringComparer.Ordinal).Select(currency =>
        {
            var invoice = invoiceTotals.GetValueOrDefault(currency);
            var payment = paymentTotals.GetValueOrDefault(currency);
            var collected = payment?.Collected ?? 0;
            var refunded = payment?.Refunded ?? 0;
            return new FinancialTotals(currency, invoice?.Invoiced ?? 0, collected, refunded,
                invoice?.Outstanding ?? 0, invoice?.Overdue ?? 0, invoice?.OverdueCount ?? 0,
                payment?.Credit ?? 0, collected - refunded);
        }).ToArray();
    }

    public async Task<IReadOnlyList<FinancialReportRow>> FinancialReportAsync(DateOnly from, DateOnly through,
        string? currency, CancellationToken ct)
    {
        if (from == default || through < from || through == DateOnly.MaxValue || through.DayNumber - from.DayNumber > 366)
            throw new ConflictException("Select a report period of no more than 367 days.");
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = through.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var receipts = await db.Set<CommercialPayment>().AsNoTracking()
            .Where(p => p.PaidOn >= from && p.PaidOn <= through && (currency == null || p.Currency == currency))
            .GroupBy(p => new { p.Currency, p.PaidOn })
            .Select(g => new { g.Key.PaidOn, g.Key.Currency, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var entries = db.Set<CommercialFinancialEntry>().AsNoTracking().Where(e => e.OccurredUtc >= start &&
            e.OccurredUtc < end && (currency == null || e.Currency == currency));
        var refunds = await entries.Where(e => e.Kind == FinancialEntryKind.Refund)
            .GroupBy(e => new { e.Currency, Day = e.OccurredUtc.Date })
            .Select(g => new { g.Key.Day, g.Key.Currency, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var allocated = await (from entry in entries
                               join invoice in db.Set<CommercialInvoice>().AsNoTracking() on entry.InvoiceId equals invoice.Id
                               where entry.Kind == FinancialEntryKind.Allocation || entry.Kind == FinancialEntryKind.AllocationReversal
                               group entry by new { entry.Currency, invoice.PlanName } into g
                               select new { g.Key.PlanName, g.Key.Currency,
                                   Amount = g.Sum(x => x.Kind == FinancialEntryKind.Allocation ? x.Amount : -x.Amount) }).ToListAsync(ct);
        return receipts.Select(x => new FinancialReportRow("receiptsByDay",
                x.PaidOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), x.Currency, x.Amount))
            .Concat(refunds.Select(x => new FinancialReportRow("refundsByDay",
                x.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), x.Currency, x.Amount)))
            .Concat(allocated.Select(x => new FinancialReportRow("netAllocatedByPlan", x.PlanName, x.Currency, x.Amount)))
            .OrderBy(x => x.Metric).ThenBy(x => x.Group).ThenBy(x => x.Currency).ToArray();
    }

    public Task<Guid> TransitionInvoiceAsync(Guid requestId, Guid id, bool issue, InvoiceTransition input, Guid actor, CancellationToken ct) =>
        FinancialWriteAsync(requestId, issue ? "invoice.issued" : "invoice.voided", new { id, input }, actor, async () =>
        {
            var invoice = await FindAsync<CommercialInvoice>(id, ct);
            CheckVersion(invoice, id, input.Version);
            if (issue)
            {
                if (invoice.Lifecycle != InvoiceLifecycle.Draft)
                    throw new ConflictException("Only draft invoices can be issued.");
                invoice.Lifecycle = InvoiceLifecycle.Issued;
                invoice.IssuedUtc = clock.UtcNow;
            }
            else
            {
                if (invoice.Lifecycle == InvoiceLifecycle.Void || await FinancialEntries().AnyAsync(x => x.InvoiceId == id, ct))
                    throw new ConflictException("Invoices with financial activity require a credit note.");
                invoice.Lifecycle = InvoiceLifecycle.Void;
            }
            invoice.Version = Guid.NewGuid();
            FinancialAudit(id, issue ? "invoice.issued" : "invoice.voided", actor,
                new { invoice.Total, invoice.Currency, Reason = FinancialReason(input.Reason) });
            return id;
        }, ct);

    public Task<Guid> PostFinancialEntryAsync(Guid requestId, FinancialEntryKind kind, FinancialEntryInput input, Guid actor,
        CancellationToken ct) => FinancialWriteAsync(requestId, kind.ToString(), input, actor, async () =>
    {
        var needsInvoice = kind != FinancialEntryKind.Refund;
        var needsPayment = kind != FinancialEntryKind.CreditNote;
        if (needsInvoice != input.InvoiceId.HasValue || needsPayment != input.PaymentId.HasValue ||
            (kind == FinancialEntryKind.AllocationReversal) != input.ReversesEntryId.HasValue)
            throw new ConflictException("Invalid financial entry links.");
        var invoice = input.InvoiceId is Guid invoiceId ? await FindAsync<CommercialInvoice>(invoiceId, ct) : null;
        var payment = input.PaymentId is Guid paymentId ? await FindAsync<CommercialPayment>(paymentId, ct) : null;
        if (invoice is not null)
        {
            CheckVersion(invoice, invoice.Id, input.InvoiceVersion);
            if (invoice.Lifecycle != InvoiceLifecycle.Issued)
                throw new ConflictException("An issued invoice is required.");
        }
        if (payment is not null && (payment.Version == Guid.Empty || payment.Version != input.PaymentVersion))
            throw new ConflictException("The payment changed. Reload it and retry.");
        var currency = invoice?.Currency ?? payment!.Currency;
        ValidateFinancialAmount(input.Amount, currency);
        if (invoice is not null && payment is not null)
        {
            var source = await FindAsync<CommercialSubscription>(payment.SubscriptionId, ct);
            if (invoice.CustomerId != source.CustomerId || invoice.Currency != payment.Currency)
                throw new ConflictException("Only balances for the same customer and currency may be allocated.");
        }

        if (input.ReversesEntryId is Guid reversal)
        {
            var original = await FindAsync<CommercialFinancialEntry>(reversal, ct);
            if (original.Kind != FinancialEntryKind.Allocation || original.InvoiceId != input.InvoiceId ||
                original.PaymentId != input.PaymentId || original.Amount != input.Amount ||
                await FinancialEntries().AnyAsync(x => x.ReversesEntryId == reversal, ct))
                throw new ConflictException("Select a matching allocation that has not been reversed.");
        }
        else
        {
            if (invoice is not null)
            {
                var (paid, credited) = InvoiceAmounts(await FinancialEntries().Where(x => x.InvoiceId == invoice.Id).ToListAsync(ct));
                if (input.Amount > invoice.Total - paid - credited)
                    throw new ConflictException("The amount exceeds the outstanding invoice balance.");
            }
            if (payment is not null)
            {
                var (allocated, refunded) = PaymentAmounts(await FinancialEntries().Where(x => x.PaymentId == payment.Id).ToListAsync(ct));
                var opening = await db.Set<CommercialOpeningCredit>().FindAsync([payment.Id], ct);
                if (input.Amount > (opening?.ApprovedAmount ?? payment.Amount) - allocated - refunded)
                    throw new ConflictException("The amount exceeds the available payment balance. Reverse an allocation first if needed.");
            }
        }

        var entry = Add(new CommercialFinancialEntry
        {
            Kind = kind, InvoiceId = input.InvoiceId, PaymentId = input.PaymentId, ActorId = actor,
            ReversesEntryId = input.ReversesEntryId, Amount = input.Amount, Currency = currency,
            OccurredUtc = clock.UtcNow, Reason = FinancialReason(input.Reason)
        });
        if (invoice is not null) invoice.Version = Guid.NewGuid();
        if (payment is not null) payment.Version = Guid.NewGuid();
        var snapshot = new { EntryId = entry.Id, entry.Kind, entry.Amount, entry.Currency, entry.InvoiceId, entry.PaymentId, entry.ReversesEntryId };
        if (invoice is not null) FinancialAudit(invoice.Id, "finance." + kind, actor, snapshot);
        if (payment is not null) FinancialAudit(payment.Id, "finance." + kind, actor, snapshot);
        return entry.Id;
    }, ct);

    private async Task<CommercialInvoice> AddInvoiceAsync(CommercialSubscription subscription, DateOnly dueOn,
        IReadOnlyList<InvoiceLineInput> lines, Guid actor, bool issue, CancellationToken ct)
    {
        var customer = await FindAsync<CommercialCustomer>(subscription.CustomerId, ct);
        var invoice = new CommercialInvoice
        {
            CustomerId = customer.Id, CustomerName = customer.Name, CustomerEmail = customer.Email,
            RestaurantId = subscription.RestaurantId, SubscriptionId = subscription.Id, PlanName = subscription.PlanName,
            Currency = subscription.Currency, DueOn = dueOn, CreatedUtc = clock.UtcNow,
            Lifecycle = issue ? InvoiceLifecycle.Issued : InvoiceLifecycle.Draft, IssuedUtc = issue ? clock.UtcNow : null
        };
        invoice.Number = "INV-" + invoice.Id.ToString("N").ToUpperInvariant();
        for (var i = 0; i < lines.Count; i++)
            invoice.Lines.Add(MakeInvoiceLine(lines[i], i, invoice.Currency));
        invoice.Total = invoice.Lines.Sum(x => x.Total);
        if (invoice.Total > 9999999999m)
            throw new ConflictException("The invoice total is too large.");
        Add(invoice);
        FinancialAudit(invoice.Id, issue ? "invoice.issued" : "invoice.created", actor,
            new { invoice.Total, invoice.Currency, invoice.SubscriptionId });
        return invoice;
    }

    private Task<CommercialInvoice> InvoiceSubscriptionTermAsync(CommercialSubscription subscription, Guid actor,
        CancellationToken ct) =>
        AddInvoiceAsync(subscription, Today.AddDays(30),
            [new InvoiceLineInput(subscription.PlanName, 1, subscription.Price, 0, 0, 0)], actor, issue: true, ct);

    private static CommercialInvoiceLine MakeInvoiceLine(InvoiceLineInput? input, int position, string currency)
    {
        if (input is null || string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 250 ||
            input.Quantity is <= 0 or > 100000 || input.Quantity != decimal.Round(input.Quantity, 4) ||
            input.UnitPrice is < 0 or > 9999999999m || input.UnitPrice != decimal.Round(input.UnitPrice, 4) ||
            input.FixedDiscount < 0 || input.PercentDiscount is < 0 or > 100 || input.TaxRate is < 0 or > 100 ||
            input.PercentDiscount != decimal.Round(input.PercentDiscount, 4) ||
            input.TaxRate != decimal.Round(input.TaxRate, 4) || (input.FixedDiscount > 0 && input.PercentDiscount > 0))
            throw new ConflictException("Invalid invoice line.");
        var gross = RoundFinancial(input.UnitPrice * input.Quantity, currency);
        var discount = input.FixedDiscount > 0 ? input.FixedDiscount : RoundFinancial(gross * input.PercentDiscount / 100, currency);
        if (discount > gross || discount != RoundFinancial(discount, currency))
            throw new ConflictException("The discount exceeds the line amount or currency precision.");
        var net = gross - discount;
        var tax = RoundFinancial(net * input.TaxRate / 100, currency);
        return new CommercialInvoiceLine { Position = position, Description = input.Description.Trim(), Quantity = input.Quantity,
            UnitPrice = input.UnitPrice, Discount = discount, TaxRate = input.TaxRate, Tax = tax, Total = net + tax };
    }

    public static int CurrencyFractionDigits(string currency) => currency switch
    {
        "BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KMF" or "KRW" or "PYG" or "RWF" or "UGX"
            or "UYI" or "VND" or "VUV" or "XAF" or "XOF" or "XPF" => 0,
        "BHD" or "IQD" or "JOD" or "KWD" or "LYD" or "OMR" or "TND" => 3,
        "CLF" or "UYW" => 4,
        _ => 2
    };

    private static decimal RoundFinancial(decimal value, string currency) =>
        decimal.Round(value, CurrencyFractionDigits(currency), MidpointRounding.AwayFromZero);

    private static void ValidateFinancialAmount(decimal amount, string currency)
    {
        if (amount is <= 0 or > 9999999999m || amount != RoundFinancial(amount, currency))
            throw new ConflictException("Use a positive amount within the currency precision.");
    }

    private static bool ContainsCardNumber(string? value)
    {
        if (value is null) return false;
        var digits = new List<int>(19);
        foreach (var character in value.Append('\0'))
        {
            if (char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.DecimalDigitNumber)
            {
                digits.Add((int)char.GetNumericValue(character));
                continue;
            }
            if (character is ' ' or '-') continue;
            if (digits.Count is >= 13 and <= 19 && digits.Any(digit => digit != 0))
            {
                var sum = 0;
                for (var i = 0; i < digits.Count; i++)
                {
                    var digit = digits[i];
                    if ((digits.Count - i) % 2 == 0) digit *= 2;
                    sum += digit > 9 ? digit - 9 : digit;
                }
                if (sum % 10 == 0) return true;
            }
            digits.Clear();
        }
        return false;
    }

    private Task<Guid> FinancialWriteAsync(Guid requestId, string action, object payload, Guid actor,
        Func<Task<Guid>> run, CancellationToken ct) => WriteAsync(async () =>
    {
        if (requestId == Guid.Empty) throw new ConflictException("An idempotency key is required.");
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action, payload })));
        var request = await db.Set<CommercialFinancialRequest>().FindAsync([requestId], ct);
        if (request is not null)
        {
            if (request.ActorId != actor || request.Fingerprint != hash)
                throw new ConflictException("The idempotency key is already in use.");
            return request.SubjectId;
        }
        var subjectId = await run();
        Add(new CommercialFinancialRequest { Id = requestId, ActorId = actor, Fingerprint = hash,
            SubjectId = subjectId, OccurredUtc = clock.UtcNow });
        return subjectId;
    }, ct);

    private IQueryable<CommercialFinancialEntry> FinancialEntries() =>
        db.Set<CommercialFinancialEntry>().AsNoTracking().OrderBy(x => x.OccurredUtc).ThenBy(x => x.Id);

    private static (decimal Paid, decimal Credit) InvoiceAmounts(IEnumerable<CommercialFinancialEntry> entries) =>
        (entries.Sum(x => x.Kind == FinancialEntryKind.Allocation ? x.Amount :
            x.Kind == FinancialEntryKind.AllocationReversal ? -x.Amount : 0),
         entries.Where(x => x.Kind == FinancialEntryKind.CreditNote).Sum(x => x.Amount));

    private static (decimal Allocated, decimal Refunded) PaymentAmounts(IEnumerable<CommercialFinancialEntry> entries) =>
        (InvoiceAmounts(entries).Paid, entries.Where(x => x.Kind == FinancialEntryKind.Refund).Sum(x => x.Amount));

    private Task<List<CommercialAudit>> FinanceHistory(Guid subjectId, CancellationToken ct) =>
        db.Set<CommercialAudit>().AsNoTracking().Where(x => x.SubjectId == subjectId)
            .OrderBy(x => x.OccurredUtc).ThenBy(x => x.Id).ToListAsync(ct);

    private static string FinancialReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 300)
            throw new ConflictException("Provide a reason of up to 300 characters.");
        return reason.Trim();
    }

    private void FinancialAudit(Guid subjectId, string action, Guid actor, object values) =>
        Audit(subjectId, action, actor, new { Authentication = "PlatformBearer", Values = values });
}
