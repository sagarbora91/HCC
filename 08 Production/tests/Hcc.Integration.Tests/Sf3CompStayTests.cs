using System.Net;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF3-C1] The complimentary stay over HTTP with the real composition (part 2: the two commands are mapped). The golden stay of SF-GOLDEN: Housekeeping is refused; a short reason is refused with the
/// prototype's words (COMP_REASON); Reception asks (a pending 'stay-complimentary' approval, nothing changes and the stay has no record); Reception cannot decide it; the Owner approves through DecideApproval;
/// the folio read then carries the record (who asked, who approved, why) and the Rs 0 lines with their memo; the Owner revokes with a reason (applied in the same step).
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3CompStayTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The golden seed with a second Deluxe room (202) for the stay whose nights are all still open.</summary>
    private static readonly string Seed = SfGoldenTests.Seed.Replace("VALUES (@p, '201', @t);", "VALUES (@p, '201', @t), (@p, '202', @t);", StringComparison.Ordinal);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    [Fact]
    public async Task SF3_COMPSTAY_over_HTTP_Reception_asks_the_Owner_approves_and_the_folio_read_carries_the_record_and_the_memo()
    {
        var fx = SfGoldenTests.Fixture();
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        await SfGoldenTests.RunAsync(s, staff, fx, checkout: false); // three nights on closed days: the business date is now 27 Oct 2026
        // a second stay with every night still open
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-27", "2026-10-29", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Comp Http Guest (fictional)", "9800000302"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Comp Http Guest (fictional)", "9800000302", Address: "5 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1302")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var r = (ReservationId: booking.ReservationId, FolioA: stay.FolioId);
        const string why = "owner's guest";
        var before = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        Assert.Null(before.Complimentary); // an ordinary stay: no record on the wire

        await Wire.CommandFailsAsync(staff.Housekeeper, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, why), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
        var shortReason = await Wire.CommandFailsAsync(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, "free"), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("COMP_REASON", ReasonOf(shortReason));

        var req = await Wire.CommandAsync<StayComplimentaryResult>(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, why), Ct);
        Assert.Equal("PendingApproval", req.Status);
        var mid = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        Assert.Null(mid.Complimentary);                                  // positive control: a pending request changes nothing
        Assert.Equal(before.Totals, mid.Totals);
        var apr = mid.Approvals.Single(a => a.ApprovalId == req.ApprovalId);
        Assert.Equal("stay-complimentary", apr.Action);
        await Wire.CommandFailsAsync(staff.Reception, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "self", apr.Version), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);

        var decided = await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        Assert.Equal(("stay-complimentary", "Executed"), (decided.Action, decided.Status));
        var after = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        var rec = Assert.Single(after.Complimentary!);
        Assert.Equal(("set", why), (rec.Kind, rec.Reason));
        // the night run now posts the free night: Rs 0.00, no GST, the agreed rate as memo (PostRoomNightAsync calls the posting helper)
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 27)), Ct);
        var night = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal((0L, 0, 0L), (night.AmountPaise, night.TaxBps, night.TaxPaise));
        Assert.True(night.MemoPaise > 0);

        var again = await Wire.CommandFailsAsync(staff.Owner, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, why), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("COMP_ALREADY", ReasonOf(again));
        var rev = await Wire.CommandAsync<StayComplimentaryResult>(staff.Owner, "RevokeStayComplimentary", new RevokeStayComplimentaryRequest(r.ReservationId, "guest will pay from tonight"), Ct);
        Assert.Equal("Applied", rev.Status);
        Assert.Equal(["set", "revoke"], (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct)).Complimentary!.Select(x => x.Kind).ToArray());
    }
}
