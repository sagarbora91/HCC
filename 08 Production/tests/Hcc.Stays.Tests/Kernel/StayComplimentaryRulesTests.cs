using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.Stays;

namespace Hcc.Stays.Tests.Kernel;

/// <summary>
/// SF3 compstay (DEC-266; owner 19 Dec 2026): the pure rules of the complimentary stay, no database. The reason codes and the words are pinned word for word: they are the prototype's
/// (03 Prototype/src/domain/streams/comp-stay.ts CS_TEXT / csLockedText / csNightLabel; tests/stream-sf3-compstay.mjs pins the same literal strings).
/// </summary>
public class StayComplimentaryRulesTests
{
    private static HccException Fail(Action a) => Assert.Throws<HccException>(a);

    private static string ReasonOf(HccException e) => e.Details!["reason"].GetString()!;

    [Fact]
    public void SF3_COMPSTAY_the_codes_and_the_words_are_the_prototypes_word_for_word()
    {
        Assert.Equal("stay-complimentary", StayComplimentaryRules.ActionCode);
        Assert.Equal((10, 200), (StayComplimentaryRules.MinReason, StayComplimentaryRules.MaxReason));
        var table = new (string Code, string Text)[]
        {
            (StayComplimentaryRules.Reason, "Give the reason for the complimentary stay (10 to 200 characters)."),
            (StayComplimentaryRules.Status, "Only a confirmed or in-house stay can be made complimentary. For a stay that has left, raise a credit note."),
            (StayComplimentaryRules.Already, "This stay is already complimentary."),
            (StayComplimentaryRules.NotMarked, "This stay is not complimentary."),
            (StayComplimentaryRules.Pending, "A complimentary request for this stay is already waiting for approval."),
            (StayComplimentaryRules.Approver, "A complimentary stay is approved by a Manager or the Owner."),
            (StayComplimentaryRules.Invoiced, "A tax invoice has already been issued for this stay. Raise a credit note instead."),
            (StayComplimentaryRules.NoNights, "There is no open night left to change. The nights already on a closed day keep what was charged."),
            (StayComplimentaryRules.UseComplimentary, "A free stay is not a rate of ₹0. Use “Make complimentary” (reason and approval)."),
            (StayComplimentaryRules.BillCorrection, "This night was complimentary. Its approval is the record: revoke the complimentary stay first, or raise a credit note for any extra charge."),
        };
        Assert.Equal(["COMP_REASON", "COMP_STATUS", "COMP_ALREADY", "COMP_NOT_MARKED", "COMP_PENDING", "COMP_APPROVER", "COMP_INVOICED", "COMP_NO_NIGHTS", "COMP_USE_COMPLIMENTARY", "COMP_BILL_CORRECTION"],
            table.Select(t => t.Code).ToArray());
        var texts = new[]
        {
            StayComplimentaryRules.ReasonText, StayComplimentaryRules.StatusText, StayComplimentaryRules.AlreadyText, StayComplimentaryRules.NotMarkedText, StayComplimentaryRules.PendingText,
            StayComplimentaryRules.ApproverText, StayComplimentaryRules.InvoicedText, StayComplimentaryRules.NoNightsText, StayComplimentaryRules.UseComplimentaryText, StayComplimentaryRules.BillCorrectionText,
        };
        for (var i = 0; i < table.Length; i++) Assert.Equal(table[i].Text, texts[i]);
        Assert.Equal("COMP_LOCKED_PERIOD", StayComplimentaryRules.LockedPeriod);
        Assert.Equal("The change is booked on 2026-10-24, which is in a locked accounting day or GST month. Unlock it first (Owner), then try again.",
            StayComplimentaryRules.LockedPeriodText(new DateOnly(2026, 10, 24), "accounting day or GST month"));
        Assert.Equal("Room night · 2026-10-24 · Complimentary", StayComplimentaryRules.NightLabel(new DateOnly(2026, 10, 24)));
    }

    [Fact]
    public void SF3_COMPSTAY_a_reason_of_ten_to_two_hundred_characters_is_trimmed_and_shorter_or_longer_is_refused_with_COMP_REASON()
    {
        Assert.Equal("owner's guest", StayComplimentaryRules.CleanReason("  owner's guest "));
        Assert.Equal(10, StayComplimentaryRules.CleanReason("0123456789").Length);
        Assert.Equal(200, StayComplimentaryRules.CleanReason(new string('x', 200)).Length);
        foreach (var bad in new string?[] { null, "", "         ", "123456789", "  123456789  ", new string('x', 201) })
        {
            var e = Fail(() => StayComplimentaryRules.CleanReason(bad));
            Assert.Equal((HccErrorCode.VALIDATION, StayComplimentaryRules.Reason, StayComplimentaryRules.ReasonText), (e.Code, ReasonOf(e), e.Message));
        }
    }

    [Fact]
    public void SF3_COMPSTAY_the_scope_defaults_to_tonight_and_later_and_the_three_words_of_the_stay_rate_feature_pass()
    {
        Assert.Equal(StayRateScopes.TodayNext, StayComplimentaryRules.CleanScope(null));
        Assert.Equal(StayRateScopes.TodayNext, StayComplimentaryRules.CleanScope(" "));
        foreach (var s in StayRateScopes.Values) Assert.Equal(s, StayComplimentaryRules.CleanScope(s));
        Assert.Equal(HccErrorCode.VALIDATION, Fail(() => StayComplimentaryRules.CleanScope("later")).Code);
    }

    [Fact]
    public void SF3_COMPSTAY_the_last_record_on_or_before_a_night_decides_and_a_confirmed_stay_starts_at_its_arrival()
    {
        var d = new DateOnly(2026, 10, 24);
        // set from the 24th, stopped from the 26th: the 23rd is charged, the 24th and 25th are free, the 26th is charged again
        (string, DateOnly)[] log = [("set", d), ("revoke", d.AddDays(2))];
        Assert.False(StayComplimentaryRules.NightOn(log, d.AddDays(-1)));
        Assert.True(StayComplimentaryRules.NightOn(log, d));
        Assert.True(StayComplimentaryRules.NightOn(log, d.AddDays(1)));
        Assert.False(StayComplimentaryRules.NightOn(log, d.AddDays(2)));
        Assert.False(StayComplimentaryRules.NightOn([], d)); // positive control: a stay with no record is an ordinary stay
        // a later 'set' on the same date wins over an earlier 'revoke'
        Assert.True(StayComplimentaryRules.NightOn([("set", d), ("revoke", d.AddDays(1)), ("set", d.AddDays(1))], d.AddDays(1)));
        // Confirmed = from the arrival whatever the scope says; in house = the stay-rate feature's own first night
        bool Closed(DateOnly x) => x < d;
        Assert.Equal(d.AddDays(5), StayComplimentaryRules.EffectiveFrom(false, StayRateScopes.Next, d, d.AddDays(5), d.AddDays(8), Closed));
        Assert.Equal(d.AddDays(1), StayComplimentaryRules.EffectiveFrom(true, StayRateScopes.Next, d, d.AddDays(-2), d.AddDays(3), Closed));
        Assert.Equal(d, StayComplimentaryRules.EffectiveFrom(true, StayRateScopes.TodayNext, d, d.AddDays(-2), d.AddDays(3), Closed));
        Assert.Equal(d, StayComplimentaryRules.EffectiveFrom(true, StayRateScopes.All, d, d.AddDays(-2), d.AddDays(3), Closed)); // the first night not on a closed day
    }

    [Fact]
    public void SF3_COMPSTAY_a_new_rate_of_exactly_zero_is_refused_on_a_rate_change_a_move_and_an_extension()
    {
        var today = new DateOnly(2026, 10, 24);
        var tariff = new Paise(200_000);
        // rate change: the refusal text of the rule; a raise, a cut that is not zero and a rate that does not change (the 0 stays 0) are not this refusal
        var zero = new StayRateChangeInput(new Paise(0), 2, 0, StayRateScopes.TodayNext, "Long stay");
        Assert.Equal(StayComplimentaryRules.UseComplimentaryText, StayRateRules.Refusal(true, today, today.AddDays(3), tariff, 2, 0, zero, 4));
        Assert.Null(StayRateRules.Refusal(true, today, today.AddDays(3), tariff, 2, 0, new StayRateChangeInput(new Paise(1), 2, 0, StayRateScopes.TodayNext, "Long stay"), 4));
        Assert.StartsWith("Nothing changes", StayRateRules.Refusal(true, today, today.AddDays(3), new Paise(0), 2, 0, zero, 4)!);
        // move room / extend stay: the typed refusal (VALIDATION, details.reason COMP_USE_COMPLIMENTARY) with the same words
        var e = Fail(() => StayChangeRules.Rate("change", 0));
        Assert.Equal((HccErrorCode.VALIDATION, StayComplimentaryRules.UseComplimentary, StayComplimentaryRules.UseComplimentaryText), (e.Code, ReasonOf(e), e.Message));
        Assert.Equal(new RateChoice(true, 395_000), StayChangeRules.Rate("change", 395_000)); // positive control
        var neg = Fail(() => StayChangeRules.Rate("change", -5)); // a negative rate keeps its own, older refusal
        Assert.True(neg.Details is null || !neg.Details.ContainsKey("reason"));
        Assert.Equal(new RateChoice(false, null), StayChangeRules.Rate("keep", null));
    }
}
