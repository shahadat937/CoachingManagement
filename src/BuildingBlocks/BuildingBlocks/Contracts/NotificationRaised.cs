using System.Security.Cryptography;
using System.Text;

namespace Coaching.BuildingBlocks.Contracts;

/// <summary>Small, immutable event. The recipient service owns permissions, text, and navigation.</summary>
public sealed record NotificationRaised(Guid EventId, string Kind, Guid EntityId, string? Reference,
    DateTimeOffset OccurredAt, IReadOnlyList<Guid>? StudentIds = null, Guid? TargetUserId = null);

public static class NotificationEventIdentity
{
    public static Guid Create(string service, string kind, string sourceKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(service + ":" + kind + ":" + sourceKey));
        return new Guid(hash.AsSpan(0, 16));
    }
}
