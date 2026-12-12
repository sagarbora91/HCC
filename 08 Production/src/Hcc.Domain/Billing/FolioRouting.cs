namespace Hcc.Domain.Billing;

/// <summary>F8 split folio (DEC-152, SF-CONTRACT §3): the two routing categories (the groups module's own vocabulary, migration 2200).</summary>
public enum FolioRouteCategory
{
    /// <summary>Room nights and discounts (a meal plan posted as its own line is routed as extras: SF2B-MEALS20, SFQ-3).</summary>
    Room,
    /// <summary>Every other charge (services, laundry, food posted to the room, a meal plan posted as its own line, LCO / UPG / attrition / no-show charges).</summary>
    Extras,
}

/// <summary>One folio of a reservation (<c>bill.folio</c> row, migration 4350). Seq 1 is the primary guest folio (letter A).</summary>
public sealed record FolioRef(long FolioId, int Seq, string PayerKind, long? CompanyId, string? CustomerKey, string? PayerName, string? PayerGstin, bool Removed, long? NightCapPaise = null) // SF2B-CAP (SFQ-2): the per-night cap (paise, net of GST) of a company folio holding `room`; NULL = none
{
    /// <summary>The folio letter: seq 1 → A … seq 4 → D.</summary>
    public string Letter => FolioRouting.Letter(Seq);
}

/// <summary>A reservation's folios and its effective routes (highest <c>bill.folio_route.seq</c> per category → folio id).</summary>
public sealed record FolioRoutingSnapshot(IReadOnlyList<FolioRef> Folios, IReadOnlyDictionary<FolioRouteCategory, long> Routes)
{
    /// <summary>The primary folio (seq 1).</summary>
    public FolioRef Primary => Folios.First(f => f.Seq == 1);

    /// <summary>Live (not removed) folios in seq order.</summary>
    public IEnumerable<FolioRef> Live => Folios.Where(f => !f.Removed).OrderBy(f => f.Seq);

    /// <summary>True when more than one live folio exists (a single-folio stay takes today's path, invariant I1).</summary>
    public bool IsSplit => Live.Count() > 1;
}

/// <summary>Pure routing of a new charge to a folio (SF-CONTRACT §3). Nothing here posts or changes money.</summary>
/// <summary>How a charge relates to a meal plan (SF2B-MEALS20 fix round 1): none, the line of a separate plan (routed as extras) or the add-on of a bundled plan (stays with its night).</summary>
public enum MealPlanLine { None = 0, Separate = 1, Bundled = 2 }

public static class FolioRouting
{
    public const int PrimarySeq = 1;
    public const int MaxFolios = 4;

    public static string Letter(int seq) => seq is >= 1 and <= MaxFolios ? ((char)('A' + seq - 1)).ToString() : throw new ArgumentOutOfRangeException(nameof(seq));

    public static int SeqOf(string letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        return letter.Length == 1 && letter[0] is >= 'A' and <= 'D' ? letter[0] - 'A' + 1 : throw new ArgumentOutOfRangeException(nameof(letter));
    }

    public static string Code(FolioRouteCategory c) => c == FolioRouteCategory.Room ? "room" : "extras";

    public static FolioRouteCategory Parse(string code) => code switch
    {
        "room" => FolioRouteCategory.Room,
        "extras" => FolioRouteCategory.Extras,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Routing category must be room or extras."),
    };

    /// <summary>Room nights and discounts → room; a SEPARATE meal plan posted as its own line (owner 2 Dec 2026, SFQ-3: the guest pays it) and any other charge → extras.
    /// A BUNDLED plan (CP, gst treatment 'bundled') is one composite supply with its night and stays with it (room; the poster also names the night's folio explicitly). A correction is never routed by category
    /// (it follows the line it reverses, <see cref="Resolve"/>); for completeness it maps to extras.</summary>
    public static FolioRouteCategory CategoryOf(ChargeKind kind, MealPlanLine plan)
        => plan switch
        {
            MealPlanLine.Bundled => FolioRouteCategory.Room, // SF2B-MEALS20 fix round 1 (SFQ-3): a bundled plan (CP) is one composite supply with its night: it stays with the night
            MealPlanLine.Separate => FolioRouteCategory.Extras,
            _ => kind is ChargeKind.Room or ChargeKind.Discount ? FolioRouteCategory.Room : FolioRouteCategory.Extras,
        };

    /// <summary>
    /// The folio a new charge lands on: an explicit folio wins (it must be live); then the reversed original's folio (I4: reversals, rate
    /// re-posts, credit-note lines sit on the folio of the line they reverse); a correction without a reversed line goes to the primary;
    /// then the effective route of the category (if that folio is live); then seq 1.
    /// </summary>
    public static long Resolve(FolioRoutingSnapshot snap, ChargeKind kind, MealPlanLine plan, long? reversesFolioId, long? explicitFolioId)
    {
        ArgumentNullException.ThrowIfNull(snap);
        var primary = snap.Primary.FolioId;
        if (explicitFolioId is { } e)
        {
            var f = snap.Folios.FirstOrDefault(x => x.FolioId == e);
            if (f is null || f.Removed) throw new ArgumentException($"Folio {e} is not a live folio of this reservation.", nameof(explicitFolioId));
            return e;
        }
        if (reversesFolioId is { } r) return r;
        if (kind == ChargeKind.Correction) return primary;
        if (snap.Routes.TryGetValue(CategoryOf(kind, plan), out var routed) && snap.Folios.Any(x => x.FolioId == routed && !x.Removed)) return routed;
        return primary;
    }
}
