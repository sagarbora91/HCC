using System.Data;
using Hcc.Application.Accounting;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Billing;
using Hcc.Application.MoneyMasters;
using Hcc.Domain.Errors;
using Hcc.Contracts.MoneyMasters;
using Hcc.Domain.MoneyMasters;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Tax;
using Hcc.Reporting.Reports.P2B;
using static Hcc.Billing.Tests.Harness.Assertions;

namespace Hcc.Billing.Tests.Sql;

/// <summary>
/// [SF3-B1] "Correct payment type" (owner 2 Dec 2026, RPQ-3; SF3-CONTRACT section 7 B1). Golden: Day D receipts on one stay, Rs 5,000.00 Cash and Rs 2,000.00 Card; the Cash receipt is
/// corrected to UPI (reason "paid by UPI, entered as cash") and approved by the Manager. Receipts total 7,000.00 and the folio figures do not change, the receipt row is kept as entered,
/// the books read Cash 0.00 / UPI 5,000.00 / Card 2,000.00 (pay.receipt_books), the shift's cash movements net the 5,000.00 away, one record names who asked and who approved.
/// The reason codes and the words are those of the prototype (03 Prototype/tests/stream-sf3-paycorrect.mjs pins the same literal strings).
/// </summary>
[Trait("Category", "Sql")]
public class PaymentCorrectionSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Why = "paid by UPI, entered as cash";

    /// <summary>A day hook that reports one chosen date as locked (the accounting day lock of the real hook).</summary>
    private sealed class LockedDay(DateOnly locked) : IAccountingDayHooks
    {
        public Task<bool> IsLockedAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct) => Task.FromResult(date == locked);

        public Task<bool> WasExportedToTallyAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct) => Task.FromResult(false);

        public Task MarkChangedForTallyAsync(ICommandTransaction tx, int propertyId, DateOnly date, long reopenId, string reason, DateTime nowUtc, CancellationToken ct) => Task.CompletedTask;
    }

    /// <summary>The default method list plus a second drawer method ("Petty cash", settles to the till like Cash) for the cash-to-cash case.</summary>
    private sealed class TwoCashMethods : IPaymentMethodSource
    {
        public Task<IReadOnlyList<TenderMethod>> MethodsAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TenderMethod>>([.. PaymentMethodBook.Defaults, new TenderMethod("PETTY", "Petty cash", MoneyMasterValues.Cash, true, false, true, true, true, true, "1001")]);
    }

    private sealed record Rig(PaymentTypeCorrectionService Svc, BillingService Billing);

    private Rig NewRig(IAccountingDayHooks? hooks = null, IPaymentMethodSource? methods = null)
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var svc = new PaymentTypeCorrectionService(db.Runner, db.Policy, billingStore, new SqlReceiptMethodChangeStore(), db.Clock, methods, dayHooks: hooks);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, methods: methods, lf: new LfApprovalDecisions([svc]));
        return new Rig(svc, billing);
    }

    private CommandContext Ctx(int who) => new(db.PropertyId, who, PaymentTypeCorrectionService.Op, BillingDb.Key());

    private static CorrectPaymentTypeRequest Req(long receipt, string tender = "UPI", string reason = Why, string? reference = "UPI-REF-77", int? till = null) => new(receipt, tender, reason, reference, till);

    private static async Task<string> ReasonOf(Func<Task> f) => (await Assert.ThrowsAsync<HccException>(f)).Details!["reason"].GetString()!;

    private async Task<(long Folio, long Cash, long Card, int Till, long Shift)> StayAsync(long cash = 500_000)
    {
        var (_, folio) = await db.NewFolioAsync();
        var (till, shift) = await db.OpenTillAsync(0);
        var c = (await db.PayAsync(folio, cash, "Cash", till: till)).Value.ReceiptId;
        var k = (await db.PayAsync(folio, 200_000, "Card")).Value.ReceiptId;
        return (folio, c, k, till, shift.ShiftId);
    }

    private Task<long> ByMethodAsync(long folio, string method) => db.LongAsync("SELECT ISNULL(SUM(amount_paise), 0) FROM pay.receipt_books WHERE folio_id = @f AND method = @m AND kind IN ('payment','deposit');",
        ("@f", SqlDbType.BigInt, folio), ("@m", SqlDbType.NVarChar, method));

    private Task<long> CashMovementsAsync(long shift) => db.LongAsync("SELECT ISNULL(SUM(amount_paise), 0) FROM pay.cash_movement WHERE shift_id = @s;", ("@s", SqlDbType.BigInt, shift));

    private Task<long> ChangesAsync(long receipt) => db.LongAsync("SELECT COUNT(*) FROM bill.receipt_method_change WHERE receipt_id = @r;", ("@r", SqlDbType.BigInt, receipt));

    private Task<long> InsertReceiptAsync(long folio, string kind, long amount, long? refundOf = null) => db.LongAsync("""
        INSERT pay.receipt(folio_id, kind, method, amount_paise, refund_of, business_date) OUTPUT INSERTED.receipt_id VALUES (@f, @k, N'Cash', @a, @ro, @d);
        """, ("@f", SqlDbType.BigInt, folio), ("@k", SqlDbType.VarChar, kind), ("@a", SqlDbType.BigInt, amount), ("@ro", SqlDbType.BigInt, (object?)refundOf ?? DBNull.Value), ("@d", SqlDbType.Date, BillingDb.Day.ToDateTime(TimeOnly.MinValue)));

    [Fact]
    public async Task SF3_PAYCORRECT_golden_Cash_to_UPI_by_Reception_request_and_Manager_approval()
    {
        var rig = NewRig();
        var (folio, cash, card, till, shift) = await StayAsync();
        var before = await db.Queries.GetFolioAsync(db.As(Who.Owner), folio, Ct);
        var pub = (string)(await db.ScalarAsync("SELECT r.public_no FROM bill.folio f JOIN inv.reservation r ON r.reservation_id = f.reservation_id WHERE f.folio_id = @f", ("@f", SqlDbType.BigInt, folio)))!;
        Assert.Equal(new long[] { 500_000, 0, 200_000 }, new[] { await ByMethodAsync(folio, "Cash"), await ByMethodAsync(folio, "UPI"), await ByMethodAsync(folio, "Card") });
        Assert.Equal(500_000, await CashMovementsAsync(shift));
        Assert.DoesNotContain(await new SqlPaymentCorrectionSource(new SqlConnectionFactory(db.Options)).CorrectionsAsync(db.PropertyId, BillingDb.Day, BillingDb.Day, Ct), x => x.Stay == pub); // positive control: no correction of this stay yet

        // Reception asks: nothing changes until a Manager decides (a pending approval, one per receipt)
        var req = (await rig.Svc.CorrectAsync(Ctx(Who.Reception), Req(cash), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        Assert.Equal(0, await ChangesAsync(cash));
        Assert.Equal(500_000, await ByMethodAsync(folio, "Cash"));
        Assert.Equal("PC_PENDING", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Reception), Req(cash), Ct)));
        var version = (await db.Queries.GetFolioAsync(db.As(Who.Owner), folio, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        var own = await Assert.ThrowsAsync<HccException>(() => rig.Billing.DecideApprovalAsync(db.As(Who.Reception), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct));
        Assert.Contains(own.Code, new[] { HccErrorCode.FORBIDDEN, HccErrorCode.INVALID_TRANSITION });
        db.Clock.Now = db.Clock.Now.AddMinutes(1);

        var decided = (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)).Value;
        Assert.Equal("payment-type", decided.Action);
        Assert.Equal("Executed", decided.Status);

        // the receipt is kept as entered; amount, folio and the folio's figures do not change
        Assert.Equal(("Cash", 500_000L, folio), (await db.ScalarAsync("SELECT method FROM pay.receipt WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)) as string ?? "", await db.LongAsync("SELECT amount_paise FROM pay.receipt WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)),
            await db.LongAsync("SELECT folio_id FROM pay.receipt WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash))));
        Assert.Equal(2, await db.LongAsync("SELECT COUNT(*) FROM pay.receipt WHERE folio_id = @f", ("@f", SqlDbType.BigInt, folio)));
        var after = await db.Queries.GetFolioAsync(db.As(Who.Owner), folio, Ct);
        Assert.Equal(before.Totals, after.Totals);
        Assert.Equal(700_000, after.Receipts.Sum(r => r.AmountPaise));

        // the books: Cash 0.00, UPI 5,000.00, Card 2,000.00 (7,000.00 before and after); the cash drawer's 5,000.00 is netted away by a signed movement of the open shift
        Assert.Equal(new long[] { 0, 500_000, 200_000 }, new[] { await ByMethodAsync(folio, "Cash"), await ByMethodAsync(folio, "UPI"), await ByMethodAsync(folio, "Card") });
        Assert.Equal(0, await CashMovementsAsync(shift));
        Assert.Equal(-500_000, await db.LongAsync("SELECT amount_paise FROM pay.cash_movement WHERE source_type = 'receipt-method' AND shift_id = @s", ("@s", SqlDbType.BigInt, shift)));

        // one append-only record: who asked, who approved, the reason, both methods, the books date
        Assert.Equal(1, await ChangesAsync(cash));
        Assert.Equal(("Cash", "UPI", 500_000L, Why, Who.Reception, Who.Manager, "UPI-REF-77"), (
            (string)(await db.ScalarAsync("SELECT from_method FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)))!,
            (string)(await db.ScalarAsync("SELECT to_method FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)))!,
            await db.LongAsync("SELECT amount_paise FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)),
            (string)(await db.ScalarAsync("SELECT reason FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)))!,
            (int)await db.LongAsync("SELECT requested_by FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)),
            (int)await db.LongAsync("SELECT approved_by FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)),
            (string)(await db.ScalarAsync("SELECT reference FROM bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)))!));
        Assert.Equal(1, await db.LongAsync("SELECT COUNT(*) FROM plat.audit_event WHERE action = 'RECEIPT_METHOD_CORRECTED' AND target = @t", ("@t", SqlDbType.VarChar, "receipt-" + cash)));

        // append-only: the record and the request can be neither edited nor deleted
        await Assert.ThrowsAnyAsync<Exception>(() => db.ScalarAsync("DELETE bill.receipt_method_change WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)));
        await Assert.ThrowsAnyAsync<Exception>(() => db.ScalarAsync("UPDATE bill.receipt_method_change SET reason = N'edited edited' WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash)));

        // the report source lists it once: Entered as Cash, Corrected to UPI, Rs 5,000.00, requested by Reception, approved by the Manager
        var rows = (await new SqlPaymentCorrectionSource(new SqlConnectionFactory(db.Options)).CorrectionsAsync(db.PropertyId, BillingDb.Day, BillingDb.Day, Ct)).Where(x => x.Stay == pub).ToList();
        var row = Assert.Single(rows, x => x.RequestedBy == Who.Reception && x.ApprovedBy == Who.Manager);
        Assert.Equal(("Cash", "UPI", BillingDb.Day), (row.From, row.To, row.Date));
        // the Card receipt was not touched
        Assert.Equal(0, await ChangesAsync(card));
        _ = till;
    }

    [Fact]
    public async Task SF3_PAYCORRECT_a_Manager_who_asks_approves_in_the_same_step_and_Reception_alone_never_completes_it()
    {
        var rig = NewRig();
        var (folio, cash, _, _, shift) = await StayAsync();
        var done = (await rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash), Ct)).Value;
        Assert.Equal("Corrected", done.Status);
        Assert.NotNull(done.ChangeId);
        Assert.Equal(0, await CashMovementsAsync(shift));
        Assert.Equal(0, await ByMethodAsync(folio, "Cash"));
        // a Housekeeper holds no payment permission
        var (folio2, cash2, _, _, _) = await StayAsync(300_000);
        await Fails(HccErrorCode.FORBIDDEN, () => rig.Svc.CorrectAsync(Ctx(Who.Housekeeper), Req(cash2), Ct));
        Assert.Equal(0, await ChangesAsync(cash2));
        Assert.Equal(300_000, await ByMethodAsync(folio2, "Cash")); // positive control: the refusal changed nothing
        // a rejected request changes nothing either
        var pend = (await rig.Svc.CorrectAsync(Ctx(Who.Cashier), Req(cash2), Ct)).Value;
        var v = (await db.Queries.GetFolioAsync(db.As(Who.Owner), folio2, Ct)).Approvals.Single(a => a.ApprovalId == pend.ApprovalId).Version;
        var rej = (await rig.Billing.DecideApprovalAsync(db.As(Who.Owner), BillingDb.Key(), new DecideApprovalRequest(pend.ApprovalId, false, "no", v), Ct)).Value;
        Assert.Equal("Rejected", rej.Status);
        Assert.Equal(0, await ChangesAsync(cash2));
        Assert.Equal(300_000, await ByMethodAsync(folio2, "Cash"));
    }

    [Fact]
    public async Task SF3_PAYCORRECT_refusals_carry_the_prototypes_reason_codes_and_words()
    {
        var rig = NewRig();
        var (folio, cash, card, _, _) = await StayAsync();
        // same method (the CURRENT method), unknown method, reason length, missing reference
        Assert.Equal("PC_SAME_METHOD", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "Cash"), Ct)));
        Assert.Equal("The receipt is already recorded as Cash. Choose a different payment type.", (await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "Cash"), Ct))).Message);
        Assert.Equal("PC_METHOD_UNKNOWN", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "Bitcoin"), Ct)));
        Assert.Equal("Choose an active payment type from the payment-method master.", (await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, ""), Ct))).Message);
        Assert.Equal("PC_REASON", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "UPI", "too short"), Ct)));
        Assert.Equal("PC_REASON", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "UPI", new string('x', 201)), Ct)));
        Assert.Equal("Give the reason for correcting the payment type (10 to 200 characters).", (await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "UPI", ""), Ct))).Message);
        Assert.Equal("Enter the transaction reference for a non-cash payment.", (await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "UPI", Why, ""), Ct))).Message);
        await Fails(HccErrorCode.NOT_FOUND, () => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(999_999_999), Ct));

        // receipts that are not a payment type: a refund, a deposit return, a company credit, a guest credit
        const string NotPayment = "Only a payment or an advance receipt has a payment type that can be corrected. A refund, a deposit return and a credit receipt are not payment types.";
        foreach (var kind in new[] { "refund", "deposit-return", "company-credit", "guest-credit", "ota-credit" })
        {
            var id = await InsertReceiptAsync(folio, kind, 1_000, kind == "refund" ? cash : null);
            Assert.Equal("PC_NOT_PAYMENT", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(id), Ct)));
            Assert.Equal(NotPayment, (await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(id), Ct))).Message);
        }

        // a refund paid against the receipt fixes its payment type (the inserted refund above is against `cash`); the Card receipt is a positive control
        Assert.Equal("PC_HAS_REFUND", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash), Ct)));
        Assert.Equal("A refund has been paid or requested against this receipt, so its payment type is fixed.", (await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash), Ct))).Message);
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(card, "UPI"), Ct)).Value.Status);
        Assert.Equal("PC_SAME_METHOD", await ReasonOf(() => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(card, "UPI"), Ct))); // chained from the CURRENT method
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(card, "Bank transfer", Why, "NEFT-1"), Ct)).Value.Status); // a second correction is kept as its own step
        Assert.Equal(2, await ChangesAsync(card));
    }

    [Fact]
    public async Task SF3_PAYCORRECT_a_locked_accounting_day_refuses_it_and_the_unlocked_control_passes()
    {
        var (folio, cash, _, _, _) = await StayAsync();
        var locked = NewRig(new LockedDay(BillingDb.Day));
        Assert.Equal("PC_LOCKED_PERIOD", await ReasonOf(() => locked.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash), Ct)));
        Assert.Matches(@"^The receipt dated 2026-10-24 is in a locked accounting day or GST month\. Unlock it first \(Owner\), then correct the payment type\.$",
            (await Assert.ThrowsAsync<HccException>(() => locked.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash), Ct))).Message);
        Assert.Equal(0, await ChangesAsync(cash));
        Assert.Equal(500_000, await ByMethodAsync(folio, "Cash"));
        // control: the same receipt with no lock passes
        Assert.Equal("Corrected", (await NewRig(new LockedDay(BillingDb.Day.AddDays(-30))).Svc.CorrectAsync(Ctx(Who.Manager), Req(cash), Ct)).Value.Status);
    }

    [Fact]
    public async Task SF3_PAYCORRECT_UPI_to_Cash_needs_an_open_shift_and_posts_a_plus_movement_and_cash_to_cash_moves_nothing_in_the_drawer()
    {
        var rig = NewRig();
        var (_, folio) = await db.NewFolioAsync();
        var upi = (await db.PayAsync(folio, 120_000, "UPI")).Value.ReceiptId;
        var till = await db.OpenTillAsync(0);
        // to cash: the till is named; without it the correction is refused
        await Fails(HccErrorCode.VALIDATION, () => rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(upi, "Cash", Why, null), Ct));
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(upi, "Cash", Why, null, till.TillId), Ct)).Value.Status);
        Assert.Equal(120_000, await CashMovementsAsync(till.Shift.ShiftId));
        Assert.Equal(120_000, await ByMethodAsync(folio, "Cash"));
        Assert.Equal(0, await ByMethodAsync(folio, "UPI"));
    }

    // ── Fix round 1 (Opus audit of 18 Dec 2026) ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task SF3_PAYCORRECT_fix1_finding2_only_a_full_PERM_APR_001_grant_approves_a_request_only_grant_does_not_and_a_limit_does_not_apply()
    {
        var rig = NewRig();
        var (_, cash, card, _, _) = await StayAsync();
        // a role that holds PERM-APR-001 request-only asks like Reception: the request waits, nothing is corrected in the same step
        var asked = (await rig.Svc.CorrectAsync(Ctx(Who.RequestOnlyApprover), Req(cash), Ct)).Value;
        Assert.Equal("PendingApproval", asked.Status);
        Assert.Equal(0, await ChangesAsync(cash));
        // and it cannot decide someone else's request (the prototype's words: a correction of a payment type is approved by a Manager or the Owner)
        var (_, cash2, _, _, _) = await StayAsync(300_000);
        var pend = (await rig.Svc.CorrectAsync(Ctx(Who.Reception), Req(cash2), Ct)).Value;
        var folio2 = await db.LongAsync("SELECT folio_id FROM pay.receipt WHERE receipt_id = @r", ("@r", SqlDbType.BigInt, cash2));
        var version = (await db.Queries.GetFolioAsync(db.As(Who.Owner), folio2, Ct)).Approvals.Single(a => a.ApprovalId == pend.ApprovalId).Version;
        var refused = await Assert.ThrowsAsync<HccException>(() => rig.Billing.DecideApprovalAsync(db.As(Who.RequestOnlyApprover), BillingDb.Key(), new DecideApprovalRequest(pend.ApprovalId, true, null, version), Ct));
        Assert.Equal((HccErrorCode.FORBIDDEN, "A correction of a payment type is approved by a Manager or the Owner."), (refused.Code, refused.Message));
        Assert.Equal(0, await ChangesAsync(cash2));
        // control: a role with a full grant (the Manager) decides the same request
        Assert.Equal("Executed", (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(pend.ApprovalId, true, null, version), Ct)).Value.Status);
        Assert.Equal(1, await ChangesAsync(cash2));
        // a LIMITED grant (Rs 1,000, a discount limit) is a full approver for a payment type: Rs 2,000.00 corrected in the same step; the same rule as the Manager's cell
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Ctx(Who.LimitedApprover), Req(card, "UPI"), Ct)).Value.Status);
        Assert.Equal(1, await ChangesAsync(card));
    }

    [Fact]
    public async Task SF3_PAYCORRECT_fix1_finding3_a_request_to_cash_without_a_till_or_open_shift_is_refused_at_the_request_and_with_a_till_it_is_approved_later()
    {
        var rig = NewRig();
        var (_, folio) = await db.NewFolioAsync();
        var upi = (await db.PayAsync(folio, 120_000, "UPI")).Value.ReceiptId;
        // no till named: refused at the request, with the words of the till rule, and NO approval was filed (nothing sits pending)
        var noTill = await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Ctx(Who.Reception), Req(upi, "Cash", Why, null), Ct));
        Assert.Equal("Choose the till that takes the cash.", noTill.Message);
        Assert.Equal(0, await db.LongAsync("SELECT COUNT(*) FROM bill.approval WHERE target_id = @r AND action = 'payment-type'", ("@r", SqlDbType.BigInt, upi)));
        // a till with no open shift: refused at the request too
        var till = (await db.Cashier.CreateTillAsync(db.As(Who.Owner), BillingDb.Key(), new CreateTillRequest("T" + Guid.NewGuid().ToString("N")[..6], "Front desk"), Ct)).Value;
        await Fails(HccErrorCode.INVALID_TRANSITION, () => rig.Svc.CorrectAsync(Ctx(Who.Reception), Req(upi, "Cash", Why, null, till.TillId), Ct));
        Assert.Equal(0, await db.LongAsync("SELECT COUNT(*) FROM bill.approval WHERE target_id = @r AND action = 'payment-type'", ("@r", SqlDbType.BigInt, upi)));
        // control: with an open shift the request is filed and a Manager approves it LATER (request -> approval to cash): one +amount movement of that shift
        var shift = (await db.Cashier.OpenShiftAsync(db.As(Who.Cashier), BillingDb.Key(), new OpenShiftRequest(till.TillId, 0), Ct)).Value;
        var req = (await rig.Svc.CorrectAsync(Ctx(Who.Reception), Req(upi, "Cash", Why, null, till.TillId), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        Assert.Equal(0, await CashMovementsAsync(shift.ShiftId));
        var version = (await db.Queries.GetFolioAsync(db.As(Who.Owner), folio, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        Assert.Equal("Executed", (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)).Value.Status);
        Assert.Equal(120_000, await CashMovementsAsync(shift.ShiftId));
        Assert.Equal((120_000L, 0L), (await ByMethodAsync(folio, "Cash"), await ByMethodAsync(folio, "UPI")));
    }

    [Fact]
    public async Task SF3_PAYCORRECT_fix1_finding4_a_refund_of_a_corrected_receipt_goes_back_by_the_current_method()
    {
        var rig = NewRig();
        var (openTill, _) = await db.OpenTillAsync(0);
        var (_, folio) = await db.NewFolioAsync();
        var paid = (await db.PayAsync(folio, 100_000, "Cash", till: openTill)).Value.ReceiptId;
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(paid, "UPI"), Ct)).Value.Status);
        var version = await db.FolioVersionAsync(folio);
        var req = await db.Billing.RequestAdjustmentAsync(db.As(Who.Cashier), BillingDb.Key(), new RequestAdjustmentRequest("refund", folio, paid, 60_000, "Early departure", version), Ct);
        var id = req.Value.ApprovalId!.Value;
        var approved = await db.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(id, true, null, req.Value.ApprovalVersion!), Ct);
        // no tender named: the refund follows the receipt's CURRENT method (UPI), not the Cash it was entered with
        var done = await db.Billing.ExecuteAdjustmentAsync(db.As(Who.Cashier2), BillingDb.Key(), new ExecuteAdjustmentRequest(id, approved.Value.Version, null, "UPI-REFUND-1", null), Ct);
        Assert.Equal("Executed", done.Value.Status);
        var f = await db.Queries.GetFolioAsync(db.As(Who.Owner), folio, Ct);
        Assert.Equal("UPI", f.Receipts.Single(r => r.Kind == "refund").Tender);
        Assert.Equal(("UPI", "Cash"), (f.Receipts.Single(r => r.ReceiptId == paid).Tender, f.Receipts.Single(r => r.ReceiptId == paid).CorrectedFrom)); // the folio read shows the current method and where it came from
    }

    [Fact]
    public async Task SF3_PAYCORRECT_fix1_finding5_the_approval_day_is_locked_even_when_the_receipt_day_is_open()
    {
        // a Card receipt dated the day before the business date: the receipt day is open and only the approval day (the business date) is locked
        var (_, folio) = await db.NewFolioAsync();
        var earlier = await db.LongAsync("""
            INSERT pay.receipt(folio_id, kind, method, amount_paise, business_date) OUTPUT INSERTED.receipt_id VALUES (@f, 'payment', N'Card', 90000, @d);
            """, ("@f", SqlDbType.BigInt, folio), ("@d", SqlDbType.Date, BillingDb.Day.AddDays(-1).ToDateTime(TimeOnly.MinValue)));
        var locked = NewRig(new LockedDay(BillingDb.Day)); // approval day = BillingDb.Day (the folio's business date)
        Assert.Equal("PC_LOCKED_PERIOD", await ReasonOf(() => locked.Svc.CorrectAsync(Ctx(Who.Manager), Req(earlier), Ct)));
        // fix round 2, finding 14: the words name the approval day (the prototype pins the same text)
        Assert.Equal($"The correction would be booked on {BillingDb.Day:yyyy-MM-dd}, which is in a locked accounting day or GST month. Unlock it first (Owner), then correct the payment type.",
            (await Assert.ThrowsAsync<HccException>(() => locked.Svc.CorrectAsync(Ctx(Who.Manager), Req(earlier), Ct))).Message);
        Assert.Equal(0, await ChangesAsync(earlier));
        // control: the same receipt with only the RECEIPT day locked is refused too, and with neither day locked it passes
        Assert.Equal("PC_LOCKED_PERIOD", await ReasonOf(() => NewRig(new LockedDay(BillingDb.Day.AddDays(-1))).Svc.CorrectAsync(Ctx(Who.Manager), Req(earlier), Ct)));
        Assert.Equal($"The receipt dated {BillingDb.Day.AddDays(-1):yyyy-MM-dd} is in a locked accounting day or GST month. Unlock it first (Owner), then correct the payment type.",
            (await Assert.ThrowsAsync<HccException>(() => NewRig(new LockedDay(BillingDb.Day.AddDays(-1))).Svc.CorrectAsync(Ctx(Who.Manager), Req(earlier), Ct))).Message);
        Assert.Equal("Corrected", (await NewRig(new LockedDay(BillingDb.Day.AddDays(-30))).Svc.CorrectAsync(Ctx(Who.Manager), Req(earlier), Ct)).Value.Status);
    }

    [Fact]
    public async Task SF3_PAYCORRECT_fix1_finding5_between_two_drawer_methods_nothing_moves_in_the_drawer()
    {
        var methods = new TwoCashMethods();
        var rig = NewRig(methods: methods);
        var (folio, cash, _, till, shift) = await StayAsync();
        var movementsBefore = await db.LongAsync("SELECT COUNT(*) FROM pay.cash_movement WHERE shift_id = @s;", ("@s", SqlDbType.BigInt, shift));
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Ctx(Who.Manager), Req(cash, "Petty cash", Why, null), Ct)).Value.Status); // no till named: none is needed
        // the drawer: no new movement, the shift still expects the same cash
        Assert.Equal(movementsBefore, await db.LongAsync("SELECT COUNT(*) FROM pay.cash_movement WHERE shift_id = @s;", ("@s", SqlDbType.BigInt, shift)));
        Assert.Equal(500_000, await CashMovementsAsync(shift));
        // the record carries no cash leg; the books' pair carries no till / shift (the cash stays where it was)
        Assert.Equal(0, await db.LongAsync("SELECT COUNT(*) FROM bill.receipt_method_change WHERE receipt_id = @r AND (from_cash = 1 OR to_cash = 1 OR cash_shift_id IS NOT NULL);", ("@r", SqlDbType.BigInt, cash)));
        Assert.Equal(2, await db.LongAsync("SELECT COUNT(*) FROM pay.receipt_books WHERE receipt_id = @r AND method_change_id IS NOT NULL AND shift_id IS NULL AND till_id IS NULL;", ("@r", SqlDbType.BigInt, cash)));
        // the books by method: Cash 0, Petty cash 5,000.00 (the total is unchanged)
        Assert.Equal((0L, 500_000L), (await ByMethodAsync(folio, "Cash"), await ByMethodAsync(folio, "Petty cash")));
        _ = till;
    }

}
