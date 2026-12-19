using Hcc.Domain.Errors;
using Hcc.Domain.GuestIds;

namespace Hcc.Operations.Meas;

/// <summary>
/// F12 MEAS guest captures (MEAS-CONTRACT §2): the rules of the survey, the monthly review figures and the root-cause list. Mirrors
/// <c>03 Prototype/src/domain/streams/services.ts</c> (block F12-CAP-GUEST: gsvSurveyProblem, gsvReviewProblem, gsvRootCauseListProblem).
/// A survey never stores ID data or guest identity: <see cref="SurveyInput"/> has no such field, and the comment is refused when it looks
/// like an ID number. Every refusal carries the MEAS reason in <c>details.reason</c> next to the shared VALIDATION code.
/// </summary>
public static class GuestRules
{
    public const string ItemSurvey = "meas.guest.survey";
    public const string ItemReputation = "meas.guest.reputation";
    public const string ItemRecovery = "meas.guest.recovery";
    public const string ItemRepeat = "meas.guest.repeat";
    public const int CommentMax = 500;
    public const int QrWindowMinutes = 10;
    public const int QrMax = 10;
    public const int LoyaltyTagMax = 20;
    // SF3-C2 qrsurvey (owner decision D-4, 19 Dec 2026): the login-free QR survey route. Twin of 03 Prototype/src/domain/streams/services.ts (GSV_QR_PUBLIC_KEY, GSV_PUBLIC_COMMENT_MAX, GSV_QR_TOKEN_LIMIT, GSV_QR_IP_LIMIT).
    public const string QrPublicSwitch = "meas.survey.qrPublic";
    public const int PublicCommentMax = 300;
    public const int QrTokenMax = 5;
    public const int QrIpMax = 30;
    public const string QrDailyCapKey = "meas.survey.qrDailyCap";
    public const int QrDailyCapDefault = 20;
    public const string GuestAddressKey = "meas.survey.guestAddress";
    public const string AddressMissing = "Set the guest-facing address of the hotel server (for example https://hcc-hotel:5443) in Master configuration › Measurement reports before the survey cards are made or printed.";
    public const string AddressScheme = "The guest-facing address must start with https:// or http://.";
    public const string AddressLocal = "The guest-facing address is this device itself (localhost); guests cannot reach it. Use the hotel server's network name.";
    public const string ContactInComment = "The comment looks like a phone number or an e-mail address. A survey never stores personal data.";
    public const string PublicClosedMessage = "The survey is closed.";
    public const string PublicThanks = "Thank you. Your answers were received.";
    // /SF3-C2
    public static readonly string[] Channels = ["qr", "desk", "link"];
    public static readonly string[] Platforms = ["google", "agoda", "makemytrip", "booking", "other"];

    /// <summary>The only fields a survey carries. No name, phone, ID number or photo exists in this type (and no column in meas.survey).</summary>
    public sealed record SurveyInput(string Via, int Overall, int Cleanliness, int Staff, int Value, int? Breakfast, int Recommend, string? Comment, bool Consent);

    public sealed record ReviewInput(string Month, string Platform, int Count, decimal AvgScore, decimal? Score12m, int Responded, string? Themes);

    public sealed record RootCauseRow(string Code, string Label, bool Active);

    /// <summary>First problem of a survey as <c>(reason, message)</c>; null = valid.</summary>
    public static (string Reason, string Message)? SurveyProblem(SurveyInput s)
    {
        if (Array.IndexOf(Channels, s.Via) < 0) return ("MEAS_VALIDATION", "Channel must be qr, desk or link.");
        if (!s.Consent) return ("MEAS_NO_CONSENT", "The guest must agree to the answers being kept (consent) before they are saved.");
        foreach (var (name, v) in new[] { ("overall", s.Overall), ("cleanliness", s.Cleanliness), ("staff", s.Staff), ("value", s.Value) })
            if (v is < 1 or > 5) return ("MEAS_VALIDATION", $"{name}: a whole score from 1 to 5.");
        if (s.Breakfast is < 1 or > 5) return ("MEAS_VALIDATION", "breakfast: a whole score from 1 to 5.");
        if (s.Recommend is < 0 or > 10) return ("MEAS_VALIDATION", "recommend: a whole score from 0 to 10.");
        if (s.Comment is { } c)
        {
            if (c.Length > CommentMax) return ("MEAS_VALIDATION", $"The comment is at most {CommentMax} characters.");
            if (GuestIdRules.LooksLikeIdNumber(c)) return ("MEAS_ID_DATA", "The comment looks like an ID number. A survey never stores ID data.");
        }
        return null;
    }

    // SF3-C2 qrsurvey: the public page takes the same answers as the desk form, but its comment is at most PublicCommentMax characters.
    public static (string Reason, string Message)? PublicSurveyProblem(SurveyInput s)
    {
        if (s.Comment is { } c && c.Length > PublicCommentMax) return ("MEAS_VALIDATION", $"The comment is at most {PublicCommentMax} characters.");
        if (s.Via != "qr") return ("MEAS_VALIDATION", "Channel must be qr.");
        if (SurveyProblem(s) is { } p) return p;
        return s.Comment is { } text && LooksLikeContact(text) ? ("MEAS_ID_DATA", ContactInComment) : null;
    }

    /// <summary>An e-mail address, or a run of digits (spaces, dashes, dots and brackets allowed) holding 10 or more digits. Twin of the prototype's gsvLooksLikeContact.</summary>
    public static bool LooksLikeContact(string text)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(text, "[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,}")) return true;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "\\+?[0-9][0-9 ()\\-.]{7,}[0-9]"))
            if (m.Value.Count(ch => ch is >= '0' and <= '9') >= 10) return true;
        return false;
    }

    /// <summary>Null = the address can go on a guest card. The Master configuration value must be a reachable http(s) address, not this device. Twin of the prototype's gsvGuestAddressProblem.</summary>
    public static string? GuestAddressProblem(string? address)
    {
        var a = (address ?? string.Empty).Trim();
        if (a.Length == 0) return AddressMissing;
        if (!Uri.TryCreate(a, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return AddressScheme;
        var h = u.Host.ToLowerInvariant();
        if (h is "localhost" or "0.0.0.0" or "::1" or "[::1]" || h.EndsWith(".localhost", StringComparison.Ordinal) || h.StartsWith("127.", StringComparison.Ordinal)) return AddressLocal;
        return null;
    }
    // /SF3-C2

    public static string? ReviewProblem(ReviewInput r)
    {
        if (r.Month.Length != 7 || r.Month[4] != '-' || !int.TryParse(r.Month.AsSpan(0, 4), out _) || !int.TryParse(r.Month.AsSpan(5, 2), out var mm) || mm is < 1 or > 12)
            return "Month must be yyyy-MM.";
        if (Array.IndexOf(Platforms, r.Platform) < 0) return "Choose a platform: Google, Agoda, MakeMyTrip, Booking.com or other.";
        if (r.Count is < 0 or > 100000) return "Review count is a whole number.";
        if (r.AvgScore is < 0 or > 5) return "Average score is 0 to 5.";
        if (r.Score12m is < 0 or > 5) return "12-month score is 0 to 5.";
        if (r.Responded < 0 || r.Responded > r.Count) return "Responded is a whole number, not above the review count.";
        if (r.Themes is { } t && (t.Length > 200 || GuestIdRules.LooksLikeIdNumber(t))) return "Themes: short text (200 characters), no ID numbers.";
        return null;
    }

    public static string? RootCauseListProblem(IReadOnlyList<RootCauseRow>? rows)
    {
        if (rows is null || rows.Count is 0 or > 30) return "Give 1 to 30 root causes.";
        var seen = new HashSet<string>();
        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.Code) || r.Code.Length > 12 || !r.Code.All(ch => ch is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-'))
                return "A code is 1 to 12 capital letters or digits.";
            if (!seen.Add(r.Code)) return $"Code {r.Code} is repeated.";
            if (string.IsNullOrWhiteSpace(r.Label) || r.Label.Length > 40) return $"{r.Code}: a label of up to 40 characters.";
        }
        return null;
    }

    /// <summary>True when the public QR page has already taken <see cref="QrMax"/> answers inside the last <see cref="QrWindowMinutes"/> minutes.</summary>
    public static bool RateLimited(IEnumerable<DateTime> qrAnswerTimesUtc, DateTime nowUtc) =>
        qrAnswerTimesUtc.Count(t => t > nowUtc.AddMinutes(-QrWindowMinutes)) >= QrMax;

    public static int? Nps(IReadOnlyCollection<int> recommend) =>
        recommend.Count == 0 ? null : (int)Math.Round((recommend.Count(x => x >= 9) - recommend.Count(x => x <= 6)) * 100.0 / recommend.Count, MidpointRounding.AwayFromZero);

    /// <summary>Throws the platform's VALIDATION error with <c>details.reason</c> = the MEAS reason.</summary>
    public static void EnsureSurvey(SurveyInput s)
    {
        if (SurveyProblem(s) is not { } p) return;
        throw new HccException(Hcc.Contracts.HccErrorCode.VALIDATION, p.Message, new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["reason"] = System.Text.Json.JsonSerializer.SerializeToElement(p.Reason),
        });
    }
}
