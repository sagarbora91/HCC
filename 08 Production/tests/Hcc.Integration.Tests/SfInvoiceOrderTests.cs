using System.Globalization;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF2A-INVORDER] Invoice numbers of a split stay (owner 2 Dec 2026, SFQ-15; SF-CONTRACT §5.2) end to end over HTTP: company folios first, then
/// Udhaar folios, then guest-payer folios (folio A after them), letter order within each, from the one INV series inside the checkout
/// transaction. A retried CheckoutStay (same Idempotency-Key) returns the same numbers and burns none; another checkout is refused; a credit
/// note still targets its own folio's invoice; a ₹0 folio still gets none (SFQ-8 unchanged). Prototype twin: tests/stream-sf2a-invorder.mjs.
/// Fictional data; company GSTIN 27AAPFU0939F1ZV (valid check digit).
/// </summary>
[Trait("Category", "Sql")]
public sealed class SfInvoiceOrderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Seed = """
        INSERT inv.property(code, name, time_zone, business_date) VALUES ('DEMO', N'HCC Demo Residency (fictional)', 'Asia/Kolkata', '2026-10-24');
        DECLARE @p INT = SCOPE_IDENTITY();
        UPDATE inv.property SET gstin = '27AAAAA0000A1Z2', address = N'12 Station Road, Latur (fictional)' WHERE property_id = @p;
        INSERT inv.room_type(property_id, code, max_occupancy, name, rack_rate_paise, sort_order) VALUES (@p, 'Deluxe', 3, N'Deluxe', 300000, 1);
        DECLARE @t INT = SCOPE_IDENTITY();
        INSERT inv.room(property_id, room_no, room_type_id) VALUES (@p, '201', @t);
        EXEC inv.usp_rebuild_type_night_count @p, '2026-10-01', '2027-01-01';
        SELECT @p;
        """;

    private sealed record ThreeFolios(long ReservationId, CheckInResult Stay, long FolioA, long FolioB, long FolioC);

    /// <summary>One-night stay, checked in; folio B = Udhaar credit customer (no routes), folio C = Deccan Agro (room). The night lands on C;
    /// laundry ₹500 at 18 % on B (explicit); ironing ₹200 at 18 % on A when <paramref name="chargeA"/>. Every folio settled by UPI.</summary>
    private static async Task<ThreeFolios> SettledStayAsync(HccServer s, EndToEndTests.Staff staff, bool chargeA)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-25", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation",
            new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Invoice Order Guest (fictional)", "9800000701"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Invoice Order Guest (fictional)", "9800000701", Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1701")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);

        var payer = Convert.ToInt64(await s.ScalarAsync($"""
            INSERT gst.guest(property_id, full_name, phone, origin, created_utc) VALUES ({s.PropertyId}, N'Udhaar Customer (fictional)', '9800000702', 'manual', SYSUTCDATETIME());
            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """, Ct), CultureInfo.InvariantCulture);
        await Wire.CommandAsync<object>(staff.Owner, "SetGuestCreditAccount", new { guestId = payer, limitPaise = 1_000_000L, active = true }, Ct);
        var key = (string)(await s.ScalarAsync($"SELECT customer_key FROM gst.guest_credit_account WHERE guest_id = {payer}", Ct))!;
        var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "udhaar", null, key, null, null, [], "Udhaar customer pays the laundry"), Ct);
        var company = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany",
            new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", "27AAPFU0939F1ZV", City: "Latur", CreditLimitPaise: 5_000_000), Ct);
        var c = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio",
            new OpenFolioRequest(booking.ReservationId, "company", company.CompanyId, null, null, null, ["room"], "Company pays the room"), Ct);
        Assert.Equal(("B", "C"), (b.Letter, c.Letter));

        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(b.FolioId, "Laundry", 50000, "laundry", ExplicitFolio: true), Ct);
        if (chargeA) await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(stay.FolioId, "Ironing", 20000, "laundry", ExplicitFolio: true), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 24)), Ct);
        await EndToEndTests.CloseDayAsync(s, staff.Owner, new DateOnly(2026, 10, 24));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {c.FolioId} AND kind = 'room'", Ct));

        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{booking.ReservationId}/summary", Ct);
        foreach (var f in summary.Where(f => !f.Removed && f.BalancePaise > 0))
            await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(f.FolioId, "payment", "UPI", f.BalancePaise, "UPI-" + f.Letter, null), Ct);
        return new ThreeFolios(booking.ReservationId, stay, stay.FolioId, b.FolioId, c.FolioId);
    }

    private static async Task<string?> NoOfAsync(HccServer s, long folioId) =>
        await s.ScalarAsync($"SELECT invoice_no FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {folioId}", Ct) as string;

    private static async Task<int> SeqOfAsync(HccServer s, long folioId) =>
        await s.CountAsync($"SELECT seq FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {folioId}", Ct);

    [Fact]
    public async Task SF2A_INVORDER_company_then_udhaar_then_guest_retry_burns_nothing_credit_note_targets_its_folio()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await SettledStayAsync(s, staff, chargeA: true);

        var checkout = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion), Ct, key: "sf2a-co-1");
        var (noA, noB, noC) = (await NoOfAsync(s, r.FolioA), await NoOfAsync(s, r.FolioB), await NoOfAsync(s, r.FolioC));
        Assert.Equal(new[] { noC!, noB!, noA! }, checkout.InvoiceNos);
        var (sc, sb, sa) = (await SeqOfAsync(s, r.FolioC), await SeqOfAsync(s, r.FolioB), await SeqOfAsync(s, r.FolioA));
        Assert.Equal((sc + 1, sc + 2), (sb, sa));
        Assert.Equal(("B2B", "B2C", "B2C"), ((string)(await s.ScalarAsync($"SELECT supply_type FROM ivc.invoice WHERE source_id = {r.FolioC} AND source_kind = 'folio'", Ct))!,
            (string)(await s.ScalarAsync($"SELECT supply_type FROM ivc.invoice WHERE source_id = {r.FolioB} AND source_kind = 'folio'", Ct))!,
            (string)(await s.ScalarAsync($"SELECT supply_type FROM ivc.invoice WHERE source_id = {r.FolioA} AND source_kind = 'folio'", Ct))!));

        // Retry with the same key: the same answer, no new invoice, no number burnt.
        var replay = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion), Ct, key: "sf2a-co-1");
        Assert.Equal(checkout.InvoiceNos, replay.InvoiceNos);
        Assert.Equal(3, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
        // Another checkout (new key) is refused and changes nothing.
        await Wire.CommandFailsAsync(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion), System.Net.HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal(3, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
        Assert.Equal(sa, await s.CountAsync("SELECT MAX(seq) FROM ivc.invoice", Ct));
        Assert.Equal(new[] { noA, noB, noC }, new[] { await NoOfAsync(s, r.FolioA), await NoOfAsync(s, r.FolioB), await NoOfAsync(s, r.FolioC) });

        // A credit note on the guest folio A (now the highest number) refers to A's own invoice, not the stay's lowest.
        var invA = await s.CountAsync($"SELECT invoice_id FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioA}", Ct);
        var cn = await Wire.CommandAsync<CreditNoteRequestResult>(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "amount", "Ironing not done", 10000), Ct);
        Assert.Equal(invA, await s.CountAsync($"SELECT invoice_id FROM ivc.credit_note_request WHERE request_id = {cn.RequestId}", Ct));
        if (cn.CreditNoteId is { } noteId)
            Assert.Equal(invA, await s.CountAsync($"SELECT invoice_id FROM ivc.credit_note WHERE credit_note_id = {noteId}", Ct));
    }

    [Fact]
    public async Task SF2A_INVORDER_zero_guest_folio_gets_no_invoice_company_then_udhaar_numbered()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await SettledStayAsync(s, staff, chargeA: false);

        var checkout = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion), Ct);
        Assert.Null(await NoOfAsync(s, r.FolioA)); // SFQ-8 unchanged in this lane: a ₹0 folio gets no tax invoice
        var (noB, noC) = (await NoOfAsync(s, r.FolioB), await NoOfAsync(s, r.FolioC));
        Assert.Equal(new[] { noC!, noB! }, checkout.InvoiceNos);
        Assert.Equal(await SeqOfAsync(s, r.FolioC) + 1, await SeqOfAsync(s, r.FolioB));
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
    }
}
