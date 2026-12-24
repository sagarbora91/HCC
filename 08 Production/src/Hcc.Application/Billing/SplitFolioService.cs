using System.Globalization;
using Hcc.Application.Access;
using Hcc.Application.Commands;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Application.Billing;

/// <summary>A reservation as the split-folio commands see it, read with the folio rows locked (the store creates the primary folio, seq 1,
/// when the reservation has none yet — a Confirmed booking before its first advance).</summary>
public sealed record SplitFolioStay(long ReservationId, string Status, bool GroupMember, long? BookingCompanyId, FolioRoutingSnapshot Snapshot, long? GroupCompanyId = null); // SF2B-GRPSPLIT: GroupCompanyId = the company the member's open group master is billed to

/// <summary>A company account as OpenFolio copies it onto the folio (name + GSTIN at open).</summary>
public sealed record SplitFolioCompany(long CompanyId, string Name, string? Gstin, bool Active);

/// <summary>D7 figures of a company folio after the command (SF-CONTRACT §7.3): limit, the company's exposure without this folio, the folio's estimate.</summary>
public sealed record SplitFolioCredit(string Company, Paise Limit, Paise UsedWithoutFolio, Paise FolioEstimate);

/// <summary>Persistence of the split-folio commands (migrations 4350 / 4351). Every call runs inside the command transaction.
/// SQL adapter: sf-server (Hcc.Infrastructure.SqlServer, over bill.folio / bill.folio_route).</summary>
public interface ISplitFolioStore
{
    Task<SplitFolioStay?> LockStayAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct);

    Task<SplitFolioCompany?> CompanyAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct);

    /// <summary>
    /// The name of the guest whose active LF B2 credit account the customer key names, or null when there is none. F8D-LOW: the Udhaar folio's
    /// payer name (SF-CONTRACT §2.2: the invoice party is the customer, not the stay guest).
    /// </summary>
    Task<string?> CreditGuestNameAsync(ICommandTransaction tx, int propertyId, string customerKey, CancellationToken ct);

    Task<long> InsertFolioAsync(ICommandTransaction tx, long reservationId, int seq, string payerKind, long? companyId, string? customerKey, string? payerName,
        string? payerGstin, int by, DateTime utc, CancellationToken ct);

    /// <summary>Appends a bill.folio_route row (seq = the next for that reservation and category).</summary>
    Task InsertRouteAsync(ICommandTransaction tx, long reservationId, FolioRouteCategory category, long folioId, string? reason, int by, DateTime utc, CancellationToken ct);

    Task<(int Charges, int Receipts, bool Invoiced)> FolioUseAsync(ICommandTransaction tx, long folioId, CancellationToken ct);

    Task MarkRemovedAsync(ICommandTransaction tx, long folioId, DateTime utc, CancellationToken ct);

    /// <summary>D7 figures of the reservation's company folio (exposure query of SqlCompanyCreditStore, F8 block).</summary>
    Task<SplitFolioCredit> CompanyFolioCreditAsync(ICommandTransaction tx, int propertyId, long companyId, long reservationId, long folioId, CancellationToken ct);

    /// <summary>SF2B-CAP (SFQ-2): the live company folio that holds `room` and carries a per-night cap (its id, the cap in paise, and the stay's primary folio id), or null. Cheap, no lock.</summary>
    Task<(long CapFolioId, long CapPaise, long PrimaryFolioId)?> NightCapAsync(ICommandTransaction tx, long reservationId, CancellationToken ct) => Task.FromResult<(long, long, long)?>(null);

    /// <summary>SF2B-CAP (SFQ-2): sets (or, with null, clears) bill.folio.night_cap_paise.</summary>
    Task SetNightCapAsync(ICommandTransaction tx, long folioId, long? capPaise, CancellationToken ct) => throw new NotSupportedException("A per-night cap needs the SQL split folio store.");

    // SF2B-MOVE (SFQ-5): the link table bill.charge_move (4953). Default bodies keep a store without moves compiling; the SQL adapter overrides them.
    /// <summary>The approval id of a posted charge (a moved discount keeps its own approver), or null.</summary>
    Task<long?> ChargeApprovalIdAsync(ICommandTransaction tx, long chargeId, CancellationToken ct) => throw new NotSupportedException("Moving a charge needs the SQL split folio store.");

    /// <summary>Appends the bill.charge_move row of one moved charge: original, its reversal and the identical new line.</summary>
    Task InsertMoveAsync(ICommandTransaction tx, int propertyId, long reservationId, long originalChargeId, long reversalChargeId, long newChargeId, long fromFolioId, long toFolioId,
        long approvalId, string reason, int movedBy, int approvedBy, DateTime utc, CancellationToken ct) => throw new NotSupportedException("Moving a charge needs the SQL split folio store.");

    /// <summary>Files what a pending 'line-move' approval will do (folio to move to, discount lines that move with the charge).</summary>
    Task InsertMoveRequestAsync(ICommandTransaction tx, long approvalId, long toFolioId, IReadOnlyList<long> alsoChargeIds, string? compChoice, CancellationToken ct) => throw new NotSupportedException("Moving a charge needs the SQL split folio store.");

    /// <summary>Copies the bill.charge_catalogue link (extra item / meal plan / discount reason, quantity) of the original to the new line.</summary>
    Task CopyChargeCatalogueAsync(ICommandTransaction tx, long fromChargeId, long toChargeId, CancellationToken ct) => throw new NotSupportedException("Moving a charge needs the SQL split folio store.");

    /// <summary>SRV1 gap C (DEC-321): a moved complimentary night keeps its memo: copies the bill.charge_memo row (value and record) of the original to the new line (append-only: an insert, the original's row stays). No row on the original = nothing to copy.</summary>
    Task CopyChargeMemoAsync(ICommandTransaction tx, long fromChargeId, long toChargeId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>DEC-331 (fix round 8, migration 4990): marks a charge as a night charged to the company (a free night charged under DEC-328, and the guest's rest line of a capped pair). Idempotent.</summary>
    Task MarkCompanyChargedAsync(ICommandTransaction tx, long chargeId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>The marked charges among these ids (never re-priced by a rate change).</summary>
    Task<IReadOnlySet<long>> CompanyChargedAmongAsync(ICommandTransaction tx, IReadOnlyList<long> chargeIds, CancellationToken ct) => Task.FromResult<IReadOnlySet<long>>(new HashSet<long>());

    /// <summary>A moved line keeps the mark: copies it from the original to the new line (no mark on the original = nothing to copy).</summary>
    Task CopyCompanyChargedAsync(ICommandTransaction tx, long fromChargeId, long toChargeId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>SRV1 gap C: the memo value (bill.charge_memo) of these charges: a complimentary night is worth its memo when it is moved (the approval row needs an amount above zero, CK_approval_amount).</summary>
    Task<long> MemoTotalAsync(ICommandTransaction tx, IReadOnlyList<long> chargeIds, CancellationToken ct) => Task.FromResult(0L);

    /// <summary>DEC-328: charge id -> memo value (bill.charge_memo) of these charges; a charge with no row is not a complimentary night.</summary>
    Task<IReadOnlyDictionary<long, long>> MemosOfAsync(ICommandTransaction tx, IReadOnlyList<long> chargeIds, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<long, long>>(new Dictionary<long, long>());

    Task<(long ToFolioId, IReadOnlyList<long> AlsoChargeIds, string? CompChoice)?> MoveRequestAsync(ICommandTransaction tx, long approvalId, CancellationToken ct) => throw new NotSupportedException("Moving a charge needs the SQL split folio store.");
    // /SF2B-MOVE

    // SF2B-GRPSPLIT (SFQ-10): does the posted charge hold a master share (a grp.line_route row whose net or tax target is the master)? A default body keeps a store without groups compiling.
    Task<bool> ChargeIsMasterRoutedAsync(ICommandTransaction tx, long chargeId, CancellationToken ct) => Task.FromResult(false);
    // /SF2B-GRPSPLIT
}

/// <summary>
/// F8 split folio commands (DEC-152, SF-CONTRACT §4): OpenFolio, SetFolioRouting, RemoveFolio. Billing permission (PERM-FOL-002; SFQ-4 default:
/// no new permission). They write configuration only (no charge, no receipt: R7) and are audited. Rules in <see cref="SplitFolioRules"/>.
/// </summary>
public sealed class SplitFolioService(ICommandRunner runner, IAccessPolicy policy, ISplitFolioStore store, TimeProvider clock)
{
    public const string OpOpen = "OpenFolio", OpRoute = "SetFolioRouting", OpRemove = "RemoveFolio";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    public static IReadOnlyList<FolioRouteCategory> ParseRoutes(IReadOnlyList<string>? routes)
    {
        var list = new List<FolioRouteCategory>();
        foreach (var r in routes ?? [])
        {
            FolioRouteCategory c;
            try { c = FolioRouting.Parse(r); }
            catch (ArgumentOutOfRangeException) { throw HccException.Validation("Route a category: room or extras."); }
            if (!list.Contains(c)) list.Add(c);
        }
        return list;
    }

    public async Task<CommandResult<FolioCommandResult>> OpenAsync(CommandContext ctx, OpenFolioRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        var routes = ParseRoutes(req.Routes);
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length > 200) throw HccException.Validation("Keep the reason to 200 characters.");
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpOpen }, req, async (tx, c) =>
        {
            var stay = await store.LockStayAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            var kind = (req.PayerKind ?? "").Trim().ToLowerInvariant();
            // SF2B-TWOCO: the SF_COMPANY_TWICE text names the company by its current account name (as the prototype), not the name stored on the folio at open
            var currentCo = kind == "company" && req.CompanyId is { } coId ? await store.CompanyAsync(tx, ctx.PropertyId, coId, c).ConfigureAwait(false) : null;
            if (req.NightCapPaise is { } amt0 && !SplitFolioRules.CapAmountOk(amt0)) throw SplitFolioRules.Refuse(HccErrorCode.VALIDATION, SplitFolioRules.CapAmount, SplitFolioRules.CapAmountText); // SF2B-CAP audit 5: the amount first, as the prototype
            var seq = SplitFolioRules.EnsureCanOpen(stay.Snapshot, stay.Status, stay.GroupMember, kind, req.CompanyId, req.CustomerKey, routes, currentCo?.Name, stay.GroupCompanyId);
            if (req.NightCapPaise is { } openCap) SplitFolioRules.EnsureCap(openCap, kind, seq, routes.Contains(FolioRouteCategory.Room)); // SF2B-CAP
            string? name = req.PayerName?.Trim(), gstin = req.PayerGstin?.Trim().ToUpperInvariant();
            if (kind == "company")
            {
                var co = currentCo
                    ?? throw new HccException(HccErrorCode.NOT_FOUND, "Company account not found.");
                if (!co.Active) throw SplitFolioRules.Refuse(HccErrorCode.INVALID_TRANSITION, SplitFolioRules.CompanyInactive, $"{co.Name} is retired: choose an active company account."); // SF2B-TWOCO: typed
                (name, gstin) = (co.Name, co.Gstin);
            }
            else if (kind == "udhaar")
            {
                var customer = await store.CreditGuestNameAsync(tx, ctx.PropertyId, req.CustomerKey!.Trim(), c).ConfigureAwait(false)
                    ?? throw new HccException(HccErrorCode.NOT_FOUND, "Choose a guest with an active credit account to pay this folio on Udhaar.");
                // F8D-LOW (SF-CONTRACT §2.2): the payer is the credit customer; a name sent by the desk is kept, else the customer's own name.
                if (string.IsNullOrWhiteSpace(name)) name = customer;
                if (name.Length > 120) throw HccException.Validation("Keep the payer name to 120 characters.");
            }
            else if (string.IsNullOrWhiteSpace(name) || name.Length > 120) throw HccException.Validation("Enter the name of the person who pays this folio.");
            if (gstin is { Length: > 0 } && gstin.Length != 15) throw HccException.Validation("Enter a 15-character GSTIN or leave it blank.");
            if (gstin is { Length: 0 }) gstin = null;
            var now = Now;
            var folioId = await store.InsertFolioAsync(tx, req.ReservationId, seq, kind, kind == "company" ? req.CompanyId : null, kind == "udhaar" ? req.CustomerKey!.Trim() : null,
                name, gstin, ctx.PrincipalId, now, c).ConfigureAwait(false);
            foreach (var r in routes) await store.InsertRouteAsync(tx, req.ReservationId, r, folioId, reason.Length > 0 ? reason : null, ctx.PrincipalId, now, c).ConfigureAwait(false);
            if (req.NightCapPaise is { } cap0) // SF2B-CAP
            {
                await store.SetNightCapAsync(tx, folioId, cap0, c).ConfigureAwait(false);
                await tx.AuditAsync("FOLIO_NIGHT_CAP", "folio-" + N(folioId), $"reservation {N(req.ReservationId)} · folio {FolioRouting.Letter(seq)} · per-night cap none → {cap0 / 100} rupees (later nights only)" + (reason.Length > 0 ? " · " + reason : ""), c).ConfigureAwait(false);
            }
            if (kind == "company") await EnsureCreditAsync(tx, ctx.PropertyId, req.CompanyId!.Value, req.ReservationId, folioId, c).ConfigureAwait(false);
            var letter = FolioRouting.Letter(seq);
            await tx.AuditAsync("FOLIO_OPENED", "folio-" + N(folioId), $"reservation {N(req.ReservationId)} · folio {letter} · {kind} {name} · routes {string.Join("+", routes.Select(FolioRouting.Code))}"
                + (reason.Length > 0 ? " · " + reason : ""), c).ConfigureAwait(false);
            return new FolioCommandResult(req.ReservationId, folioId, seq, letter, kind, routes.Select(FolioRouting.Code).ToList(), false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<FolioCommandResult>> SetRoutingAsync(CommandContext ctx, SetFolioRoutingRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        var routes = ParseRoutes(req.Routes);
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length is < 3 or > 200) throw HccException.Validation("Give the reason for changing the routing (3–200 characters).");
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpRoute }, req, async (tx, c) =>
        {
            var stay = await store.LockStayAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            if (stay.Status is not ("Confirmed" or "InHouse")) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This booking is no longer open.");
            if (req.NightCapPaise is { } amt1 && !req.ClearNightCap && !SplitFolioRules.CapAmountOk(amt1)) throw SplitFolioRules.Refuse(HccErrorCode.VALIDATION, SplitFolioRules.CapAmount, SplitFolioRules.CapAmountText); // SF2B-CAP audit 5: the amount first
            // SF2B-CAP: the cap rule is checked first, so routing `room` to folio A while a capped company folio holds it gives SF_CAP_NEEDS_ROOM (as the prototype), not SF_ROUTE_TAKEN
            if (!(req.ClearNightCap && req.FolioSeq != FolioRouting.PrimarySeq)) SplitFolioRules.EnsureRoomKeepsCap(stay.Snapshot, SplitFolioRules.Live(stay.Snapshot, req.FolioSeq), routes);
            var f = SplitFolioRules.EnsureCanRoute(stay.Snapshot, req.FolioSeq, routes);
            // SF2B-CAP (SFQ-2): a cap needs a company folio that holds room; taking room from a capped folio needs the cap cleared first (or in the same command)
            long? newCap = req.ClearNightCap ? null : req.NightCapPaise ?? f.NightCapPaise;
            if (req.NightCapPaise is { } setCap && !req.ClearNightCap) SplitFolioRules.EnsureCap(setCap, f.PayerKind, f.Seq, routes.Contains(FolioRouteCategory.Room));
            var now = Now;
            var primary = stay.Snapshot.Primary.FolioId;
            foreach (var cat in new[] { FolioRouteCategory.Room, FolioRouteCategory.Extras })
            {
                var current = stay.Snapshot.Routes.TryGetValue(cat, out var fid) ? fid : primary;
                long target = routes.Contains(cat) ? f.FolioId : current == f.FolioId ? primary : current;
                if (target != current) await store.InsertRouteAsync(tx, req.ReservationId, cat, target, reason, ctx.PrincipalId, now, c).ConfigureAwait(false);
            }
            if (newCap != f.NightCapPaise) // SF2B-CAP: audited with the old and the new value
            {
                await store.SetNightCapAsync(tx, f.FolioId, newCap, c).ConfigureAwait(false);
                await tx.AuditAsync("FOLIO_NIGHT_CAP", "folio-" + N(f.FolioId), $"reservation {N(req.ReservationId)} · folio {f.Letter} · per-night cap {(f.NightCapPaise is { } o ? (o / 100) + " rupees" : "none")} → {(newCap is { } n ? (n / 100) + " rupees" : "none")} (later nights only) · {reason}", c).ConfigureAwait(false);
            }
            if (f.PayerKind == "company" && f.CompanyId is { } co) await EnsureCreditAsync(tx, ctx.PropertyId, co, req.ReservationId, f.FolioId, c).ConfigureAwait(false);
            await tx.AuditAsync("FOLIO_ROUTED", "folio-" + N(f.FolioId), $"reservation {N(req.ReservationId)} · folio {f.Letter} · routes {string.Join("+", routes.Select(FolioRouting.Code))} · {reason}", c).ConfigureAwait(false);
            return new FolioCommandResult(req.ReservationId, f.FolioId, f.Seq, f.Letter, f.PayerKind, routes.Select(FolioRouting.Code).ToList(), false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<FolioCommandResult>> RemoveAsync(CommandContext ctx, RemoveFolioRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpRemove }, req, async (tx, c) =>
        {
            var stay = await store.LockStayAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            var target = stay.Snapshot.Folios.FirstOrDefault(x => x.Seq == req.FolioSeq && !x.Removed);
            var use = target is null ? (0, 0, false) : await store.FolioUseAsync(tx, target.FolioId, c).ConfigureAwait(false);
            var f = SplitFolioRules.EnsureCanRemove(stay.Snapshot, req.FolioSeq, use.Item1, use.Item2, use.Item3);
            var now = Now;
            foreach (var (cat, fid) in stay.Snapshot.Routes)
                if (fid == f.FolioId) await store.InsertRouteAsync(tx, req.ReservationId, cat, stay.Snapshot.Primary.FolioId, "folio removed", ctx.PrincipalId, now, c).ConfigureAwait(false);
            await store.MarkRemovedAsync(tx, f.FolioId, now, c).ConfigureAwait(false);
            await tx.AuditAsync("FOLIO_REMOVED", "folio-" + N(f.FolioId), $"reservation {N(req.ReservationId)} · folio {f.Letter}", c).ConfigureAwait(false);
            return new FolioCommandResult(req.ReservationId, f.FolioId, f.Seq, f.Letter, f.PayerKind, [], true);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>D7 estimate check (§7.3): refused when the company's exposure without this folio + the folio's estimate exceeds the limit.</summary>
    private async Task EnsureCreditAsync(ICommandTransaction tx, int propertyId, long companyId, long reservationId, long folioId, CancellationToken ct)
    {
        var cr = await store.CompanyFolioCreditAsync(tx, propertyId, companyId, reservationId, folioId, ct).ConfigureAwait(false);
        SplitFolioRules.EnsureCompanyCredit(companyId, cr.Company, cr.Limit, cr.UsedWithoutFolio, cr.FolioEstimate);
    }
}

// SF2B-MOVE · MoveFolioCharge (SFQ-5, owner 2 Dec 2026; SF-CONTRACT deviation 6 rewritten). A posted charge never changes its folio (bill.charge is append-only),
// so a move is a reversal on the source folio plus an identical new line on the target, in ONE transaction, linked in bill.charge_move (4953). Both rows keep
// the original's kind, date of supply, net, tax_bps snapshot and tax (the reversal is the exact negative) and their GST snapshot: the stay's totals, revenue by
// kind and date, GST and the accounting vouchers (ChargePosted carries the original's kind, so the ledgers net out) do not change, only the folio split does.
// A caller who holds PERM-APR-001 (Manager, Owner) approves in the same step; anyone else files a 'line-move' approval (bill.approval) that a Manager or the
// Owner decides through DecideApproval (this class is the ILfApprovalHandler). The pair is not a correction or a void: reports skip it through bill.charge_move.
/// <summary>MoveFolioCharge and the decision of its 'line-move' approval.</summary>
public sealed class FolioChargeMoveService(ICommandRunner runner, IAccessPolicy policy, ISplitFolioStore split, IBillingStore billing, TimeProvider clock,
    Hcc.Application.Tax.IGstChargeSnapshots? gstSnapshots = null, Hcc.Application.Closing.IBusinessDayGuard? days = null,
    Hcc.Application.Accounting.IAccountingDayHooks? dayHooks = null, Hcc.Application.Accounting.IYearLockGuard? years = null,
    Hcc.Application.Tax.IGstRateResolver? gstRates = null) : ILfApprovalHandler // DEC-328: gstRates = the room slab of a night charged to a company
{
    public const string OpMove = "MoveFolioCharge";

    public AdjustmentAction Action => AdjustmentAction.LineMove;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static string Clip(string s) => s.Length <= 200 ? s : s[..200];

    /// <summary>CompChoice (DEC-328): the free / charge answer when a complimentary night moves to a company folio, else null. Memos: charge id -> memo value of the free nights in the move.</summary>
    private sealed record Plan(IReadOnlyList<(PostedLine Line, FolioRef Folio)> Lines, FolioRef To, FolioRef From, string Reason, string? CompChoice, IReadOnlyDictionary<long, long> Memos)
    {
        public bool IsFree((PostedLine Line, FolioRef Folio) x) => x.Line.Amount.Value == 0 && Memos.ContainsKey(x.Line.ChargeId);
    }

    private async Task<Plan> PlanAsync(ICommandTransaction tx, int propertyId, SplitFolioStay stay, IReadOnlyList<long> chargeIds, int toSeq, string? reason, string? compChoice, CancellationToken ct)
    {
        if (days is not null) await days.EnsureBusinessDayOpenAsync(tx, propertyId, ct).ConfigureAwait(false); // the current business day must be open (the prototype's open())
        var all = new List<(PostedLine Line, FolioRef Folio)>();
        foreach (var f in stay.Snapshot.Folios.OrderBy(x => x.Seq))
            foreach (var l in await billing.LinesAsync(tx, f.FolioId, ct).ConfigureAwait(false)) all.Add((l, f));
        var reversed = all.Where(x => x.Line.ReversesChargeId is not null).Select(x => x.Line.ReversesChargeId!.Value).ToHashSet();
        var picked = new List<(PostedLine Line, FolioRef Folio)>();
        foreach (var id in chargeIds)
        {
            var hit = all.FirstOrDefault(x => x.Line.ChargeId == id);
            if (hit.Line is null) throw SplitFolioRules.Refuse(HccErrorCode.NOT_FOUND, SplitFolioRules.MoveLine, "The posted line to move was not found on this stay.");
            picked.Add(hit);
        }

        var anyInvoiced = false;
        foreach (var f in stay.Snapshot.Live)
            if ((await split.FolioUseAsync(tx, f.FolioId, ct).ConfigureAwait(false)).Invoiced) anyInvoiced = true;
        var movable = picked.Select(x => new SplitFolioRules.MovableLine(x.Line.ChargeId, x.Line.Kind, x.Folio.FolioId, x.Line.ReversesChargeId, reversed.Contains(x.Line.ChargeId), x.Line.TaxBps, x.Line.AdjustsChargeId, x.Line.Amount.Value,
            CapPair: x.Line.NightRestOfChargeId is not null || all.Any(y => y.Line.NightRestOfChargeId == x.Line.ChargeId))).ToList(); // SF2B-CAP: half of a capped night
        var to = SplitFolioRules.EnsureCanMove(stay.Snapshot, stay.Status, anyInvoiced, reason, toSeq, movable);
        // The pair keeps the date of supply, so a line dated in a locked accounting day (a locked GST month locks every day of it) or a locked financial year is refused.
        foreach (var d in picked.Select(x => x.Line.ServiceDate).Distinct())
        {
            if (dayHooks is not null && await dayHooks.IsLockedAsync(tx, propertyId, d, ct).ConfigureAwait(false)) throw SplitFolioRules.LockedPeriod(d, "accounting day or GST month");
            if (years is not null && await years.LockedFyAsync(tx, propertyId, d, ct).ConfigureAwait(false) is { } fy) throw SplitFolioRules.LockedPeriod(d, "financial year " + fy);
        }

        // SF2B-GRPSPLIT (SFQ-10): a line of folio A that holds a master share stays where the group put it until it is re-routed to the guest
        foreach (var x in picked.Where(x => x.Folio.Seq == FolioRouting.PrimarySeq))
            if (await split.ChargeIsMasterRoutedAsync(tx, x.Line.ChargeId, ct).ConfigureAwait(false))
                throw SplitFolioRules.Refuse(HccErrorCode.INVALID_TRANSITION, SplitFolioRules.MoveGroupRouted, SplitFolioRules.MoveGroupRoutedText);
        // /SF2B-GRPSPLIT

        var fromFolio = picked[0].Folio.FolioId;
        SplitFolioRules.EnsureNotLeavingDiscount(
            all.Where(x => x.Folio.FolioId == fromFolio && x.Line.ReversesChargeId is null && !reversed.Contains(x.Line.ChargeId)).Select(x => new SplitFolioRules.LiveLine(x.Line.ChargeId, x.Line.Kind, x.Line.TaxBps, x.Line.Amount.Value, x.Line.AdjustsChargeId)),
            picked.Select(x => x.Line.ChargeId).ToHashSet());

        // DEC-328 (owner 22 Dec 2026): a free night moved to a company folio asks keep-free or charge; the choice is part of the plan (and of the approval)
        var memos = await split.MemosOfAsync(tx, picked.Select(x => x.Line.ChargeId).ToList(), ct).ConfigureAwait(false);
        var anyFree = picked.Any(x => x.Line.Amount.Value == 0 && memos.ContainsKey(x.Line.ChargeId));
        var choice = SplitFolioRules.CompChoiceFor(to.PayerKind, anyFree, compChoice);
        return new Plan(picked, to, picked[0].Folio, (reason ?? "").Trim(), choice, memos);
    }

    /// <summary>Posts the reversal and the identical new line of every planned charge, links them, bumps both folios, re-checks D7 on the company folio.</summary>
    private async Task<IReadOnlyList<ChargeMoved>> ApplyAsync(ICommandTransaction tx, int propertyId, SplitFolioStay stay, Plan plan, long approvalId, int requestedBy, int approvedBy, CancellationToken ct)
    {
        var now = Now;
        var d7 = await CompanyFolioPostingGuard.BeforeAsync(split, tx, propertyId, stay.ReservationId, ct).ConfigureAwait(false);
        var moved = new List<ChargeMoved>();
        var chargedAny = false;
        long touchedRest = 0;
        var chargedText = new List<string>();
        var freeText = new List<string>();
        var newIdOf = new Dictionary<long, long>(); // SF2B-MEALS20: old charge id → its new line, so a moved discount keeps naming the charge it reduces
        foreach (var (l, from) in plan.Lines)
        {
            var reversal = new NewCharge(from.FolioId, l.Kind, l.ServiceDate, Clip($"Moved to folio {plan.To.Letter} · {l.Label}"), -l.Amount, l.TaxBps, -l.Tax, l.ChargeId, approvalId, requestedBy, now, ExplicitFolio: true);
            var reversalId = await billing.InsertChargeAsync(tx, reversal, ct).ConfigureAwait(false);
            var ownApproval = await split.ChargeApprovalIdAsync(tx, l.ChargeId, ct).ConfigureAwait(false);
            // DEC-328 "Charge the company": the free line is reversed (above) and the night is posted on the company folio at the memo value with GST at the room slab OF THAT NIGHT, no memo on the new line
            // (from now on the night is a normal sold night for every report, counted once). "Keep the night free" (and every other line) is the identical copy with its memo, as before.
            long memoPaise = 0;
            var charged = plan.CompChoice == SplitFolioRules.CompCharge && l.Amount.Value == 0 && plan.Memos.TryGetValue(l.ChargeId, out memoPaise);
            Hcc.Domain.Tax.GstRate? slab = null;
            NewCharge? guestRest = null;
            var copy = new NewCharge(plan.To.FolioId, l.Kind, l.ServiceDate, l.Label, l.Amount, l.TaxBps, l.Tax, null, ownApproval, requestedBy, now, ExplicitFolio: true,
                AdjustsChargeId: l.AdjustsChargeId is { } named ? newIdOf.GetValueOrDefault(named, named) : null); // the reversal never carries the link
            if (charged)
            {
                var rate = new Paise(memoPaise);
                slab = await (gstRates ?? throw new InvalidOperationException("Charging a free night to a company needs the GST rate resolver.")).RoomNightAsync(tx, propertyId, l.ServiceDate, rate, ct).ConfigureAwait(false);
                var nightLabel = l.Label.Replace(" · Complimentary", string.Empty, StringComparison.Ordinal);
                copy = copy with { Label = Clip(nightLabel), Amount = rate, TaxBps = slab.Bps, Tax = GstMath.LineTax(rate, slab.Bps) };
                // DEC-333 (owner 22 Dec 2026): a company folio with a per-night cap: the night follows the cap like any other night (SF2B-CAP, DEC-303): the company up to the cap, the rest to folio A, both at the full night's slab.
                var nightCap = await split.NightCapAsync(tx, stay.ReservationId, ct).ConfigureAwait(false);
                if (nightCap is { } nc && nc.CapFolioId == plan.To.FolioId
                    && SplitFolioRules.CutNight(rate.Value, nc.CapPaise, slab.Bps, (a, bps) => GstMath.LineTax(new Paise(a), bps).Value) is { } cutN)
                {
                    copy = copy with { Label = Clip(nightLabel + " · company share"), Amount = new Paise(cutN.CapAmount), Tax = GstMath.LineTax(new Paise(cutN.CapAmount), slab.Bps) };
                    guestRest = new NewCharge(nc.PrimaryFolioId, l.Kind, l.ServiceDate, Clip(nightLabel + " · guest share"), new Paise(cutN.Remainder), slab.Bps, GstMath.LineTax(new Paise(cutN.Remainder), slab.Bps), null, ownApproval, requestedBy, now, ExplicitFolio: true);
                }
                chargedAny = true;
                chargedText.Add($"{copy.Label} charged to the company {new Paise(memoPaise)} + GST {GstMath.LineTax(rate, slab.Bps)}"
                    + (guestRest is null ? string.Empty : $" (company {copy.Amount}, guest {guestRest.Amount} on folio A)") + $" (was free, memo {new Paise(memoPaise)})");
            }
            else if (plan.IsFree((l, from))) freeText.Add($"{l.Label} kept free (memo {new Paise(plan.Memos[l.ChargeId])})");
            var newId = await billing.InsertChargeAsync(tx, copy, ct).ConfigureAwait(false);
            newIdOf[l.ChargeId] = newId;
            await split.CopyChargeCatalogueAsync(tx, l.ChargeId, newId, ct).ConfigureAwait(false); // the extra item / meal plan / quantity of the original
            await split.CopyCompanyChargedAsync(tx, l.ChargeId, newId, ct).ConfigureAwait(false); // DEC-331: a later move keeps the mark
            if (charged) await split.MarkCompanyChargedAsync(tx, newId, ct).ConfigureAwait(false);   // DEC-331: this night is a charged night, whatever happens to the record
            if (!charged) await split.CopyChargeMemoAsync(tx, l.ChargeId, newId, ct).ConfigureAwait(false); // SRV1 C: the memo value of a complimentary night (the reversal carries none: the readers skip reversed lines)
            if (charged && gstSnapshots is not null && slab is not null)
            {
                var sp = GstMath.Split(copy.Tax);
                await gstSnapshots.RecordAsync(tx, new Hcc.Application.Tax.GstChargeSnapshot(newId, slab.Category, slab.Bps, slab.Itc, copy.Tax, sp.Cgst, sp.Sgst, slab.Rule), ct).ConfigureAwait(false);
            }
            if (guestRest is not null)
            {
                var restId = await billing.InsertChargeAsync(tx, guestRest with { NightRestOfChargeId = newId }, ct).ConfigureAwait(false);
                await split.MarkCompanyChargedAsync(tx, restId, ct).ConfigureAwait(false);
                if (gstSnapshots is not null && slab is not null)
                {
                    var rs = GstMath.Split(guestRest.Tax);
                    await gstSnapshots.RecordAsync(tx, new Hcc.Application.Tax.GstChargeSnapshot(restId, slab.Category, slab.Bps, slab.Itc, guestRest.Tax, rs.Cgst, rs.Sgst, slab.Rule), ct).ConfigureAwait(false);
                }
                await tx.PublishAsync("ChargePosted", guestRest.FolioId, new { folioId = guestRest.FolioId, chargeId = restId, kind = BillingCodes.Code(l.Kind), serviceDate = l.ServiceDate, amountPaise = guestRest.Amount.Value, taxPaise = guestRest.Tax.Value }, ct).ConfigureAwait(false);
                touchedRest = guestRest.FolioId;
            }

            if (gstSnapshots is not null)
            {
                var o = await gstSnapshots.FindAsync(tx, l.ChargeId, ct).ConfigureAwait(false);
                if (o is not null)
                {
                    await gstSnapshots.RecordAsync(tx, new Hcc.Application.Tax.GstChargeSnapshot(reversalId, o.Category, o.Bps, o.Itc, -o.Tax, -o.Cgst, -o.Sgst, "Moved to folio " + plan.To.Letter + " · reversal of charge " + N(l.ChargeId)), ct).ConfigureAwait(false);
                    if (!charged) await gstSnapshots.RecordAsync(tx, new Hcc.Application.Tax.GstChargeSnapshot(newId, o.Category, o.Bps, o.Itc, o.Tax, o.Cgst, o.Sgst, o.Rule), ct).ConfigureAwait(false); // DEC-328: a charged night got its own snapshot above
                }
            }

            await split.InsertMoveAsync(tx, propertyId, stay.ReservationId, l.ChargeId, reversalId, newId, from.FolioId, plan.To.FolioId, approvalId, plan.Reason, requestedBy, approvedBy, now, ct).ConfigureAwait(false);
            // The accounting projector books each ChargePosted by its kind: the reversal carries the ORIGINAL's kind with a negative amount, so every ledger nets out.
            await tx.PublishAsync("ChargePosted", from.FolioId, new { folioId = from.FolioId, chargeId = reversalId, kind = BillingCodes.Code(l.Kind), serviceDate = l.ServiceDate, amountPaise = -l.Amount.Value, taxPaise = -l.Tax.Value }, ct).ConfigureAwait(false);
            await tx.PublishAsync("ChargePosted", plan.To.FolioId, new { folioId = plan.To.FolioId, chargeId = newId, kind = BillingCodes.Code(l.Kind), serviceDate = l.ServiceDate, amountPaise = copy.Amount.Value, taxPaise = copy.Tax.Value }, ct).ConfigureAwait(false);
            moved.Add(new ChargeMoved(l.ChargeId, reversalId, newId, from.Seq, plan.To.Seq));
        }

        foreach (var fid in plan.Lines.Select(x => x.Folio.FolioId).Append(plan.To.FolioId).Append(touchedRest).Where(f => f != 0).Distinct()) await billing.TouchFolioAsync(tx, fid, ct).ConfigureAwait(false);
        if (!chargedAny) await CompanyFolioPostingGuard.AfterAsync(split, tx, propertyId, d7, ct).ConfigureAwait(false); // D7: a move onto a company folio over its limit is refused, no override; DEC-328: a free night charged to the company is a night posting, which the limit never refuses (the high balance shows red, the credit is judged at check-out)
        await tx.AuditAsync("CHARGE_MOVED", "reservation-" + N(stay.ReservationId),
            $"{string.Join(" + ", plan.Lines.Select(x => $"{x.Line.Label} {x.Line.Amount}"))} · folio {plan.From.Letter} → {plan.To.Letter} · approval {N(approvalId)} · requested by {requestedBy}, approved by {approvedBy} · {plan.Reason}"
            + (chargedText.Count + freeText.Count > 0 ? " · complimentary: " + string.Join("; ", chargedText.Concat(freeText)) : string.Empty), ct).ConfigureAwait(false); // DEC-328: the audit says which was chosen and the amount
        return moved;
    }

    public async Task<CommandResult<MoveFolioChargeResult>> MoveAsync(CommandContext ctx, MoveFolioChargeRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        // The decision right is PERM-APR-001 (Manager, Owner): holding it, the requester approves in the same step; Reception, Cashier and the rest only file the request.
        var approves = await policy.HasAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.ApprovalDecide, null, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpMove }, req, async (tx, c) =>
        {
            var stay = await split.LockStayAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            var ids = new List<long> { req.ChargeId };
            ids.AddRange((req.AlsoMoveChargeIds ?? []).Where(x => x != req.ChargeId));
            var plan = await PlanAsync(tx, ctx.PropertyId, stay, ids, req.ToFolioSeq, req.Reason, req.CompChoice, c).ConfigureAwait(false);
            var first = plan.Lines[0].Line;
            var amount = new Paise(Math.Abs(plan.Lines.Sum(x => x.Line.Amount.Value))); // FIX10: NET (a discount that moves with its charge reduces it); no cap or role check reads it (a move is decided by a Manager or the Owner)
            // SRV1 C: a free (complimentary) night is Rs 0 and the approval table refuses an amount of 0 (CK_approval_amount, a 503 before): the approval then carries the memo value, at least one paisa
            // DEC-328: a night charged to the company carries the amount charged (the memo value of the free nights) in the approval
            if (plan.CompChoice == SplitFolioRules.CompCharge) amount = new Paise(Math.Max(1, amount.Value + plan.Lines.Where(plan.IsFree).Sum(x => plan.Memos[x.Line.ChargeId])));
            else if (amount.Value == 0) amount = new Paise(Math.Max(1, await split.MemoTotalAsync(tx, plan.Lines.Select(x => x.Line.ChargeId).ToList(), c).ConfigureAwait(false)));
            var now = Now;
            var header = await billing.LockFolioAsync(tx, plan.From.FolioId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            var existing = await billing.ApprovalsForFolioAsync(tx, plan.From.FolioId, c).ConfigureAwait(false);
            if (existing.Any(a => a.Action == AdjustmentAction.LineMove && a.TargetId == first.ChargeId && a.Status == ApprovalStatus.Pending && !ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now)))
                throw new HccException(HccErrorCode.INVALID_TRANSITION, "A move of this charge is already waiting for approval.");
            var (approvalId, approvalVersion) = await billing.InsertApprovalAsync(tx, new NewApproval(ctx.PropertyId, AdjustmentAction.LineMove, plan.From.FolioId, null, "charge", first.ChargeId,
                amount, header.Version, null, null, plan.Reason, ctx.PrincipalId, now, now + ApprovalRules.TimeToLive), c).ConfigureAwait(false);
            await split.InsertMoveRequestAsync(tx, approvalId, plan.To.FolioId, ids.Skip(1).ToList(), plan.CompChoice, c).ConfigureAwait(false);
            if (!approves)
            {
                await tx.AuditAsync("CHARGE_MOVE_REQUESTED", "approval-" + N(approvalId), $"{first.Label} {first.Amount} · folio {plan.From.Letter} → {plan.To.Letter} · {plan.Reason}"
                    + (plan.CompChoice is null ? string.Empty : plan.CompChoice == SplitFolioRules.CompCharge ? $" · complimentary night: charge the company {amount} + GST" : " · complimentary night: keep the night free"), c).ConfigureAwait(false);
                await tx.PublishAsync("ApprovalRequested", approvalId, new { approvalId, action = "line-move", folioId = plan.From.FolioId, amountPaise = amount.Value }, c).ConfigureAwait(false);
                return new MoveFolioChargeResult("PendingApproval", approvalId, []);
            }

            var moved = await ApplyAsync(tx, ctx.PropertyId, stay, plan, approvalId, ctx.PrincipalId, ctx.PrincipalId, c).ConfigureAwait(false);
            // Same-step approval by the requester: the table forbids deciding one's own request (CK_approval_sod_decide), so decided_by stays empty and the move is
            // recorded as executed by the Manager / Owner (bill.charge_move.approved_by = the caller; the audit line says so).
            await billing.UpdateApprovalAsync(tx, approvalId, approvalVersion, new ApprovalChange(ApprovalStatus.Executed, null, now, "Approved in the same step by the requester (Manager / Owner)", ctx.PrincipalId, now, moved[0].NewChargeId), c).ConfigureAwait(false);
            return new MoveFolioChargeResult("Moved", approvalId, moved);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Decides a pending 'line-move' approval inside the DecideApproval transaction (<see cref="ILfApprovalDecisions"/>).</summary>
    public async Task<ApprovalResult> DecideAsync(ICommandTransaction tx, Caller caller, ApprovalRow peek, bool approve, string reason, string expectedVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(peek);
        // Lock order as MoveAsync: the stay (its folios) first, then the folio, then the approval.
        var folioPeek = await billing.ReadFolioAsync(peek.FolioId!.Value, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        var stay = await split.LockStayAsync(tx, caller.PropertyId, folioPeek.Header.ReservationId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
        var f = await billing.LockFolioAsync(tx, peek.FolioId!.Value, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        var a = (await billing.LockApprovalAsync(tx, peek.ApprovalId, ct).ConfigureAwait(false))!;
        BillingService.EnsureVersion(a.Version, expectedVersion, "The approval request");
        var now = Now;
        var expired = ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now);
        if (a.Status != ApprovalStatus.Pending) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This request is no longer pending.");
        if (a.RequestedBy == caller.PrincipalId) throw new HccException(HccErrorCode.FORBIDDEN, "You cannot decide your own request (PERM-SOD-001).");
        await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.ApprovalDecide, ct: ct).ConfigureAwait(false);
        if (!approve || expired)
        {
            if (approve) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This request expired (24 hours). Dismiss it and request again.");
            var status = expired ? ApprovalStatus.Expired : ApprovalStatus.Rejected;
            var v = await billing.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(status, caller.PrincipalId, now, reason, null, null, null), ct).ConfigureAwait(false);
            await tx.AuditAsync("APPROVAL_DECIDED", "approval-" + N(a.ApprovalId), $"line-move · {status}" + (reason.Length > 0 ? " · " + reason : ""), ct).ConfigureAwait(false);
            return new ApprovalResult(a.ApprovalId, "line-move", status.ToString(), a.Amount.Value, v, null, f.Version, null);
        }

        if (a.TargetVersion != f.Version) throw new HccException(HccErrorCode.STALE_VERSION, "The folio changed after this request. Reject it and request again.");
        var req = await split.MoveRequestAsync(tx, a.ApprovalId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "The move request is missing.");
        var toSeq = stay.Snapshot.Folios.FirstOrDefault(x => x.FolioId == req.ToFolioId)?.Seq ?? throw SplitFolioRules.Refuse(HccErrorCode.NOT_FOUND, SplitFolioRules.FolioUnknown, "The folio to move to is no longer on this stay.");
        var ids = new List<long> { a.TargetId };
        ids.AddRange(req.AlsoChargeIds);
        var plan = await PlanAsync(tx, caller.PropertyId, stay, ids, toSeq, a.Reason, req.CompChoice, ct).ConfigureAwait(false); // every rule again: the stay may have changed since the request
        var moved = await ApplyAsync(tx, caller.PropertyId, stay, plan, a.ApprovalId, a.RequestedBy, caller.PrincipalId, ct).ConfigureAwait(false);
        var newVersion = await billing.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(ApprovalStatus.Executed, caller.PrincipalId, now, reason, caller.PrincipalId, now, moved[0].NewChargeId), ct).ConfigureAwait(false);
        await tx.AuditAsync("APPROVAL_DECIDED", "approval-" + N(a.ApprovalId), $"line-move · approved · moved {moved.Count} charge(s)", ct).ConfigureAwait(false);
        await tx.PublishAsync("ApprovalDecided", a.ApprovalId, new { approvalId = a.ApprovalId, action = "line-move", status = "Executed", folioId = f.FolioId }, ct).ConfigureAwait(false);
        var fv = (await billing.LockFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false))!.Version;
        return new ApprovalResult(a.ApprovalId, "line-move", nameof(ApprovalStatus.Executed), a.Amount.Value, newVersion, moved[0].NewChargeId, fv, null);
    }
}
// /SF2B-MOVE
