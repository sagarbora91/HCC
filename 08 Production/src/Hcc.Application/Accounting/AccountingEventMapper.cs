using System.Globalization;
using Hcc.Contracts.Accounting;
using Hcc.Domain.Accounting;

namespace Hcc.Application.Accounting;

/// <summary>
/// Turns consumed outbox payloads into accounting sources (one per operational record, stable source key). Pure: the consumer
/// supplies the stored CGST/SGST of a charge (agent C's per-charge GST record via <c>IChargeGstReader</c>) and anything it had to
/// read from the source tables. ACC-1 (contract §3): every factory takes the parties the consumer resolved (<see cref="PartyContext"/>: the
/// tender's settles-to account, the company, the Udhaar customer, the staff member, the vendor, the bank banked into); null = none named
/// (the control ledger takes the amount and the day shows a <c>no-party</c> warning).
/// </summary>
public static class AccountingEventMapper
{
    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    public static string ChargeKey(long chargeId) => "charge:" + N(chargeId);

    public static string ReceiptKey(long receiptId) => "receipt:" + N(receiptId);

    public static string CashDifferenceKey(long shiftId) => $"shift:{N(shiftId)}/cash-difference";

    public static string LineLabel(string kind, DateOnly serviceDate) => kind switch
    {
        "room" => "Room night · " + serviceDate.ToString("dd MMM", CultureInfo.InvariantCulture),
        "service" => "Service charge",
        "food" => "F&B charge", // ACC-2 parity
        "discount" => "Discount",
        "correction" => "Correction / reversal",
        _ => kind,
    };

    public static AccountingSource Charge(long folioId, long chargeId, string kind, DateOnly serviceDate, long amountPaise, long cgstPaise, long sgstPaise)
        => SourceRules.FolioLine(ChargeKey(chargeId), kind, serviceDate, amountPaise, cgstPaise, sgstPaise,
            $"{LineLabel(kind, serviceDate)} · folio {N(folioId)} · charge {N(chargeId)}");

    public static AccountingSource Receipt(long folioId, long receiptId, string kind, string tender, DateOnly businessDate, long amountPaise, PartyContext? parties = null)
    {
        var label = kind switch
        {
            "payment" => "Payment received",
            "deposit" => "Deposit received",
            "refund" => "Payment refunded",
            "deposit-return" => "Deposit returned",
            "company-credit" => "Company credit",
            "deposit-apply" => "Deposit applied at check-out", // ACC-2 flows (A6a)
            "ota-credit" => "OTA credit",                      // ACC-2 flows (A13)
            "guest-credit" => "Guest credit",                  // LF B2
            _ => kind,
        };
        var narration = kind is "company-credit" or "deposit-apply" or "ota-credit" or "guest-credit" ? $"{label} · folio {N(folioId)} · receipt {N(receiptId)}" : $"{label} · {tender} · folio {N(folioId)} · receipt {N(receiptId)}";
        return SourceRules.WithParties(SourceRules.FolioReceipt(ReceiptKey(receiptId), kind, tender, businessDate, amountPaise, narration), parties);
    }

    public static string ReceiptMethodKey(long changeId) => "receipt-method:" + N(changeId);

    /// <summary>SF3-B1 (RPQ-3): a receipt's payment type corrected: Journal Dr new method · Cr old method on the approval date (SourceRules.ReceiptMethodChange).</summary>
    public static AccountingSource ReceiptMethodChange(long folioId, long receiptId, long changeId, string from, string to, DateOnly businessDate, long amountPaise, string? fromParty, string? toParty)
        => SourceRules.ReceiptMethodChange(ReceiptMethodKey(changeId), from, to, businessDate, amountPaise, fromParty, toParty,
            $"Payment type corrected · {from} to {to} · folio {N(folioId)} · receipt {N(receiptId)}");

    /// <summary>LF A7: a counter bill (counter:&lt;id&gt;) or its credit note (counter-credit:&lt;id&gt;) — SourceRules.Counter on the settlement side.</summary>
    public static AccountingSource CounterBill(Counter.CounterBillPostedEvent e, bool credit, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var settlement = e.Mode switch { "udhaar" => SourceRules.UdhaarKey, "company" => "receipt:company-credit", _ => "method:" + e.Tender };
        var p = (parties ?? PartyContext.None) with
        {
            Udhaar = e.Mode == "udhaar" ? (parties?.Udhaar ?? PartyLedgers.Udhaar(e.PartyName, e.PartyPhone)) : null, // CU digits: the projector supplies the party; payloads of older events still carry the number
            Company = e.CompanyId is { } c ? PartyLedgers.Company(c) : null,
        };
        return SourceRules.WithParties(SourceRules.Counter((credit ? "counter-credit:" : "counter:") + N(e.BillId), credit, e.BusinessDate, settlement, e.FoodPaise, e.RoomPaise,
            e.ServicePaise, e.DiscountPaise, e.CgstPaise, e.SgstPaise, e.TotalPaise,
            $"{(credit ? "Counter bill credited" : "Counter bill")} · {e.InvoiceNo}{(credit ? " · credit note " + e.CreditNoteNo : "")} · {e.PartyName} · {e.Mode} · bill {N(e.BillId)}"), p);
    }

    public static string CompanyPaymentKey(long paymentId) => "company-payment:" + N(paymentId);

    /// <summary>DEC-076: a company's payment against its company-credit receivable (Dr tender · Cr company receivables).</summary>
    public static AccountingSource CompanyPayment(CompanyPaymentRecordedEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        // ACC-1: the company is always named by the event (1110/CMP-<id>); the tender's account comes from the consumer.
        return SourceRules.WithParties(SourceRules.CompanyPayment(CompanyPaymentKey(e.PaymentId), e.Tender, e.BusinessDate, e.AmountPaise,
            $"Company payment received · {e.Company} · {e.Tender} · {e.Reference} · payment {N(e.PaymentId)}"
                + (e.TdsPaise != 0 ? $" · TDS ₹{SourceRules.Rupees(e.TdsPaise)} deducted" : ""), e.TdsPaise), // ACC-2 tds: Dr 1360
            (parties ?? PartyContext.None) with { Company = PartyLedgers.Company(e.CompanyId) });
    }

    public static AccountingSource CashDifference(long shiftId, int tillId, DateOnly businessDate, long expectedPaise, long countedPaise, PartyContext? parties = null)
    {
        var diff = checked(countedPaise - expectedPaise);
        return SourceRules.WithParties(SourceRules.CashDifference(CashDifferenceKey(shiftId), businessDate, diff,
            shiftId < 0
                ? $"Cash {(diff > 0 ? "over" : "short")} accepted at shift close · paper shift {N(-shiftId)} (FO-10)" // PAP audit N2: a paper shift has a negative id and no till
                : $"Cash {(diff > 0 ? "over" : "short")} accepted at shift close · shift {N(shiftId)} · till {tillId.ToString(CultureInfo.InvariantCulture)}"), parties);
    }

    public static AccountingSource PosBill(PosBillSettledEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var voidBill = e.Kind == "void";
        return SourceRules.WithParties(SourceRules.PosBill((voidBill ? "pos-void:" : "pos:") + N(e.BillId), e.Kind, e.Tender, e.BusinessDate, e.TotalPaise, e.NetPaise, e.CgstPaise, e.SgstPaise,
            $"{(voidBill ? "Outlet bill void" : "Outlet bill")} · {e.Outlet} · {e.Tender} · {e.Reference} · bill {N(e.BillId)}"), parties);
    }

    public static AccountingSource Expense(ExpensePostedEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var reversal = e.ReversalOf is not null;
        // DEC-135: the GST of a bill marked ITC allowed goes to the GST input-credit ledger (an event without the fields books as before).
        var itc = string.Equals(e.Itc, "allowed", StringComparison.Ordinal) ? e.GstPaise ?? 0 : 0;
        // ACC-2 (acc2-purchase, contract §3.1): IGST bill → 1330, TDS held back → 2150 (vendor credited net), a credit method → Purchase voucher.
        var inter = string.Equals(e.GstKind, "inter", StringComparison.Ordinal);
        var tds = e.TdsPaise ?? 0;
        return SourceRules.WithParties(SourceRules.Expense("expense:" + N(e.ExpenseId), reversal, e.Category, e.Funding, e.BusinessDate, e.AmountPaise,
            $"{(reversal ? $"Reversal of {N(e.ReversalOf!.Value)} · " : "")}{e.Vendor} · {e.Category} · {e.Funding}{(inter ? " · IGST" : "")}{(tds != 0 ? " · TDS " + e.TdsSection : "")}", itc,
            new PurchaseLines(inter, tds, e.Credit)), parties);
    }

    // ── ACC-2 (acc2-purchase) · purchases: RCM, returns, vendor payments (contract §3) ──

    public static string RcmKey(long expenseId) => "rcm:" + N(expenseId);

    public static string VendorPaymentKey(long paymentId) => "vendor-payment:" + N(paymentId);

    public static string VendorPaymentVoidKey(long paymentId) => "vendor-payment:" + N(paymentId) + "/void";

    /// <summary>C8 / DEC-145: the reverse-charge GST of a bill / reversal / return record (prototype source <c>rcm:&lt;expense&gt;</c>).</summary>
    public static AccountingSource Rcm(ExpenseRcmPostedEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var rcm = SourceRules.BpsOf(e.AmountPaise, e.RcmBps);
        var pct = (e.RcmBps / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        return SourceRules.Rcm(RcmKey(e.ExpenseId), e.Category, e.BusinessDate, rcm, e.ItcAllowed, string.Equals(e.GstKind, "inter", StringComparison.Ordinal),
            $"Reverse charge GST {pct} % · {e.Vendor} · {e.Category} · bill {N(e.ExpenseId)}{(e.ReversalOf is { } r ? $" (reversal of {N(r)})" : "")}");
    }

    /// <summary>C5: a posted return / vendor credit note (negative Purchase; the ITC taken reversed).</summary>
    public static AccountingSource ExpenseReturn(ExpenseReturnedEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var itc = string.Equals(e.Itc, "allowed", StringComparison.Ordinal) ? e.GstPaise ?? 0 : 0;
        var inter = string.Equals(e.GstKind, "inter", StringComparison.Ordinal);
        return SourceRules.WithParties(SourceRules.ExpenseReturn("expense:" + N(e.ExpenseId), e.Category, e.Funding, e.BusinessDate, e.AmountPaise, itc,
            $"Return / vendor credit note of {N(e.ReturnOf)} · {e.Vendor} · {e.Category} · {e.Funding}{(inter ? " · IGST" : "")}", new PurchaseLines(inter, e.TdsPaise ?? 0)), parties);
    }

    /// <summary>C3 / C4: a vendor payment / advance (Payment, Dr 2200/[vendor] · Cr the tender).</summary>
    public static AccountingSource VendorPayment(VendorPaymentEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var adv = e.AmountPaise - e.AllocatedPaise;
        return SourceRules.WithParties(SourceRules.VendorPayment(VendorPaymentKey(e.PaymentId), e.Tender, e.BusinessDate, e.AmountPaise, e.AllocatedPaise == 0,
            $"Vendor payment · {e.Vendor} · {e.Tender}{(string.IsNullOrWhiteSpace(e.Reference) ? "" : " · " + e.Reference)}{(adv > 0 ? " · advance " + SourceRules.Rupees(adv) : "")} · payment {N(e.PaymentId)}"),
            parties);
    }

    /// <summary>A vendor payment voided on a later business day: the reversal on the void date. A same-day void books nothing (null) — the
    /// original's own source then has to be dropped by the consumer (it is not booked twice: see the projector).</summary>
    public static AccountingSource? VendorPaymentVoid(VendorPaymentEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.VoidDate is not { } d || Hcc.Domain.Expenses.ExpensePurchase.SameDayVoid(e.BusinessDate, d)) return null;
        return SourceRules.WithParties(SourceRules.VendorPayment(VendorPaymentVoidKey(e.PaymentId), e.Tender, d, e.AmountPaise, false,
            $"Vendor payment void · {e.Vendor} · {e.Tender}{(string.IsNullOrWhiteSpace(e.VoidReason) ? "" : " · " + e.VoidReason)} · payment {N(e.PaymentId)}", voiding: true), parties);
    }

    // ── end ACC-2 (acc2-purchase) ──

    public static string UdhaarPaymentKey(long settlementId) => "udhaar-payment:" + N(settlementId);

    /// <summary>DEC-130: an Udhaar payment taken as a desk receipt (Dr tender · Cr Udhaar receivables; narration as the prototype's).</summary>
    public static AccountingSource UdhaarPayment(UdhaarPaymentRecordedEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.WithParties(SourceRules.UdhaarPayment(UdhaarPaymentKey(e.SettlementId), e.Tender, e.BusinessDate, e.AmountPaise,
            $"Udhaar received · {e.Customer} · {e.Tender}{(string.IsNullOrWhiteSpace(e.Reference) ? "" : " · " + e.Reference)} · payment {N(e.SettlementId)}"), parties);
    }

    /// <summary>ACC-1 (contract §4): source key of an Udhaar credit raised (prototype <c>udhaar:&lt;receivable id&gt;</c>).</summary>
    public static string UdhaarCreditKey(long receivableId) => "udhaar:" + N(receivableId);

    /// <summary>
    /// ACC-1 (contract §4, rulebook A17, DEC-144): the Udhaar credit raised = Sales (Dr 1120/&lt;customer&gt; gross · Cr revenue of the kind ·
    /// Cr CGST · Cr SGST). The customer party is derived from the event (mobile, else the name); narration as the prototype's.
    /// </summary>
    public static AccountingSource UdhaarCredit(UdhaarCreditRaisedEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var kind = e.Kind is "restaurant" or "room" ? e.Kind : "other";
        var gst = e.GstBps > 0 ? " · GST " + (e.GstBps / 100m).ToString("0.##", CultureInfo.InvariantCulture) + " %" : "";
        return SourceRules.UdhaarCredit(UdhaarCreditKey(e.ReceivableId), e.BusinessDate, kind, e.AmountPaise, e.GstBps, PartyLedgers.Udhaar(e.Customer, e.Mobile),
            $"Udhaar credit · {e.Customer} · {kind}{gst} · credit UD-{N(e.ReceivableId)}");
    }

    // ── ACC-2 flows (contract §4, §8; rulebook A13, A17b; DEC-150) ──

    public static string OtaPayoutKey(long payoutId) => "ota-payout:" + N(payoutId);

    /// <summary>A13: the OTA payout from the statement — SourceRules.OtaPayout (bank party = the bank account code, channel party = the channel code).</summary>
    public static AccountingSource OtaPayout(OtaPayoutRecordedEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.OtaPayout(OtaPayoutKey(e.PayoutId), e.BusinessDate, e.GrossPaise, e.CommissionPaise, e.CommissionGstPaise, e.TcsPaise, e.NetPaise, e.ItcAllowed,
            e.BankAccount, e.ChannelCode, $"OTA payout · {e.Channel} · statement {e.StatementRef} · {e.Bookings.ToString(CultureInfo.InvariantCulture)} booking(s) · payout {N(e.PayoutId)}");
    }

    /// <summary>A17b: a mistaken Udhaar payment reversed — the negative Receipt keyed by the reversal row (as the payment it reverses: udhaar-payment:&lt;id&gt;).</summary>
    public static AccountingSource UdhaarPaymentReversed(UdhaarPaymentReversedEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.WithParties(SourceRules.UdhaarPaymentReversal(UdhaarPaymentKey(e.SettlementId), e.Tender, e.BusinessDate, e.AmountPaise,
            $"Udhaar payment reversed (A17b) · {N(e.ReversalOf)} · {e.Customer} · {e.Tender} · {e.Reason} · payment {N(e.SettlementId)}"), parties);
    }

    // ── end ACC-2 flows ──

    // ── Wave B1 (DEC-073, A03b-01): cash leaving the drawer. Keys banking:{id}, banking:{id}/rejected, drawing:{id} (one source per record). ──

    public static string BankingKey(long transferId, bool rejected) => "banking:" + N(transferId) + (rejected ? "/rejected" : "");

    public static string DrawingKey(long transferId) => "drawing:" + N(transferId);

    public static AccountingSource Banking(CashBankingEvent e, bool rejected, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.WithParties(SourceRules.CashBanking(BankingKey(e.TransferId, rejected), rejected, e.BusinessDate, e.AmountPaise,
            $"{(rejected ? "Bank deposit rejected · cash back in the drawer" : "Cash deposited in bank")} · {e.Bank} · slip {e.SlipNo} · till {e.TillId.ToString(CultureInfo.InvariantCulture)} · deposit {N(e.TransferId)}"), parties);
    }

    public static AccountingSource OwnerDrawing(OwnerDrawingEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.WithParties(SourceRules.OwnerDrawing(DrawingKey(e.TransferId), e.BusinessDate, e.AmountPaise,
            $"Owner drawing · {e.Reason} · till {e.TillId.ToString(CultureInfo.InvariantCulture)} · drawing {N(e.TransferId)}"), parties);
    }

    // ── end Wave B1 ──

    /// <summary>Pay-run voucher of one lock: lock 1 keeps the Wave 2 key <c>payroll:{run}</c>; a re-lock is <c>payroll:{run}/lock{n}</c>.</summary>
    public static string PayRunKey(long runId, int lockSeq) => "payroll:" + N(runId) + LockSuffix(lockSeq);

    public static string PayRunPaidKey(long runId, int lockSeq) => "payroll-paid:" + N(runId) + LockSuffix(lockSeq);

    /// <summary>The reversal booked when that lock is unlocked (unique per lock → consumed exactly once).</summary>
    public static string PayRunReversalKey(long runId, int lockSeq) => $"payroll-unlock:{N(runId)}/lock{lockSeq.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>ACC-2 (coordinator ruling 2): " · locked 2026-05-02" when the voucher is dated the period's last day and the act was later.</summary>
    private static string On(string what, DateOnly? on, DateOnly dated)
        => on is { } d && d != dated ? $" · {what} {d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : "";

    private static string LockSuffix(int lockSeq) => lockSeq <= 1 ? "" : "/lock" + lockSeq.ToString(CultureInfo.InvariantCulture);

    public static AccountingSource PayRun(PayrollPostedEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.PayRun(PayRunKey(e.PayRunId, e.LockSeq), e.BusinessDate,
            new PayRunFigures(e.GrossPaise, e.EmployerPfPaise, e.EmployerEsicPaise, e.EmployeePfPaise, e.EmployeeEsicPaise, e.ProfessionalTaxPaise,
                e.AdvanceRecoveryPaise, e.OtherDeductionsPaise, e.NetPayablePaise, e.AdvanceRecoveries?.Select(r => (r.StaffId, r.Paise)).ToList()), // ACC-2: per staff
            $"Pay run {e.Period} · run {N(e.PayRunId)}{(e.LockSeq > 1 ? $" · lock {e.LockSeq.ToString(CultureInfo.InvariantCulture)}" : "")}{On("locked", e.LockedOn, e.BusinessDate)}");
    }

    public static AccountingSource PayRunPaid(PayrollPaidEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.WithParties(SourceRules.PayRunPaid(PayRunPaidKey(e.PayRunId, e.LockSeq), e.Funding, e.BusinessDate, e.AmountPaise,
            $"Net pay paid · {e.Funding} · {e.Reference} · run {N(e.PayRunId)}{On("paid", e.PaidOn, e.BusinessDate)}"), parties);
    }

    /// <summary>
    /// Unlock of a pay-run lock: the exact negative of that lock's posted voucher (<paramref name="original"/> entries), dated the unlock's
    /// business date. When a bank file was issued its payment voucher is kept, and the narration flags it.
    /// </summary>
    public static AccountingSource PayRunReversal(PayRunUnlockedEvent e, DateOnly date, string originalVoucherKey, IReadOnlyList<SourceEntry> original, bool paymentBooked)
    {
        ArgumentNullException.ThrowIfNull(e);
        var lockText = e.LockSeq.ToString(CultureInfo.InvariantCulture);
        var flag = e.BankFilesIssued > 0 || paymentBooked
            ? " · BANK FILE ALREADY ISSUED: net-pay payment voucher kept (not reversed); do not pay twice on re-lock"
            : "";
        return SourceRules.PayRunReversal(PayRunReversalKey(e.RunId, e.LockSeq), date, original,
            $"Reversal of pay run {e.Month} · run {N(e.RunId)} · lock {lockText} unlocked · reverses {originalVoucherKey}{flag}");
    }

    // ── DEC-074 (wave B3) · group master folio, staff advances, full and final ─────────────────────────────────────────────────────
    // One source per operational record (keys below). Figures a pre-DEC-074 payload lacks are supplied by the consumer (read from the
    // source tables) or, for an old full and final, booked unsplit with a flag in the narration.

    public static string GroupReceiptKey(long entryId) => "group-receipt:" + N(entryId);

    public static string GroupAttritionKey(long attritionId) => "group-attrition:" + N(attritionId);

    public static string GroupSettlementKey(long groupId) => "group-settle:" + N(groupId);

    public static string AdvanceKey(long advanceId) => "advance:" + N(advanceId);

    public static string FnfKey(long fnfId) => "fnf:" + N(fnfId);

    public static string FnfPaidKey(long fnfId) => "fnf-paid:" + N(fnfId);

    /// <summary>Master-folio receipt; <paramref name="refundOfKind"/> = the kind of the refunded receipt (payload, else read by the consumer).</summary>
    public static AccountingSource GroupReceipt(GroupReceiptRecordedEvent e, string? refundOfKind, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var label = e.Kind switch
        {
            "payment" => "Group master payment",
            "deposit" => "Group master deposit",
            "refund" => "Group master refund" + (refundOfKind == "deposit" ? " of deposit" : ""),
            _ => e.Kind,
        };
        return SourceRules.WithParties(SourceRules.GroupReceipt(GroupReceiptKey(e.EntryId), e.Kind, refundOfKind, e.Tender, e.BusinessDate, e.AmountPaise,
            $"{label} · {e.Tender} · group {N(e.GroupId)} · entry {N(e.EntryId)}"), parties);
    }

    public static AccountingSource GroupAttrition(GroupAttritionPostedEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.CgstPaise + e.SgstPaise != e.TaxPaise)
            throw new InvalidOperationException($"Attrition {e.AttritionId}: CGST + SGST ({e.CgstPaise} + {e.SgstPaise}) differs from the tax {e.TaxPaise}.");
        return SourceRules.WithParties(SourceRules.GroupAttrition(GroupAttritionKey(e.AttritionId), e.BusinessDate, e.NetPaise, e.CgstPaise, e.SgstPaise,
            $"Group attrition · {(e.EntryIds?.Count ?? 0).ToString(CultureInfo.InvariantCulture)} line(s) · group {N(e.GroupId)} · attrition {N(e.AttritionId)}"), parties);
    }

    /// <summary>Group settled: the deposits still held (payload, else read by the consumer) applied to the receivable on <paramref name="date"/>.</summary>
    public static AccountingSource GroupSettlement(GroupSettledEvent e, long depositsHeldPaise, DateOnly date, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return SourceRules.WithParties(SourceRules.GroupSettlement(GroupSettlementKey(e.GroupId), date, depositsHeldPaise,
            $"Group settled · deposits applied to the company receivable · group {N(e.GroupId)} · charges {SourceRules.Rupees(e.ChargesPaise)} · received {SourceRules.Rupees(e.ReceivedPaise)}"), parties);
    }

    public static AccountingSource Advance(AdvanceGivenEvent e, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var funding = string.IsNullOrEmpty(e.Funding) ? "Bank transfer" : e.Funding;   // W2 payloads carry no funding: HCC advances are bank transfers
        // ACC-1: the staff member is always named by the event (1200/STF-<id>); the funding account comes from the consumer.
        return SourceRules.WithParties(SourceRules.AdvanceGiven(AdvanceKey(e.AdvanceId), funding, e.Date, e.AmountPaise,
            $"Salary advance given · {funding} · advance {N(e.AdvanceId)} · staff {N(e.StaffId)}"), (parties ?? PartyContext.None) with { Staff = PartyLedgers.Staff(e.StaffId) });
    }

    /// <summary>
    /// Full and final: the salary journal (<c>fnf:{id}</c>) and, when net pay is due, its payment (<c>fnf-paid:{id}</c>), dated
    /// <paramref name="date"/> (the payload's business date, else the consumer's). A pre-DEC-074 payload has no split: earnings go to
    /// salaries, recoveries other than the advance to F&amp;F deductions, and the narration says so.
    /// </summary>
    public static IReadOnlyList<AccountingSource> Fnf(FnfSettledEvent e, DateOnly date, PartyContext? parties = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        var split = e.GrossPaise is not null;
        var advance = e.AdvanceRecoveredPaise ?? e.AdvanceWrittenOffPaise;
        var f = split
            ? new FnfBookFigures(e.GrossPaise ?? 0, e.AdditionsPaise ?? 0, e.EmployerPfPaise ?? 0, e.EmployerEsicPaise ?? 0, e.EmployeePfPaise ?? 0, e.EmployeeEsicPaise ?? 0,
                e.ProfessionalTaxPaise ?? 0, advance, e.DeductionsPaise ?? 0, e.NetPaise)
            : new FnfBookFigures(e.EarningsPaise, 0, 0, 0, 0, 0, 0, advance, checked(e.RecoveriesPaise - advance), e.NetPaise);
        var funding = string.IsNullOrEmpty(e.Funding) ? "Bank transfer" : e.Funding;
        var open = e.AdvanceLeftOpenPaise is > 0 ? $" · advance {SourceRules.Rupees(e.AdvanceLeftOpenPaise.Value)} left open" : "";
        var list = new List<AccountingSource>
        {
            SourceRules.Fnf(FnfKey(e.FnfId), date, f,
                $"Full and final {e.Month} · staff {N(e.StaffId)} · settlement {N(e.FnfId)}{(e.NetPaise < 0 ? $" · recoverable from the leaver {SourceRules.Rupees(-e.NetPaise)}" : "")}{open}"
                + (split ? "" : " · published before DEC-074: PF / ESIC / PT not split — check against the settlement")),
        };
        if (e.NetPaise > 0)
            list.Add(SourceRules.FnfPaid(FnfPaidKey(e.FnfId), funding, date, e.NetPaise, $"Full and final net pay paid · {funding} · settlement {N(e.FnfId)}"));
        // ACC-1: the leaver is named by the event (1200/STF-<id> for the advance recovered and an amount recoverable from the leaver).
        var p = (parties ?? PartyContext.None) with { Staff = PartyLedgers.Staff(e.StaffId) };
        return list.Select(x => SourceRules.WithParties(x, p)).ToList();
    }

    // ── end DEC-074 (wave B3) ──

    // ── ACC-2 (acc2-manual, contract §2) · manual vouchers ──

    /// <summary>
    /// An approved manual voucher (prototype <c>accManualVouchersOn</c>): the source <c>manual:&lt;id&gt;</c> on its date, its lines as entered
    /// (<see cref="SourceRules.Manual"/>). Narration: the voucher's narration · reference · "manual &lt;id&gt;" (or "reversal of &lt;id&gt;").
    /// </summary>
    public static AccountingSource ManualVoucher(ManualVoucherApprovedEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var type = Enum.Parse<VoucherType>(e.Type);
        var narration = e.Narration + (string.IsNullOrEmpty(e.Reference) ? "" : " · " + e.Reference)
            + (e.VoidOf is { } of ? " · reversal of " + N(of) : " · manual " + N(e.VoucherId));
        return SourceRules.Manual(SourceRules.ManualKey(e.VoucherId), e.Date, type, e.Template, narration,
            (e.Lines ?? []).Select(l => (l.Account, l.DebitPaise, l.CreditPaise)));
    }

    // ── end ACC-2 manual ──
}
