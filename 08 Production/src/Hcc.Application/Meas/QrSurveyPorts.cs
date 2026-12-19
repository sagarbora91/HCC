// SF3 lane C2 qrsurvey: the token tables of the guest QR survey (migrations 4988 and 4989: meas.survey_token, meas.survey_token_retired, meas.survey_token_day).
using Hcc.Application.Commands;
using Hcc.Contracts.Meas;

namespace Hcc.Application.Meas;

/// <summary>The room a current token belongs to (its id is for the counters only; it never goes onto a survey row).</summary>
public sealed record SurveyTokenHit(int RoomId, string RoomType);

public interface IMeasSurveyTokenStore
{
    /// <summary>The room that holds this CURRENT token; null when none does. Reads no stay, no guest, no booking.</summary>
    Task<SurveyTokenHit?> FindAsync(int propertyId, string token, CancellationToken ct = default);

    /// <summary>When the token is one a renewal replaced: counts the attempt on its room's card (retired_attempts). Does nothing for any other value.</summary>
    Task NoteRetiredAttemptAsync(int propertyId, string token, CancellationToken ct = default);

    /// <summary>Inside the survey transaction: true = this answer is within the card's daily cap (accepted today +1, last used = now); false = over the cap (refused today +1, nothing else).</summary>
    Task<bool> TakeDaySlotAsync(ICommandTransaction tx, int roomId, DateOnly day, int cap, DateTime nowUtc, CancellationToken ct = default);

    /// <summary>Every room with its token, dates and counters (a room without a token is not listed). Owner / Manager reads only.</summary>
    Task<IReadOnlyList<MeasSurveyCardView>> CardsAsync(int propertyId, DateOnly today, CancellationToken ct = default);

    /// <summary>Creates a token for every room that has none and replaces the token of each room number in <paramref name="rotate"/> (the old one is remembered as retired). Returns (created, rotated, unknown room numbers).</summary>
    Task<(int Created, int Rotated, IReadOnlyList<string> Unknown)> IssueAsync(ICommandTransaction tx, IReadOnlyList<string> rotate, Func<string> newToken, int by, CancellationToken ct = default);
}
