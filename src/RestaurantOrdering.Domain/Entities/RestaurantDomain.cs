namespace RestaurantOrdering.Domain.Entities;

public sealed class RestaurantDomain
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid Version { get; set; } = Guid.NewGuid();
    public Guid RestaurantId { get; set; }
    public string Host { get; set; } = "";
    public byte[] ChallengeHash { get; set; } = [];
    public DateTime ChallengeExpiresUtc { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
    public DateTime? VerifiedUntilUtc { get; set; }
    public bool DnsReady { get; set; }
    public bool TlsReady { get; set; }
    public bool Enabled { get; set; }
    public bool IsPrimary { get; set; }
    public bool Removed { get; set; }
}
