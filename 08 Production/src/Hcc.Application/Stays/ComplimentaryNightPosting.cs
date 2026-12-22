using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Billing;
using Hcc.Domain.Money;
using Hcc.Domain.Stays;
using Hcc.Domain.Tax;

namespace Hcc.Application.Stays;

/// <summary>
/// SF3 compstay (DEC-266): the one place a complimentary night is written. ONE room line on folio A (the guest, whatever the room route says), amount 0.00, tax_bps 0, tax 0, labelled
/// "Room night · yyyy-MM-dd · Complimentary", with its GST snapshot (Bps 0, rule COMPLIMENTARY_NIL) and its memo row (bill.charge_memo: the agreed rate that was not charged). No voucher is
/// booked for it: the line is Rs 0, so the ChargePosted projection has nothing to debit or credit.
/// </summary>
public sealed class ComplimentaryNightPosting(IStayComplimentaryStore store, IBillingStore billing, IGstChargeSnapshots? snapshots = null)
{
    /// <summary>
    /// PART-2 SEAM (file: <c>Hcc.Application/Billing/BillingService.cs</c>, <c>PostRoomNightAsync</c> — lane B2 `lcoupg` edits that file until it is merged): after the
    /// <c>FindRoomNightAsync</c> repeat check and the negative-rate check, an appended <c>// SF3-C1</c> block calls
    /// <c>var comp = await complimentary.TryPostNightAsync(tx, caller, f, req.ServiceDate, rate, Now, ct2)</c>; when it returns a result the method returns it, BEFORE the bundle, the
    /// slab lookup and the cap cut. BillingService gets an optional <c>ComplimentaryNightPosting? complimentary = null</c> constructor parameter (DI registers it in SplitFolioEndpoints.cs).
    /// Until then a night of a complimentary stay posts at the agreed rate: the command stays unreachable (no route is mapped in part 1).
    /// </summary>
    public async Task<ChargeResult?> TryPostNightAsync(ICommandTransaction tx, Caller caller, FolioHeader f, DateOnly night, Paise rate, DateTime nowUtc, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(f);
        if (await store.InForceRecordAsync(tx, f.ReservationId, night, ct).ConfigureAwait(false) is not { } recordId) return null;
        var id = await PostAsync(tx, caller.PropertyId, f.ReservationId, night, rate, recordId, null, caller.PrincipalId, nowUtc, ct).ConfigureAwait(false);
        var version = await billing.TouchFolioAsync(tx, id.FolioId, ct).ConfigureAwait(false);
        await tx.AuditAsync("ROOM_NIGHT_POSTED", "folio-" + id.FolioId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"{StayComplimentaryRules.NightLabel(night)} · memo {rate}", ct).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", id.FolioId, new { folioId = id.FolioId, chargeId = id.ChargeId, kind = "room", serviceDate = night, amountPaise = 0L, taxPaise = 0L }, ct).ConfigureAwait(false);
        return new ChargeResult(id.ChargeId, id.FolioId, "room", night, StayComplimentaryRules.NightLabel(night), 0, 0, 0, true, version);
    }

    /// <summary>
    /// SF3-C1 (owner default 3): when every live room line of <paramref name="night"/> is a complimentary night (carries a memo row), the night's agreed rate = the sum of those memos; else null.
    /// A paid late check-out / upgrade on such a night takes the slab of THAT rate (the room was free, the service was not).
    /// </summary>
    public async Task<long?> MemoOfNightAsync(ICommandTransaction tx, IReadOnlyList<long> folioIds, IReadOnlyList<PostedLine> lines, DateOnly night, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        var reversed = lines.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
        var live = lines.Where(l => l.Kind == ChargeKind.Room && l.ServiceDate == night && l.ReversesChargeId is null && !reversed.Contains(l.ChargeId)).ToList();
        if (live.Count == 0 || live.Any(l => l.Amount.Value != 0)) return null;
        var memos = await store.MemosAsync(tx, folioIds, ct).ConfigureAwait(false);
        return live.All(l => memos.ContainsKey(l.ChargeId)) ? live.Sum(l => memos[l.ChargeId]) : null;
    }

    /// <summary>DEC-329: the id of the complimentary record that covers <paramref name="night"/> (the LAST approved record whose from-date is on or before it, when it is a 'set'), else null.</summary>
    public Task<long?> FreeNightRecordAsync(ICommandTransaction tx, long reservationId, DateOnly night, CancellationToken ct)
        => store.InForceRecordAsync(tx, reservationId, night, ct);

    /// <summary>SF3-C1 fix B1: is <paramref name="night"/> free under the LAST APPROVED record of the reservation (the rule the night posting uses)?</summary>
    public async Task<bool> IsFreeNightAsync(ICommandTransaction tx, long reservationId, DateOnly night, CancellationToken ct)
        => await store.InForceRecordAsync(tx, reservationId, night, ct).ConfigureAwait(false) is not null;

    /// <summary>Inserts the Rs 0 line of a complimentary night on the reservation's primary folio with its GST snapshot and memo row; returns (charge id, folio id).</summary>
    public async Task<(long ChargeId, long FolioId)> PostAsync(ICommandTransaction tx, int propertyId, long reservationId, DateOnly night, Paise memo, long recordId, long? approvalId,
        int principalId, DateTime nowUtc, CancellationToken ct, long? onFolio = null)
    {
        ArgumentNullException.ThrowIfNull(tx);
        _ = propertyId;
        // DEC-329: a re-post (rate change) keeps the night on the folio that held it; the first posting goes to the primary folio
        var primary = onFolio ?? await billing.FolioIdForReservationAsync(tx, reservationId, ct).ConfigureAwait(false) ?? await billing.EnsureFolioAsync(tx, reservationId, ct).ConfigureAwait(false);
        var line = new NewCharge(primary, ChargeKind.Room, night, StayComplimentaryRules.NightLabel(night), Paise.Zero, 0, Paise.Zero, null, approvalId, principalId, nowUtc, ExplicitFolio: true);
        var chargeId = await billing.InsertChargeAsync(tx, line, ct).ConfigureAwait(false);
        if (snapshots is not null)
            await snapshots.RecordAsync(tx, new GstChargeSnapshot(chargeId, GstCategory.Room, 0, false, Paise.Zero, Paise.Zero, Paise.Zero, StayComplimentaryRules.GstRule), ct).ConfigureAwait(false);
        await store.InsertMemoAsync(tx, chargeId, memo.Value, recordId, ct).ConfigureAwait(false);
        return (chargeId, primary);
    }
}
