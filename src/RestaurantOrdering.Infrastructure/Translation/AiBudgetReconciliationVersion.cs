using System.Security.Cryptography;
using System.Text;
using RestaurantOrdering.Domain.Entities;

namespace RestaurantOrdering.Infrastructure.Translation;

internal static class AiBudgetReconciliationVersion
{
    public static string Create(AiUsageOperation operation, AiBudgetReservation? reservation)
    {
        var snapshot = FormattableString.Invariant(
            $"{operation.Id:N}|{operation.DispatchedAt:O}|{operation.CompletedAt:O}|{operation.Outcome}|{operation.UsageStatus}|{operation.InputTokens}|{operation.OutputTokens}|{operation.TotalTokens}|{operation.CachedInputTokens}|{operation.CacheWrite30MinuteTokens}|{operation.CacheWrite12HourTokens}|{operation.EstimatedCost}|{operation.Currency}|{operation.ReportedModel}|{operation.ServiceTier}|{operation.PricingVersion}|{reservation?.State}|{reservation?.AccountingCurrency}|{reservation?.ReservedAmount}|{reservation?.ConsumedAmount}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot)));
    }
}
