using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Playtrough.Api.Subscriptions;

internal static class MercadoPagoWebhookSignature
{
    internal static bool Verify(string secret, string signature, string requestId, string resource, DateTimeOffset now)
    {
        if (signature.Length > 256 || !IsIdentifier(requestId) || !IsIdentifier(resource)) return false;
        string? timestamp = null;
        string? digest = null;
        foreach (var part in signature.Split(',', StringSplitOptions.TrimEntries))
        {
            var fields = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (fields.Length != 2) return false;
            switch (fields[0])
            {
                case "ts" when timestamp is null: timestamp = fields[1]; break;
                case "v1" when digest is null: digest = fields[1]; break;
                case "ts" or "v1": return false;
            }
        }
        var current = now.ToUnixTimeSeconds();
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds < current - 300 || seconds > current + 300 || digest?.Length != 64) return false;
        Span<byte> supplied = stackalloc byte[32];
        if (Convert.FromHexString(digest, supplied, out _, out var written) != System.Buffers.OperationStatus.Done || written != 32)
            return false;
        var manifest = $"id:{resource};request-id:{requestId};ts:{timestamp};";
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest));
        return CryptographicOperations.FixedTimeEquals(expected, supplied);
    }

    internal static bool IsIdentifier(string? value) => value is { Length: > 0 and <= 128 }
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
