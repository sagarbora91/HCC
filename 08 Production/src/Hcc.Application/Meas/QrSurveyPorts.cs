// SF3 lane C2 qrsurvey: the token table of the guest QR survey (migration 4988, meas.survey_token). Kept in its own port so the capture ports stay as they were.
using Hcc.Application.Commands;
using Hcc.Contracts.Meas;

namespace Hcc.Application.Meas;

public interface IMeasSurveyTokenStore
{
    /// <summary>The room type code of the room that holds this token; null when no room does (unknown or rotated-out token). Reads no stay, no guest, no booking.</summary>
    Task<string?> RoomTypeOfTokenAsync(int propertyId, string token, CancellationToken ct = default);

    /// <summary>Every room with its token (a room without one is not listed). Owner / Manager reads only.</summary>
    Task<IReadOnlyList<MeasSurveyCardView>> CardsAsync(int propertyId, CancellationToken ct = default);

    /// <summary>Creates a token for every room that has none and replaces the token of each room number in <paramref name="rotate"/>. Returns (created, rotated, unknown room numbers).</summary>
    Task<(int Created, int Rotated, IReadOnlyList<string> Unknown)> IssueAsync(ICommandTransaction tx, IReadOnlyList<string> rotate, Func<string> newToken, int by, CancellationToken ct = default);
}
