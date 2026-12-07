using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using RestaurantOrdering.Infrastructure.Commercial;

namespace RestaurantOrdering.Api.Extensions;

internal static class PlatformInvoicePdf
{
    private static readonly SemaphoreSlim Slots = new(2);

    internal static async Task<byte[]?> RenderAsync(InvoiceDocument document, string language, string? executable,
        CancellationToken cancellationToken)
    {
        if (!await Slots.WaitAsync(0, cancellationToken)) return null;
        DirectoryInfo? directory = null;
        try
        {
            directory = Directory.CreateTempSubdirectory("ro-invoice-");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var token = timeout.Token;
            var invoice = document.Invoice;
            var digits = CommercialService.CurrencyFractionDigits(invoice.Currency);
            var monetaryFormat = "F" + digits.ToString(CultureInfo.InvariantCulture);
            string Format(decimal value) => value.ToString(monetaryFormat, CultureInfo.InvariantCulture);
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "data.json"), JsonSerializer.Serialize(new
            {
                arabic = language == "ar", number = invoice.Number, customer = invoice.CustomerName, email = invoice.CustomerEmail,
                plan = invoice.PlanName, currency = invoice.Currency, status = document.Status,
                issued = invoice.IssuedUtc?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                due = invoice.DueOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                total = Format(invoice.Total), paid = Format(document.Paid), credited = Format(document.Credited),
                remaining = Format(document.Outstanding),
                lines = invoice.Lines.Select(line => new[] { line.Description,
                    line.Quantity.ToString("0.####", CultureInfo.InvariantCulture),
                    line.UnitPrice.ToString("0." + new string('0', digits) + new string('#', 4 - digits), CultureInfo.InvariantCulture),
                    Format(line.Discount), Format(line.Tax), Format(line.Total) })
            }), token);
            await CopyResourceAsync(directory, "PlatformInvoice.typ", "invoice.typ", token);
            await CopyResourceAsync(directory, "PlatformInvoice.Cairo.ttf", "Cairo.ttf", token);

            var start = new ProcessStartInfo(string.IsNullOrWhiteSpace(executable) ? "typst" : executable)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory.FullName,
                RedirectStandardError = true, RedirectStandardOutput = true,
                ArgumentList = { "compile", "--root", ".", "--ignore-system-fonts", "--font-path", ".", "invoice.typ", "invoice.pdf" }
            };
            start.Environment.Clear();
            foreach (var key in new[] { "PATH", "SystemRoot", "WINDIR" })
                if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
            start.Environment["HOME"] = directory.FullName;
            using var process = Process.Start(start);
            if (process is null) return null;
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, token);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            try
            {
                await Task.WhenAll(process.WaitForExitAsync(token), stdout, stderr);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                }
            }
            var output = new FileInfo(Path.Combine(directory.FullName, "invoice.pdf"));
            if (process.ExitCode != 0 || !output.Exists || output.Length is < 5 or > 5_000_000) return null;
            var pdf = await File.ReadAllBytesAsync(output.FullName, token);
            return pdf.AsSpan().StartsWith("%PDF-"u8) ? pdf : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (Win32Exception) { return null; }
        finally
        {
            try { directory?.Delete(recursive: true); }
            finally { Slots.Release(); }
        }
    }

    private static async Task CopyResourceAsync(DirectoryInfo directory, string name, string file, CancellationToken ct)
    {
        await using var resource = typeof(PlatformInvoicePdf).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Invoice resource missing.");
        await using var target = File.Create(Path.Combine(directory.FullName, file));
        await resource.CopyToAsync(target, ct);
    }
}
