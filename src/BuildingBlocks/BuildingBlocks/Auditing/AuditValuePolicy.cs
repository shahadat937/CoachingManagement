using System.Globalization;
using System.Text.Json;

namespace Coaching.BuildingBlocks.Auditing;

public static class AuditValuePolicy
{
    public const int MaximumValueLength = 2000;
    public const string RedactedValue = "[REDACTED]";

    public static bool IsSensitiveField(string field)
    {
        var name = field.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        return new[] { "password", "token", "secret", "credential", "hash", "apikey", "signingkey", "privatekey",
            "content", "photo", "image", "phone", "email", "address", "nationalid", "bankaccount", "birth",
            "biometric", "fingerprint", "deviceuserid" }
            .Any(name.Contains);
    }

    public static string? Format(object? value)
    {
        if (value is null) return null;
        var text = value switch
        {
            byte[] => RedactedValue,
            DateTimeOffset date => date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            bool boolean => boolean ? "true" : "false",
            string[] strings => JsonSerializer.Serialize(strings),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };
        return Limit(text, MaximumValueLength);
    }

    public static string? Limit(string? value, int maximum) => value is not null && value.Length > maximum
        ? value[..(maximum - 1)] + "…" : value;
}
