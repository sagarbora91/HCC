using System.Text.Encodings.Web;
using System.Text.Json;
using Hcc.Contracts.Keys;
using Hcc.Domain.Errors;
using Hcc.Domain.Keys;

namespace Hcc.Application.Keys;

/// <summary>The JSON of a key job (payload_json, result_json; both NVARCHAR(1000)). SQL Server cuts a longer parameter without a word and a cut
/// document breaks every later read, so writers make it fit and readers take a damaged document as empty (the rows are append-only).</summary>
public static class KeyJson
{
    private static readonly JsonSerializerOptions Write = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Payload(object payload)
    {
        var json = JsonSerializer.Serialize(payload, Write);
        return json.Length <= KeyRules.MaxJobJson ? json : throw HccException.Validation("The note is too long.");
    }

    /// <summary>A card or guest number: 1-20 ASCII letters, digits or dashes (longer is cut), else null (the card is still recorded).</summary>
    public static string? Number(string? v)
    {
        var n = Clip(v?.Trim(), 20);
        return n is { Length: > 0 } && n.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? n : null;
    }

    /// <summary>The cards of a report: the array without repeated numbers, at most <see cref="KeyRules.MaxCards"/>. Null when the agent sent none.</summary>
    public static IReadOnlyList<AgentCard>? Cards(IReadOnlyList<AgentCard>? cards)
    {
        if (cards is not { Count: > 0 }) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = cards.Where(c => c is not null).Select(c => new AgentCard(Number(c.CardNo), Number(c.GuestSn)))
            .Where(c => c.CardNo is null || seen.Add(c.CardNo)).Take(KeyRules.MaxCards).ToList();
        return list.Count == 0 ? null : list;
    }

    /// <summary>The agent's answer. Card and guest numbers are checked; the message is shortened until the escaped document fits.</summary>
    public static string Result(string code, string? message, string? cardNo, string? guestSn, string? agentVersion, IReadOnlyList<AgentCard>? cards = null)
    {
        var text = Clip(message, 300);
        while (true)
        {
            var json = JsonSerializer.Serialize(new { code, message = text, cardNo = Number(cardNo), guestSn = Number(guestSn), agentVersion = Clip(agentVersion, 40), cards = Cards(cards) }, Write);
            if (json.Length <= KeyRules.MaxJobJson || string.IsNullOrEmpty(text)) return json;
            text = Clip(text, Math.Max(0, text.Length - Math.Max(10, (json.Length - KeyRules.MaxJobJson) / 6)));
        }
    }

    /// <summary>Cuts to <paramref name="max"/> characters without splitting a surrogate pair.</summary>
    public static string? Clip(string? v, int max)
    {
        if (v is null || v.Length <= max) return v;
        return v[..(max > 0 && char.IsHighSurrogate(v[max - 1]) ? max - 1 : max)];
    }

    /// <summary>The document, or an empty object when it is missing or damaged.</summary>
    public static JsonElement Read(string? json)
    {
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                // A row written before the size guard.
            }
        }

        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    public static string? Text(this JsonElement doc, string name) => doc.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static bool Flag(this JsonElement doc, string name) => doc.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
