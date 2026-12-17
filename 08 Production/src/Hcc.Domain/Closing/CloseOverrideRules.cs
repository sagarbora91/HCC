using System.Globalization;
using Hcc.Domain.Errors;

namespace Hcc.Domain.Closing;

/// <summary>
/// SF2A-CLOSEBLOCK (owner answer QWQ-1, 2 Dec 2026): three checks block the day close — open POS checks, key cards not cancelled for departed
/// rooms, backup not OK today — and the Owner or the Manager may close past them with a written reason. Twin of the prototype's
/// <c>closingOverride*</c> helpers in <c>03 Prototype/src/domain/streams/closing-override.ts</c>. The override never passes any other check
/// (<see cref="CloseRules.Overridable"/> lists the three).
/// </summary>
public static class CloseOverrideRules
{
    public const int MinReasonLength = 10;
    public const int MaxReasonLength = 300;

    /// <summary>The typed codes (details.reason of the refusal; the prototype uses the same names as its error codes).</summary>
    public const string PosOpen = "CLOSE_POS_OPEN";
    public const string KeysOpen = "CLOSE_KEYS_OPEN";
    public const string BackupNotOk = "CLOSE_BACKUP_NOT_OK";

    /// <summary>SF3-SMALLFIX: the switch <c>meas.daily.blockClose</c> is on and a daily-control measurement has open exceptions. Never overridable.</summary>
    public const string MeasExceptions = "CLOSE_MEAS_EXCEPTIONS";

    /// <summary>The typed code of an overridable check id; null for any other check.</summary>
    public static string? ReasonCode(string checkId) => checkId switch
    {
        CloseRules.Pos => PosOpen,
        CloseRules.Keys => KeysOpen,
        CloseRules.Backup => BackupNotOk,
        CloseRules.Meas => MeasExceptions, // typed code of a refusal, but NOT in CloseRules.Overridable
        _ => null,
    };

    /// <summary>The written reason, trimmed: at least <see cref="MinReasonLength"/> characters after trimming (VALIDATION otherwise).</summary>
    public static string EnsureReason(string? reason)
    {
        var r = reason?.Trim() ?? string.Empty;
        if (r.Length < MinReasonLength)
            throw HccException.Validation($"Write the reason for closing past these checks: at least {MinReasonLength} characters.");
        if (r.Length > MaxReasonLength) throw HccException.Validation($"Keep the reason to {MaxReasonLength} characters.");
        return r;
    }

    /// <summary>"POS checks (1), key cards (rooms 101, 102), backup not OK" — the plain list the audit log, the closing record and the digest print.</summary>
    public static string Describe(IEnumerable<PreflightCheckSummary> open) =>
        string.Join(", ", open.Select(o => o.Id switch
        {
            CloseRules.Pos => $"POS checks ({o.Count})",
            CloseRules.Keys => "key cards (rooms " + string.Join(", ", o.Labels.Select(RoomOf)) + ")",
            CloseRules.Backup => "backup not OK",
            _ => o.Id,
        }));

    /// <summary>"Room 101 · departed, key card still active" → "101".</summary>
    private static string RoomOf(string label)
    {
        var rest = label.StartsWith("Room ", StringComparison.Ordinal) ? label[5..] : label;
        var i = rest.IndexOf(' ', StringComparison.Ordinal);
        return i < 0 ? rest : rest[..i];
    }

    public sealed record PreflightCheckSummary(string Id, int Count, IReadOnlyList<string> Labels);

    /// <summary>Backup line of the checklist and the close (the night-audit line's threshold): the last good backup finished on the business date or later
    /// in hotel time (a close after midnight still sees the 02:00 run of the next calendar day), and the latest run did not fail after it. No run recorded at all = backups are not configured here: it blocks (override available).</summary>
    public static (bool Ok, string Detail) BackupState(DateTime? lastGoodLocal, bool lastRunFailed, DateOnly businessDate)
    {
        var ok = lastGoodLocal is { } g && DateOnly.FromDateTime(g) >= businessDate && !lastRunFailed;
        if (ok) return (true, $"Backup at {lastGoodLocal:HH:mm}");
        if (lastGoodLocal is not { } at) return (false, lastRunFailed ? "The last backup run failed; no good backup recorded" : "No backup recorded");
        var when = at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return (false, lastRunFailed ? $"The last backup run failed · last good backup {when}" : $"Last good backup {when}");
    }
}
