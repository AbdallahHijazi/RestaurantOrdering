using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RestaurantOrdering.Api.Extensions;
using RestaurantOrdering.Application.Common.Exceptions;
using RestaurantOrdering.Domain.Entities;
using RestaurantOrdering.Infrastructure.Commercial;
using RestaurantOrdering.Infrastructure.PlatformAuthentication;

namespace RestaurantOrdering.Api.Controllers.Platform;

[ApiController]
[Route("api/v1/platform/finance")]
[Authorize(AuthenticationSchemes = PlatformAccess.Scheme, Policy = PlatformAccess.FinanceRead)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(PlatformFinancialFailureNotice))]
public sealed class PlatformFinanceController(CommercialService commerce, IConfiguration config,
    IOptions<PlatformJwtOptions> options) : ControllerBase
{
    [HttpGet("invoices")]
    public Task<object> Invoices(Guid? customerId, Guid? subscriptionId, string? currency, string? search, int page = 1,
        CancellationToken ct = default)
    {
        RequireEnabled();
        return commerce.InvoicesAsync(customerId, subscriptionId, Filter(currency, 3), Filter(search, 150), page, ct);
    }

    [HttpGet("payments")]
    public Task<object> Payments(Guid? customerId, Guid? subscriptionId, string? currency, string? search, int page = 1,
        CancellationToken ct = default)
    {
        RequireEnabled();
        return commerce.PaymentsAsync(customerId, subscriptionId, Filter(currency, 3), Filter(search, 150), page, ct);
    }

    [HttpGet("invoices/{id:guid}")]
    public Task<object> Invoice(Guid id, CancellationToken ct) { RequireEnabled(); return commerce.InvoiceAsync(id, ct); }

    [HttpGet("invoices/{id:guid}/pdf")]
    [Authorize(Policy = PlatformAccess.FinanceExport)]
    public async Task<IActionResult> DownloadInvoice(Guid id, string language = "en", CancellationToken ct = default)
    {
        RequireEnabled();
        if (language is not ("ar" or "en")) return BadRequest();
        var document = await commerce.InvoiceDocumentAsync(id, ct);
        var pdf = await PlatformInvoicePdf.RenderAsync(document, language, config["Commercial:Finance:TypstPath"], ct);
        return pdf is null ? StatusCode(StatusCodes.Status503ServiceUnavailable) :
            File(pdf, "application/pdf", $"{document.Invoice.Number}-{language}.pdf");
    }

    [HttpGet("payments/{id:guid}")]
    public Task<object> Payment(Guid id, CancellationToken ct) { RequireEnabled(); return commerce.PaymentAsync(id, ct); }

    [HttpPost("invoices")]
    [Authorize(Policy = PlatformAccess.FinanceCreate)]
    public async Task<object> CreateInvoice(InvoiceInput input, CancellationToken ct) =>
        new { Id = await commerce.CreateInvoiceAsync(RequestKey(), input, MutationActor(), ct) };

    [HttpPost("subscriptions/{id:guid}/payments")]
    [Authorize(Policy = PlatformAccess.FinanceCreate)]
    public async Task<object> CreatePayment(Guid id, PaymentInput input, CancellationToken ct) =>
        new { Id = await commerce.CreateFinancialPaymentAsync(RequestKey(), id, ValidatePaymentMethod(input), MutationActor(), ct) };

    [HttpGet("payment-methods")]
    public IReadOnlyList<string> PaymentMethods()
    {
        RequireEnabled();
        return SupportedMethods();
    }

    [HttpPost("invoices/{id:guid}/issue")]
    [Authorize(Policy = PlatformAccess.FinanceIssue)]
    public async Task<object> Issue(Guid id, InvoiceTransition input, CancellationToken ct) =>
        new { Id = await commerce.TransitionInvoiceAsync(RequestKey(), id, true, input, MutationActor(), ct) };

    [HttpPost("invoices/{id:guid}/void")]
    [Authorize(Policy = PlatformAccess.FinanceCorrect)]
    public async Task<object> VoidInvoice(Guid id, InvoiceTransition input, CancellationToken ct) =>
        new { Id = await commerce.TransitionInvoiceAsync(RequestKey(), id, false, input, MutationActor(), ct) };

    [HttpPost("payments/{id:guid}/verify-opening-credit")]
    [Authorize(Policy = PlatformAccess.FinanceCorrect)]
    public async Task<object> VerifyOpeningCredit(Guid id, OpeningCreditReview input, CancellationToken ct) =>
        new { Id = await commerce.ReviewLegacyPaymentAsync(RequestKey(), id, input, MutationActor(), ct) };

    [HttpPost("allocations")]
    [Authorize(Policy = PlatformAccess.FinanceCreate)]
    public Task<object> Allocate(FinancialEntryInput input, CancellationToken ct) =>
        Post(FinancialEntryKind.Allocation, input, ct);

    [HttpPost("allocation-reversals")]
    [Authorize(Policy = PlatformAccess.FinanceCorrect)]
    public Task<object> Reverse(FinancialEntryInput input, CancellationToken ct) =>
        Post(FinancialEntryKind.AllocationReversal, input, ct);

    [HttpPost("credit-notes")]
    [Authorize(Policy = PlatformAccess.FinanceCorrect)]
    public Task<object> Credit(FinancialEntryInput input, CancellationToken ct) =>
        Post(FinancialEntryKind.CreditNote, input, ct);

    [HttpPost("refunds")]
    [Authorize(Policy = PlatformAccess.FinanceRefund)]
    public Task<object> Refund(FinancialEntryInput input, CancellationToken ct) =>
        Post(FinancialEntryKind.Refund, input, ct);

    [HttpGet("customers/{id:guid}/statement")]
    public Task<IReadOnlyList<FinancialStatementRow>> Statement(Guid id, DateOnly from, DateOnly through,
        string? currency, CancellationToken ct)
    {
        RequireEnabled();
        return commerce.StatementAsync(id, from, through, Filter(currency, 3), ct);
    }

    [HttpGet("totals")]
    public Task<IReadOnlyList<FinancialTotals>> Totals(Guid? customerId, CancellationToken ct)
    {
        RequireEnabled();
        return commerce.FinancialTotalsAsync(customerId, ct);
    }

    [HttpGet("report")]
    public Task<IReadOnlyList<FinancialReportRow>> Report(DateOnly from, DateOnly through, string? currency, CancellationToken ct)
    {
        RequireEnabled();
        return commerce.FinancialReportAsync(from, through, Filter(currency, 3), ct);
    }

    [HttpGet("report.csv")]
    [Authorize(Policy = PlatformAccess.FinanceExport)]
    public async Task<IActionResult> ReportExport(DateOnly from, DateOnly through, string? currency, CancellationToken ct)
    {
        var rows = await Report(from, through, currency, ct);
        var csv = new StringBuilder("metric,group,currency,amount\r\n");
        foreach (var row in rows)
            csv.Append(Csv(row.Metric)).Append(',').Append(Csv(row.Group)).Append(',').Append(Csv(row.Currency))
                .Append(',').Append(row.Amount.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "financial-report.csv");
    }

    [HttpGet("customers/{id:guid}/statement.csv")]
    [Authorize(Policy = PlatformAccess.FinanceExport)]
    public async Task<IActionResult> Export(Guid id, DateOnly from, DateOnly through, string? currency, CancellationToken ct)
    {
        var rows = await Statement(id, from, through, currency, ct);
        var csv = new StringBuilder("date,kind,currency,amount,reference\r\n");
        foreach (var row in rows)
            csv.Append(row.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',').Append(Csv(row.Kind))
                .Append(',').Append(Csv(row.Currency)).Append(',').Append(row.Amount.ToString(CultureInfo.InvariantCulture))
                .Append(',').Append(Csv(row.Reference)).Append("\r\n");
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", "customer-statement.csv");
    }

    private static string Csv(string value)
    {
        var start = value.TrimStart();
        if (value.Any(char.IsControl) || (start.Length > 0 && "=+-@＝＋－＠".Contains(start[0])))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private async Task<object> Post(FinancialEntryKind kind, FinancialEntryInput input, CancellationToken ct) =>
        new { Id = await commerce.PostFinancialEntryAsync(RequestKey(), kind, input, MutationActor(), ct) };

    private Guid MutationActor()
    {
        RequireEnabled();
        if (Request.Headers["X-Platform-Request"] != "1" ||
            !PlatformAuthenticationExtensions.IsAllowedMutationOrigin(Request, options.Value))
            throw new ForbiddenException("Platform mutation origin was rejected.");
        return (HttpContext.Items[typeof(PlatformProfile)] as PlatformProfile)?.Id
            ?? throw new UnauthorizedAccessException();
    }

    private Guid RequestKey() => Guid.TryParse(Request.Headers["Idempotency-Key"], out var key)
        ? key : throw new ConflictException("An idempotency key is required.");

    private static string? Filter(string? value, int maximum)
    {
        if (value?.Length > maximum) throw new ConflictException("Shorten the filter.");
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private string[] SupportedMethods() =>
        config.GetSection("Commercial:Finance:ManualPaymentMethods").Get<string[]>() ?? ["bank-transfer", "cash", "other"];

    private PaymentInput ValidatePaymentMethod(PaymentInput input)
    {
        if (input.Method is not null && !SupportedMethods().Contains(input.Method.Trim(), StringComparer.OrdinalIgnoreCase))
            throw new ConflictException("The payment method is unavailable.");
        return input;
    }

    private void RequireEnabled()
    {
        if (!config.GetValue<bool>("Commercial:Enabled"))
            throw new NotFoundException("Commercial module", "disabled");
    }
}
