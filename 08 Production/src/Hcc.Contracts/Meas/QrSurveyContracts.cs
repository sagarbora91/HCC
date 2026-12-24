// SF3 lane C2 qrsurvey (owner decision D-4, 19 Dec 2026): wire contracts of the guest QR survey.
//   PUBLIC (no sign-in, rate-limited, off until the Owner switches meas.survey.qrPublic on):
//     GET  /api/v1/public/survey/status   -> PublicSurveyStatus   { open }
//     POST /api/v1/public/survey          -> PublicSurveyReceipt  { ok, message }   (Idempotency-Key optional; the page sends one)
//   STAFF (session): POST /api/v1/commands/MeasSurveyCardsIssue (Owner / Manager) and SurveyCards in GET /api/v1/meas/captures (Owner / Manager).
// The public body has NO field for a name, phone, e-mail, ID, room or stay: the token names the ROOM and nothing else. Any other member is refused (Extra).
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hcc.Contracts.Meas;

public sealed record PublicSurveyRequest(string? Token, int? Overall, int? Cleanliness, int? Staff, int? Value, int? Breakfast, int? Recommend, string? Comment, bool Consent)
{
    /// <summary>Every JSON member the record does not name. Non-empty = refused with MEAS_ID_DATA (a survey never takes personal data).</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

public sealed record PublicSurveyStatus(bool Open);

public sealed record PublicSurveyReceipt(bool Ok, string Message);

public sealed record MeasSurveyCardsIssueRequest(IReadOnlyList<string>? RotateRooms);

/// <summary>One QR card: the room number, its type and its token, when it was made / renewed / last used, today's accepted and dropped answers (the hotel's day, IST), and the attempts made with a retired card since the renewal. The card URL is the hotel's own address + <c>/#/survey/&lt;token&gt;</c>.</summary>
public sealed record MeasSurveyCardView(string Room, string RoomType, string Token, string? MadeUtc = null, string? RenewedUtc = null, string? LastUsedUtc = null,
    int AcceptedToday = 0, int RefusedToday = 0, int RetiredAttempts = 0);
