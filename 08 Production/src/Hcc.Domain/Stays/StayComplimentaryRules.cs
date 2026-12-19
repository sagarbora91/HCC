using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;

namespace Hcc.Domain.Stays;

/// <summary>
/// SF3 compstay (DEC-266; owner 19 Dec 2026: the design defaults of D-3 and the five open questions). A stay is complimentary when it carries an approved, append-only record
/// (gst.stay_complimentary, 4983): who asked, who approved, why, from which night. While a 'set' record covers a night, that night posts as ONE Rs 0.00 room line with tax_bps 0, no tax,
/// no voucher, and a memo (bill.charge_memo, 4984) = the agreed rate that was not charged. The agreed rate is never changed. Only the ROOM is free (meal plan and extras are charged);
/// the nights always go to folio A (the guest). The reason codes and the words are those of the prototype (03 Prototype/src/domain/streams/comp-stay.ts: CS_TEXT, csLockedText, csNightLabel);
/// both sides pin them word for word in tests. Design note: 05 Delivery Evidence/SF3/sf3-compstay-DESIGN.md.
/// </summary>
public static class StayComplimentaryRules
{
    public const string ActionCode = "stay-complimentary";

    public const int MinReason = 10, MaxReason = 200;

    public const string Set = "set", Revoke = "revoke";

    /// <summary>Reason codes (details.reason): the same as the prototype's CS_REASON_CODES.</summary>
    public const string Reason = "COMP_REASON", Status = "COMP_STATUS", Already = "COMP_ALREADY", NotMarked = "COMP_NOT_MARKED", Pending = "COMP_PENDING", Approver = "COMP_APPROVER",
        Invoiced = "COMP_INVOICED", NoNights = "COMP_NO_NIGHTS", UseComplimentary = "COMP_USE_COMPLIMENTARY", BillCorrection = "COMP_BILL_CORRECTION", LockedPeriod = "COMP_LOCKED_PERIOD";

    public const string ReasonText = "Give the reason for the complimentary stay (10 to 200 characters).";
    public const string StatusText = "Only a confirmed or in-house stay can be made complimentary. For a stay that has left, raise a credit note.";
    public const string AlreadyText = "This stay is already complimentary.";
    public const string NotMarkedText = "This stay is not complimentary.";
    public const string PendingText = "A complimentary request for this stay is already waiting for approval.";
    public const string ApproverText = "A complimentary stay is approved by a Manager or the Owner.";
    public const string InvoicedText = "A tax invoice has already been issued for this stay. Raise a credit note instead.";
    public const string NoNightsText = "There is no open night left to change. The nights already on a closed day keep what was charged.";
    public const string UseComplimentaryText = "A free stay is not a rate of ₹0. Use “Make complimentary” (reason and approval).";
    public const string BillCorrectionText = "This night was complimentary. Its approval is the record: revoke the complimentary stay first, or raise a credit note for any extra charge.";

    /// <summary>The label suffix of a complimentary night (the visible marker on the line and the invoice).</summary>
    public const string NightSuffix = " · Complimentary";

    /// <summary>The GST snapshot rule code of a complimentary Rs 0 line (bill.charge_gst.rule).</summary>
    public const string GstRule = "COMPLIMENTARY_NIL";

    public static string LockedPeriodText(DateOnly date, string what) => $"The change is booked on {date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}, which is in a locked {what}. Unlock it first (Owner), then try again.";

    /// <summary>"Room night · 2026-12-10 · Complimentary" (prototype csNightLabel; the server's own room-night label plus the suffix).</summary>
    public static string NightLabel(DateOnly date) => FolioStatement.RoomNightLabel(date) + NightSuffix;

    public static HccException Refuse(HccErrorCode code, string reason, string message) => SplitFolioRules.Refuse(code, reason, message);

    /// <summary>The reason, trimmed, 10 to 200 characters (COMP_REASON).</summary>
    public static string CleanReason(string? reason)
    {
        var r = (reason ?? string.Empty).Trim();
        if (r.Length < MinReason || r.Length > MaxReason) throw Refuse(HccErrorCode.VALIDATION, Reason, ReasonText);
        return r;
    }

    /// <summary>The refusal of a NEW rate of exactly 0 on a rate change, a room move or an extension (COMP_USE_COMPLIMENTARY); a free stay is the approved record, never a rate of 0.</summary>
    public static HccException UseComplimentaryRefusal() => Refuse(HccErrorCode.VALIDATION, UseComplimentary, UseComplimentaryText);

    /// <summary>The scope word the request carries (the three of <see cref="StayRateScopes"/>); the default is "tonight and later".</summary>
    public static string CleanScope(string? scope)
    {
        var s = string.IsNullOrWhiteSpace(scope) ? StayRateScopes.TodayNext : scope.Trim();
        if (!StayRateScopes.Values.Contains(s)) throw HccException.Validation("Choose when the change applies: next day, tonight and later, or every open night.");
        return s;
    }

    /// <summary>
    /// The first night a change applies to. A stay that has not arrived (Confirmed) is changed from its arrival; an in-house stay by the scope (the stay-rate feature's own rule):
    /// next = tomorrow, today-next = tonight, all = the first open night. <paramref name="closed"/> = a night before the business date.
    /// </summary>
    public static DateOnly EffectiveFrom(bool inHouse, string scope, DateOnly businessDate, DateOnly arrival, DateOnly departure, Func<DateOnly, bool> closed)
        => inHouse ? StayRateRules.EffectiveFrom(scope, businessDate, arrival, departure, closed) : arrival;

    /// <summary>The state of a night under the records: the LAST record whose from-date is on or before the night decides ('set' = free). Records are given oldest first.</summary>
    public static bool NightOn(IEnumerable<(string Kind, DateOnly From)> records, DateOnly night)
    {
        string? kind = null;
        foreach (var r in records) if (r.From <= night) kind = r.Kind;
        return kind == Set;
    }
}
