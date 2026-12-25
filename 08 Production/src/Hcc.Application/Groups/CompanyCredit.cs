using System.Globalization;
using Hcc.Application.Access;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Contracts.Accounting;
using Hcc.Contracts.Groups;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Application.Groups;

/// <summary>A company-credit receipt attributed to the company (checkout to company credit): the stay's balance the company owes.</summary>
/// <param name="InvoiceNo">F8E-R8: the tax invoice of the folio the receipt sits on (the company folio of a split stay), null before one is issued.</param>
public sealed record CompanyCreditReceiptRow(long ReceiptId, long ReservationId, string PublicNo, DateOnly BusinessDate, Paise Amount, string? InvoiceNo = null);

/// <summary>Money received from the company against its company-credit receivable (<c>grp.company_payment</c>). ACC-2 tds: <paramref name="Tds"/> = TDS
/// the company deducted (<c>tds_paise</c>, migration 4242); Amount + Tds settle the receivable.</summary>
public sealed record CompanyPaymentRow(long PaymentId, DateOnly BusinessDate, string Tender, string Reference, string? InvoiceNo, Paise Amount, int PrincipalId,
    DateTime RecordedUtc, Paise Tds = default)
{
    /// <summary>What the payment settles: the money received plus the TDS deducted.</summary>
    public Paise Settled => Amount + Tds;
}

/// <summary>
/// A live reservation billed to the company: its posted lines, what the guest paid (payments − refunds), the company credit already moved off its
/// folio (to the company's receivable, or a group master's transfer) and the agreed nights (P2 snapshot: rate + GST rate).
/// </summary>
public sealed record CompanyStayRow(long ReservationId, string PublicNo, string Guest, string Status, IReadOnlyList<PostedLine> Lines, Paise GuestPaid,
    Paise CompanyCredit, IReadOnlyList<(DateOnly Night, Paise Rate, int Bps)> Agreed, IReadOnlyList<CompanyPlanNight>? PlanNights = null);

/// <summary>
/// SF2B-ESTIMATE: one unposted night of a split stay whose meal-plan line belongs to THIS company folio (a separate plan while the folio holds <c>extras</c>, a bundled plan while it
/// holds <c>room</c>). <paramref name="AddOnPaise"/> = the plan's dated price per head, <paramref name="Guests"/> = max(1, adults + children), <paramref name="NightRatePaise"/> = the
/// agreed night's rate (the basis of the composite slab of a bundled plan).
/// </summary>
public sealed record CompanyPlanNight(DateOnly Night, long AddOnPaise, int Guests, bool Bundled, long NightRatePaise);

/// <summary>
/// DEC-335: a live member of an open group master billed to a company. <paramref name="ToGuest"/> = the reservation is billed to THIS company itself, so
/// what the master does not carry is this company's too. <paramref name="RoomOnPrimary"/> / <paramref name="ExtrasOnPrimary"/>: the split-folio route of
/// the category is folio A (only folio A reaches the master); <paramref name="RoomCap"/> = the per-night cap of a capped folio the room is routed to
/// (the part above it lands on folio A). Agreed nights and plan lines: unposted ones only, as for a company stay.
/// </summary>
public sealed record CompanyMemberRow(long ReservationId, long GroupId, bool ToGuest, bool RoomOnPrimary, Paise? RoomCap, bool ExtrasOnPrimary,
    IReadOnlyList<(DateOnly Night, Paise Rate, int Bps)> Agreed, IReadOnlyList<CompanyPlanNight> PlanNights);

/// <summary>Everything the exposure of one company needs, read in one batch (inside the command transaction or on the store's own connection).</summary>
public sealed record CompanyCreditFacts(DateOnly BusinessDate, IReadOnlyList<CompanyCreditReceiptRow> Credits, IReadOnlyList<CompanyPaymentRow> Payments,
    IReadOnlyList<CompanyStayRow> Stays, IReadOnlyList<long> GroupIds, IReadOnlyList<CompanyMemberRow>? Members = null);

public sealed record NewCompanyPayment(long CompanyId, DateOnly BusinessDate, string Tender, string Reference, string? InvoiceNo, Paise Amount, int PrincipalId,
    DateTime RecordedUtc, Paise Tds = default);

/// <summary>SQL adapter: Hcc.Infrastructure.SqlServer/Groups/SqlCompanyCreditStore (migration 3500).</summary>
public interface ICompanyCreditStore
{
    /// <summary>
    /// The company's receivable rows, its payments, its live stays (Held / Confirmed / InHouse reservations with <c>company_id</c> = the company that are
    /// not members of an open group master billed to a company), its open group masters and (DEC-335) the live members of company-billed masters that
    /// add to its exposure.
    /// </summary>
    Task<CompanyCreditFacts> LoadAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default);

    Task<long> InsertPaymentAsync(ICommandTransaction tx, NewCompanyPayment payment, CancellationToken ct = default);

    /// <summary>DEC-335: the open group master of a block billed to a company account, or null.</summary>
    Task<(long GroupId, long CompanyId)?> BlockCompanyAsync(ICommandTransaction tx, int propertyId, long groupBlockId, CancellationToken ct = default);

    /// <summary>FIX10: <see cref="ICompanyCreditGuard.BilledAsync"/>; the same three ways <c>FactsSql</c> counts a reservation.</summary>
    Task<IReadOnlyList<BilledCompany>> BilledAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default);

    /// <summary>DEC-335: <see cref="ICompanyCreditGuard.BilledManyAsync"/>, one query for all the reservations.</summary>
    Task<IReadOnlyList<BilledCompany>> BilledManyAsync(ICommandTransaction tx, int propertyId, IReadOnlyCollection<long> reservationIds, CancellationToken ct = default);
}

/// <summary>
/// DEC-076 port for the modules that bill to a company account (Reservations: booking guarantee; Billing: company credit at checkout; Groups:
/// charge routing to a company-billed master). Lock the company first, compute the exposure, apply <see cref="CompanyCreditRules"/>.
/// </summary>
public interface ICompanyCreditGuard
{
    /// <summary>The company account of the property under UPDLOCK + HOLDLOCK (serializes the credit decisions of one company); NOT_FOUND when absent.</summary>
    Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default);

    Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default);

    /// <summary>DEC-335: the open group master of a block billed to a company account (a pickup adds its nights to that company's exposure), or null.</summary>
    Task<(long GroupId, long CompanyId)?> BlockCompanyAsync(ICommandTransaction tx, int propertyId, long groupBlockId, CancellationToken ct = default)
        => Task.FromResult<(long GroupId, long CompanyId)?>(null); // stand-in guards of module tests know no group masters

    /// <summary>FIX10: every company whose exposure holds this reservation, in company-id order (the lock order of <c>CompanyFolioPostingGuard</c>). Test doubles that bill nothing keep the empty list.</summary>
    Task<IReadOnlyList<BilledCompany>> BilledAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<BilledCompany>>([]);

    /// <summary>DEC-335: <see cref="BilledAsync"/> for several reservations (a group rule change), in company-id order.</summary>
    Task<IReadOnlyList<BilledCompany>> BilledManyAsync(ICommandTransaction tx, int propertyId, IReadOnlyCollection<long> reservationIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<BilledCompany>>([]);
}

/// <summary>A company that carries a reservation: <c>Kind</c> "stay" (its own company or a company folio; SubjectId = the reservation) or "group" (the master it is a member of; SubjectId = the group).</summary>
public sealed record BilledCompany(long CompanyId, string Kind, long SubjectId);

/// <summary>A billed company and its exposure before a change (<see cref="CompanyCreditCheck.WatchAsync"/>).</summary>
public sealed record CompanyWatch(CompanyRow Company, CompanyExposure Before, string Kind, long SubjectId);

/// <summary>
/// Company credit (DEC-076, audit A03a-05): the exposure of a company account (<see cref="CompanyExposure"/> defines it), the guard the billing
/// modules call before billing more to the company, and <c>RecordCompanyPayment</c> — money received from the company against its company-credit
/// receivable (PERM-GRP-005, non-cash like the group master folio, never more than the receivable), which frees credit. Every command goes through
/// <see cref="ICommandRunner"/> (Idempotency-Key, audit, outbox: <c>CompanyPaymentRecorded</c>, booked by accounting as Dr tender · Cr company receivables).
/// </summary>
public sealed class CompanyCredit(ICommandRunner runner, ICompanyStore companies, ICompanyCreditStore store, IGroupStore groups, IAccessPolicy policy,
    TimeProvider clock, IBusinessDayGuard? days = null, MoneyMasters.IPaymentMethodSource? methods = null, IGstRateResolver? gst = null) : ICompanyCreditGuard
{
    public const string OpPayment = "RecordCompanyPayment";

    public async Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default)
        => await companies.LockAsync(tx, propertyId, companyId, ct).ConfigureAwait(false) ?? throw GroupCommands.NotFound("Company account not found.");

    public async Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default)
        => await ComputeAsync(tx, propertyId, await store.LoadAsync(tx, propertyId, companyId, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    public Task<(long GroupId, long CompanyId)?> BlockCompanyAsync(ICommandTransaction tx, int propertyId, long groupBlockId, CancellationToken ct = default)
        => store.BlockCompanyAsync(tx, propertyId, groupBlockId, ct);

    public Task<IReadOnlyList<BilledCompany>> BilledAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default)
        => store.BilledAsync(tx, propertyId, reservationId, ct);

    public Task<IReadOnlyList<BilledCompany>> BilledManyAsync(ICommandTransaction tx, int propertyId, IReadOnlyCollection<long> reservationIds, CancellationToken ct = default)
        => store.BilledManyAsync(tx, propertyId, reservationIds, ct);

    private async Task<CompanyExposure> ComputeAsync(ICommandTransaction? tx, int propertyId, CompanyCreditFacts f, CancellationToken ct)
    {
        var items = new List<CompanyExposureItem>();
        var rates = gst?.ForOneCheck(); // the GST master is read once per check, not once per unposted night
        var receivable = Paise.Zero;
        foreach (var r in f.Credits)
        {
            items.Add(new CompanyExposureItem("receivable", r.ReceiptId, r.PublicNo, r.Amount));
            receivable += r.Amount;
        }

        foreach (var p in f.Payments)
        {
            items.Add(new CompanyExposureItem("payment", p.PaymentId, p.InvoiceNo ?? p.Reference, -p.Settled)); // ACC-2 tds: the TDS deducted settles too
            receivable -= p.Settled;
        }

        var stays = Paise.Zero;
        foreach (var s in f.Stays)
        {
            var (agreed, plan) = await WithPlanAsync(rates, tx, propertyId, s.Agreed, s.PlanNights, ct).ConfigureAwait(false);
            var e = GroupEstimate.Exposure(s.Status, s.Lines, agreed, s.GuestPaid + s.CompanyCredit, plan?.Select(p => (p.Night, p.Net, p.Tax)).ToList());
            items.Add(new CompanyExposureItem("stay", s.ReservationId, s.PublicNo, e));
            stays += e;
        }

        var masters = Paise.Zero;
        var memberMaster = new Dictionary<long, Paise>();
        var members = f.Members ?? [];
        foreach (var id in f.GroupIds.Union(members.Select(m => m.GroupId)).Order())
        {
            var snapshot = await groups.LoadAsync(tx, propertyId, id, ct).ConfigureAwait(false);
            if (snapshot is null) continue;
            var ledger = GroupLedger.Build(snapshot);
            var ours = f.GroupIds.Contains(id); // the master is billed to THIS company
            var committed = Paise.Zero;
            foreach (var row in members.Where(m => m.GroupId == id).OrderBy(m => m.ReservationId))
            {
                var lm = ledger.Members.FirstOrDefault(x => x.Member.ReservationId == row.ReservationId);
                if (lm is null) continue;
                var (agreed, plan) = await WithPlanAsync(rates, tx, propertyId, row.Agreed, row.PlanNights, ct).ConfigureAwait(false);
                var all = snapshot.Charges.Where(c => c.ReservationId == row.ReservationId).Select(c => c.Line).ToList();
                var posted = all.Where(l => l.Kind == ChargeKind.Room).Select(l => l.ServiceDate).ToHashSet(); // a posted night (also a reversed one) is never counted again as agreed
                var split = GroupCommitment.Unposted(snapshot.Rules, row.ReservationId, agreed.Where(n => !posted.Contains(n.Night)).ToList(), plan ?? [],
                    row.RoomOnPrimary, row.RoomCap, row.ExtrasOnPrimary);
                // what routing will send to the master for the lines already posted but not routed yet (ledger preview), plus the unposted nights' master share
                var routed = lm.Lines.Where(l => l.Routed).Aggregate(Paise.Zero, (a, l) => a + l.Shares.Master);
                var toMaster = lm.MasterShare - routed + split.Master;
                if (ours) committed += toMaster;
                if (!row.ToGuest) continue;
                if (ours) memberMaster[row.ReservationId] = lm.MasterShare - lm.Transferred; // what is still in the folio balance (audit F1)
                var total = all.Aggregate(split.Total, (a, l) => a + l.Amount + l.Tax);
                var own = total - lm.MasterShare - split.Master - GuestPaid(snapshot, row.ReservationId);
                if (own < Paise.Zero) own = Paise.Zero;
                items.Add(new CompanyExposureItem("stay", row.ReservationId, lm.Member.PublicNo, own));
                stays += own;
            }

            if (!ours) continue;
            var e = MasterExposure(snapshot, committed, ledger);
            items.Add(new CompanyExposureItem("group", id, snapshot.Group.Code, e));
            masters += e;
        }

        return new CompanyExposure(receivable < Paise.Zero ? Paise.Zero : receivable, stays, masters, items, memberMaster);
    }

    /// <summary>What a member paid towards its own share: payments − refunds, and company credit already on a company's receivable (a transfer to the master is master money).</summary>
    private static Paise GuestPaid(GroupSnapshot s, long reservationId)
    {
        var transfers = s.Entries.Where(e => e.Kind == "transfer" && e.FolioReceiptId is not null).Select(e => e.FolioReceiptId!.Value).ToHashSet();
        return s.Receipts.Where(r => r.ReservationId == reservationId).Select(r => r.Receipt).Aggregate(Paise.Zero, (a, r) => r.Kind switch
        {
            ReceiptKind.Payment => a + r.Amount,
            ReceiptKind.Refund => a - r.Amount,
            ReceiptKind.CompanyCredit when !transfers.Contains(r.ReceiptId) => a + r.Amount,
            _ => a,
        });
    }

    /// <summary>
    /// SF2B-ESTIMATE: the unposted nights' plan lines of a company folio, priced as they will be posted (<c>PostMealPlanNights</c>): a separate plan = add-on × heads + tax at the food rate of the
    /// night; a bundled plan = add-on × heads + tax at the room slab of (night rate + add-on), and the night itself takes that slab too. Without a GST resolver (test wiring) nothing is added.
    /// </summary>
    private static async Task<(IReadOnlyList<(DateOnly Night, Paise Rate, int Bps)> Agreed, IReadOnlyList<(DateOnly Night, Paise Net, Paise Tax, bool Bundled)>? Plan)> WithPlanAsync(IGstRateResolver? gst, ICommandTransaction? tx,
        int propertyId, IReadOnlyList<(DateOnly Night, Paise Rate, int Bps)> nights, IReadOnlyList<CompanyPlanNight>? planNights, CancellationToken ct)
    {
        if (gst is null || planNights is not { Count: > 0 } plan) return (nights, null);
        var agreed = nights.ToList();
        var lines = new List<(DateOnly, Paise, Paise, bool)>();
        foreach (var n in plan)
        {
            var amount = new Paise(checked(n.AddOnPaise * n.Guests));
            if (amount <= Paise.Zero) continue;
            int bps;
            if (n.Bundled)
            {
                bps = (await gst.RoomNightAsync(tx, propertyId, n.Night, new Paise(n.NightRatePaise) + amount, ct).ConfigureAwait(false)).Bps;
                var i = agreed.FindIndex(a => a.Night == n.Night);
                if (i >= 0) agreed[i] = (agreed[i].Night, agreed[i].Rate, bps);
            }
            else bps = (await gst.ChargeAsync(tx, propertyId, n.Night, GstCategory.Food, ct).ConfigureAwait(false)).Bps;
            lines.Add((n.Night, amount, GstMath.LineTax(amount, bps), n.Bundled));
        }

        return (agreed, lines);
    }

    /// <summary>
    /// A group master's exposure: member lines already routed to the master + <paramref name="committed"/> (DEC-335: the live members' master share of posted
    /// lines not routed yet and of the agreed nights not posted yet) + attrition with GST − master receipts; never below 0.
    /// </summary>
    public static Paise MasterExposure(GroupSnapshot snapshot, Paise committed = default, GroupLedger? built = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var ledger = built ?? GroupLedger.Build(snapshot);
        var routed = ledger.Members.SelectMany(m => m.Lines).Where(l => l.Routed).Aggregate(Paise.Zero, (a, l) => a + l.Shares.Master);
        var attrition = snapshot.Entries.Where(e => e.Kind == "attrition").Aggregate(Paise.Zero, (a, e) => a + e.Amount + (e.Tax ?? Paise.Zero));
        var owed = routed + committed + attrition - ledger.Master.Received;
        return owed < Paise.Zero ? Paise.Zero : owed;
    }

    public async Task<CommandResult<CompanyPaymentResult>> RecordPaymentAsync(CommandContext ctx, RecordCompanyPaymentRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        var amount = Paise.FromWire(req.AmountPaise).EnsureReceiptAmount();
        var reference = GroupText.Optional(req.Reference, 120) ?? string.Empty;
        // AF2-PAYMETHODS: the method comes from the Payment methods master (front desk; defaults without one): unknown, retired (MASTER_RETIRED) and
        // reference-less methods are refused; a method that settles to a till (drawer cash, whatever its name) is not a company payment.
        var picked = Hcc.Domain.MoneyMasters.PaymentMethodBook.Pick(methods is null ? null : await methods.MethodsAsync(null, ctx.PropertyId, ct).ConfigureAwait(false),
            req.Tender, Hcc.Contracts.MoneyMasters.MoneyMasterValues.FrontDesk, reference);
        var tender = picked.Name;
        if (picked.SettlesToTill)
            throw HccException.Validation("A company pays by UPI, card or bank transfer (a cheque is recorded as a bank transfer). Take cash on a guest folio in a cashier shift.");
        var invoiceNo = GroupText.Optional(req.InvoiceNo, 16)?.ToUpperInvariant();
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, GroupPermissions.Payment, AccessScopes.Any, ct: ct).ConfigureAwait(false);
        // ACC-2 tds (contract §4 A9): TDS the company deducted; amount + tds settle the receivable (Dr 1360 TDS receivable).
        var tds = Paise.FromWire(req.TdsPaise);
        if (Hcc.Domain.Accounting.TdsCalculator.ReceivableProblem(amount.Value, tds.Value) is { } tdsProblem) throw HccException.Validation(tdsProblem);
        return await runner.RunAsync(ctx, req, async (tx, c) =>
        {
            if (days is not null) await days.EnsureBusinessDayOpenAsync(tx, ctx.PropertyId, c).ConfigureAwait(false); // DAY_CLOSED (P6)
            var co = await LockAsync(tx, ctx.PropertyId, req.CompanyId, c).ConfigureAwait(false);
            var facts = await store.LoadAsync(tx, ctx.PropertyId, co.CompanyId, c).ConfigureAwait(false);
            if (days is not null) await days.EnsureCashBookOpenAsync(tx, ctx.PropertyId, facts.BusinessDate, "a company payment", c).ConfigureAwait(false); // DEC-065
            var before = await ComputeAsync(tx, ctx.PropertyId, facts, c).ConfigureAwait(false);
            if (before.Receivable <= Paise.Zero) throw GroupCommands.Invalid($"{co.Name} owes nothing on company credit.");
            if (amount + tds > before.Receivable)
                throw HccException.Validation(tds > Paise.Zero
                    ? $"Payment {amount} + TDS {tds} cannot exceed what {co.Name} owes on company credit ({before.Receivable})."
                    : $"Payment cannot exceed what {co.Name} owes on company credit ({before.Receivable}).");
            var id = await store.InsertPaymentAsync(tx, new NewCompanyPayment(co.CompanyId, facts.BusinessDate, tender, reference, invoiceNo, amount, ctx.PrincipalId,
                clock.GetUtcNow().UtcDateTime, tds), c).ConfigureAwait(false);
            var receivable = before.Receivable - amount - tds;
            var used = before.Total - amount - tds;
            var limit = new Paise(co.CreditLimitPaise);
            await tx.AuditAsync("COMPANY_PAYMENT_RECORDED", Target(co.CompanyId), $"{co.Name} · {tender} · {amount} · ref {reference}"
                + (invoiceNo is null ? "" : " · invoice " + invoiceNo) + (tds > Paise.Zero ? $" · TDS {tds} deducted (receivable 1360)" : "")
                + $" · receivable {before.Receivable} → {receivable} · manual entry, not verified", c).ConfigureAwait(false);
            await tx.PublishAsync(AccountingEvents.CompanyPaymentRecorded, co.CompanyId,
                new CompanyPaymentRecordedEvent(co.CompanyId, id, facts.BusinessDate, tender, amount.Value, reference, co.Name, tds.Value), c).ConfigureAwait(false);
            return new CompanyPaymentResult(co.CompanyId, id, amount.Value, facts.BusinessDate, receivable.Value, used.Value, CompanyCreditRules.Remaining(limit, used).Value,
                tds.Value);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>The credit figures of one company (GET /groups/companies carries them per company for PERM-GRP-004 holders).</summary>
    public static CompanyCreditView View(long companyId, long limitPaise, CompanyExposure e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var limit = new Paise(limitPaise);
        return new CompanyCreditView(companyId, limitPaise, e.Total.Value, e.Receivable.Value, e.OpenStays.Value, e.GroupMasters.Value,
            CompanyCreditRules.Remaining(limit, e.Total).Value, e.Items.Select(i => new CompanyCreditItemView(i.Kind, i.Id, i.Reference, i.Amount.Value)).ToList());
    }

    /// <summary>One company's credit picture and its payments (newest first), from one read.</summary>
    public async Task<(CompanyCreditView Credit, IReadOnlyList<CompanyPaymentView> Payments)> PictureAsync(int propertyId, CompanyRow company, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(company);
        var facts = await store.LoadAsync(null, propertyId, company.CompanyId, ct).ConfigureAwait(false);
        var e = await ComputeAsync(null, propertyId, facts, ct).ConfigureAwait(false);
        return (View(company.CompanyId, company.CreditLimitPaise, e), facts.Payments.OrderByDescending(p => p.PaymentId)
            .Select(p => new CompanyPaymentView(p.PaymentId, company.CompanyId, p.BusinessDate, p.Tender, p.Reference, p.InvoiceNo, p.Amount.Value, p.PrincipalId, p.RecordedUtc,
                p.Tds.Value))
            .ToList());
    }

    private static string Target(long id) => "company:" + id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The DEC-076 checks the billing modules run, all on one company row lock: <see cref="NewAsync"/> (a booking or group line billed to the
/// company for the first time), <see cref="ChangeAsync"/> (something already billed to it changed) and <see cref="CreditAsync"/> (a stay's balance
/// put on company credit). Refusals are INVALID_TRANSITION with details.reason = CREDIT_LIMIT and the limit, used, remaining and needed figures.
/// </summary>
public static class CompanyCreditCheck
{
    /// <summary>After the write: the subject (stay or group) must fit beside everything else billed to the company.</summary>
    public static async Task NewAsync(ICompanyCreditGuard guard, ICommandTransaction tx, CompanyRow company, string kind, long subjectId, string what, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(company);
        if (!company.Active) throw Hcc.Domain.Masters.MastersRules.Fail(Hcc.Contracts.Masters.MasterReasons.Retired, $"{company.Name} is retired — choose an active company account."); // ACC-2 flows (contract §8)
        var after = await guard.ExposureAsync(tx, company.PropertyId, company.CompanyId, ct).ConfigureAwait(false);
        var subject = after.Of(kind, subjectId);
        CompanyCreditRules.Ensure(company.CompanyId, company.Name, new Paise(company.CreditLimitPaise), after.Total - subject, subject, what);
    }

    /// <summary>After the write, with the exposure read before it: refused only when the change raises the exposure beyond the limit.</summary>
    public static async Task ChangeAsync(ICompanyCreditGuard guard, ICommandTransaction tx, CompanyRow company, CompanyExposure before, string kind, long subjectId,
        string what, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(before);
        var after = await guard.ExposureAsync(tx, company.PropertyId, company.CompanyId, ct).ConfigureAwait(false);
        CompanyCreditRules.EnsureChange(company.CompanyId, company.Name, new Paise(company.CreditLimitPaise), before.Total, after.Total, after.Of(kind, subjectId), what);
    }

    /// <summary>
    /// FIX10 (in-house rate increase): call BEFORE the change. Locks every company that carries the reservation and reads its exposure; <paramref name="except"/> are companies another
    /// guard of the same command already watches (the company folios of <c>CompanyFolioPostingGuard</c>), so each company is checked once.
    /// </summary>
    public static async Task<IReadOnlyList<CompanyWatch>> WatchAsync(ICompanyCreditGuard guard, ICommandTransaction tx, int propertyId, long reservationId, IReadOnlyCollection<long>? except, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(guard);
        return await WatchBilledAsync(guard, tx, propertyId, await guard.BilledAsync(tx, propertyId, reservationId, ct).ConfigureAwait(false), except, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// DEC-335: <see cref="WatchAsync"/> for companies already listed (a group command: the master's company and the own companies of the affected members). Every company is
    /// locked before the first exposure is read, in company-id order, and watched once.
    /// </summary>
    public static async Task<IReadOnlyList<CompanyWatch>> WatchBilledAsync(ICompanyCreditGuard guard, ICommandTransaction tx, int propertyId, IReadOnlyCollection<BilledCompany> billed,
        IReadOnlyCollection<long>? except, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(billed);
        var locked = new List<(CompanyRow Company, BilledCompany Billed)>();
        foreach (var b in billed.Where(b => except?.Contains(b.CompanyId) != true).DistinctBy(b => b.CompanyId).OrderBy(b => b.CompanyId))
            locked.Add((await guard.LockAsync(tx, propertyId, b.CompanyId, ct).ConfigureAwait(false), b));
        var watches = new List<CompanyWatch>();
        foreach (var (co, b) in locked)
            watches.Add(new CompanyWatch(co, await guard.ExposureAsync(tx, propertyId, b.CompanyId, ct).ConfigureAwait(false), b.Kind, b.SubjectId));
        return watches;
    }

    /// <summary>FIX10: call AFTER the change; each watched company is refused when the change raised its exposure beyond its limit.</summary>
    public static async Task EnsureWatchedAsync(ICompanyCreditGuard guard, ICommandTransaction tx, IReadOnlyList<CompanyWatch> watches, string what, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(watches);
        foreach (var w in watches)
            await ChangeAsync(guard, tx, w.Company, w.Before, w.Kind, w.SubjectId, what, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Company credit for a stay billed to the company: <paramref name="amount"/> (the folio balance) must fit beside the rest of the company's
    /// exposure (the stay itself excluded, since its balance is what moves to the receivable).
    /// </summary>
    public static async Task CreditAsync(ICompanyCreditGuard guard, ICommandTransaction tx, int propertyId, long companyId, long reservationId, Paise amount,
        CancellationToken ct, string what = "stay on company credit")
    {
        ArgumentNullException.ThrowIfNull(guard);
        var co = await guard.LockAsync(tx, propertyId, companyId, ct).ConfigureAwait(false);
        var e = await guard.ExposureAsync(tx, propertyId, companyId, ct).ConfigureAwait(false);
        CompanyCreditRules.Ensure(co.CompanyId, co.Name, new Paise(co.CreditLimitPaise), e.Total - e.Of("stay", reservationId) - e.MasterShareOf(reservationId), amount, what); // SF2B-TWOCO: `what` = "split folio" for a company folio (the prototype's words)
    }
}
