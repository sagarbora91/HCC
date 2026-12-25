using Hcc.Application.Commands;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Application.Tax;

/// <summary>PERM ids of the GST master (DEC-058: money/tax settings are Owner-only; Tech admin read-only; role matrix v2, DEC-079).</summary>
public static class TaxPermissions
{
    /// <summary>Change money and tax configuration (PERM-CFG-003): Owner only.</summary>
    public const string Configuration = "PERM-CFG-003";

    /// <summary>Read the configuration hub (PERM-CFG-001): Owner, Tech admin (view).</summary>
    public const string ConfigurationView = "PERM-CFG-001";
}

/// <summary>
/// DEC-069 GST rate resolver (replaces the DEC-039 <c>ITaxRateSource</c>). Room nights are tested per unit per night on the
/// actual price charged; other charges by category. Reads the dated master on every call (no cache: an Owner change applies
/// to the next posting). Posted lines keep their stored snapshot — only new postings consult the resolver.
/// </summary>
public interface IGstRateResolver
{
    /// <remarks>
    /// Pass the command transaction when there is one: the master and the specified-premises inputs are then read inside it (the
    /// database runs READ COMMITTED with locks, so a second connection could wait on rows the command itself has written).
    /// </remarks>
    Task<GstRate> RoomNightAsync(ICommandTransaction? tx, int propertyId, DateOnly night, Paise chargedPerUnit, CancellationToken ct = default);

    /// <summary>Each night of [from, to) at one nightly price (quotes, agreed-night snapshots): one master read, one rate per night.</summary>
    Task<IReadOnlyList<(DateOnly Night, GstRate Rate)>> RoomNightsAsync(ICommandTransaction? tx, int propertyId, DateOnly from, DateOnly to, Paise nightly, CancellationToken ct = default);

    /// <summary>Food, laundry, banquet or other service supplied on <paramref name="date"/> (room → VALIDATION; use <see cref="RoomNightAsync"/>).</summary>
    Task<GstRate> ChargeAsync(ICommandTransaction? tx, int propertyId, DateOnly date, GstCategory category, CancellationToken ct = default);

    /// <summary>A resolver for ONE limit check: through it the master (and the specified-premises tariff) is read once, however many nights are priced.
    /// It belongs to that check only and must not be kept: the next check reads again, so an Owner change applies at once.</summary>
    IGstRateResolver ForOneCheck() => this;
}

/// <summary>A stored master version as listed in the history (seed rows have no principal).</summary>
public sealed record GstVersionRow(long VersionId, int? PropertyId, string Key, DateOnly EffectiveFrom, long Value, string Source, string Status,
    string? Reason, int? ChangedBy, DateTime ChangedUtc, int? WithdrawnBy, DateTime? WithdrawnUtc);

/// <summary>Persistence of the GST master (tax schema, migration 0600).</summary>
public interface IGstMasterStore
{
    /// <summary>Active versions for the property (its own rows + the statutory seed rows); inside <paramref name="tx"/> when given, else on the store's own connection.</summary>
    Task<IReadOnlyList<GstSettingVersion>> ActiveVersionsAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct = default);

    /// <summary>Highest nightly tariff of any accommodation unit in force on any day of [from, to] (rack rate, dated tariffs and posted room nights).</summary>
    Task<long> MaxUnitTariffAsync(ICommandTransaction? tx, int propertyId, DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<IReadOnlyList<GstVersionRow>> HistoryAsync(int propertyId, CancellationToken ct = default);

    // Command side (inside the command transaction).
    Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default);

    /// <summary>Active versions under UPDLOCK + HOLDLOCK on the key (serializes concurrent changes of one setting).</summary>
    Task<IReadOnlyList<GstSettingVersion>> LockActiveVersionsAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default);

    Task<long> InsertVersionAsync(ICommandTransaction tx, int propertyId, string key, DateOnly effectiveFrom, long value, string reason, int principalId, DateTime utc, CancellationToken ct = default);

    Task<GstVersionRow?> LockVersionAsync(ICommandTransaction tx, long versionId, CancellationToken ct = default);

    Task WithdrawVersionAsync(ICommandTransaction tx, long versionId, int principalId, DateTime utc, CancellationToken ct = default);
}

/// <summary>Per-charge GST snapshot (category, ITC, CGST/SGST split) written beside <c>bill.charge</c> in the posting transaction.</summary>
public sealed record GstChargeSnapshot(long ChargeId, GstCategory Category, int Bps, bool Itc, Paise Tax, Paise Cgst, Paise Sgst, string Rule);

public interface IGstChargeSnapshots
{
    Task RecordAsync(ICommandTransaction tx, GstChargeSnapshot snapshot, CancellationToken ct = default);

    /// <summary>The snapshot of a posted charge inside the transaction (reversals copy the original's category / ITC).</summary>
    Task<GstChargeSnapshot?> FindAsync(ICommandTransaction tx, long chargeId, CancellationToken ct = default);
}

/// <summary>The resolver over the dated master (<see cref="IGstMasterStore"/>) and the pure rules (<see cref="GstMaster"/>).</summary>
public sealed class GstRateResolver(IGstMasterStore store) : IGstRateResolver
{
    public IGstRateResolver ForOneCheck() => new GstRateResolver(new OnceGstStore(store));

    public async Task<GstMaster> MasterAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct = default)
        => new(await store.ActiveVersionsAsync(tx, propertyId, ct).ConfigureAwait(false));

    public async Task<GstRate> RoomNightAsync(ICommandTransaction? tx, int propertyId, DateOnly night, Paise chargedPerUnit, CancellationToken ct = default)
        => (await MasterAsync(tx, propertyId, ct).ConfigureAwait(false)).RoomNight(night, chargedPerUnit);

    public async Task<IReadOnlyList<(DateOnly Night, GstRate Rate)>> RoomNightsAsync(ICommandTransaction? tx, int propertyId, DateOnly from, DateOnly to, Paise nightly, CancellationToken ct = default)
    {
        var master = await MasterAsync(tx, propertyId, ct).ConfigureAwait(false);
        var list = new List<(DateOnly, GstRate)>();
        for (var d = from; d < to; d = d.AddDays(1)) list.Add((d, master.RoomNight(d, nightly)));
        return list;
    }

    public async Task<GstRate> ChargeAsync(ICommandTransaction? tx, int propertyId, DateOnly date, GstCategory category, CancellationToken ct = default)
    {
        var master = await MasterAsync(tx, propertyId, ct).ConfigureAwait(false);
        return category switch
        {
            GstCategory.Room => throw Hcc.Domain.Errors.HccException.Validation("Room nights are taxed per night on the charged price."),
            GstCategory.Food => master.Food(date, await SpecifiedAsync(tx, master, propertyId, date, ct).ConfigureAwait(false)),
            _ => master.Service(date, category),
        };
    }

    public async Task<GstSpecifiedPremises> SpecifiedAsync(ICommandTransaction? tx, GstMaster master, int propertyId, DateOnly date, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(master);
        var prev = FinancialYear.Of(date).Previous;
        var max = await store.MaxUnitTariffAsync(tx, propertyId, prev.From, prev.To, ct).ConfigureAwait(false);
        return master.SpecifiedPremises(date, max);
    }
}

/// <summary>The two reads of <see cref="GstRateResolver"/> kept for the length of one check (<see cref="IGstRateResolver.ForOneCheck"/>); everything else goes to the store.</summary>
internal sealed class OnceGstStore(IGstMasterStore inner) : IGstMasterStore
{
    private readonly Dictionary<int, IReadOnlyList<GstSettingVersion>> _versions = [];
    private readonly Dictionary<(int, DateOnly, DateOnly), long> _tariffs = [];

    public async Task<IReadOnlyList<GstSettingVersion>> ActiveVersionsAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct = default)
        => _versions.TryGetValue(propertyId, out var v) ? v : _versions[propertyId] = await inner.ActiveVersionsAsync(tx, propertyId, ct).ConfigureAwait(false);

    public async Task<long> MaxUnitTariffAsync(ICommandTransaction? tx, int propertyId, DateOnly from, DateOnly to, CancellationToken ct = default)
        => _tariffs.TryGetValue((propertyId, from, to), out var t) ? t : _tariffs[(propertyId, from, to)] = await inner.MaxUnitTariffAsync(tx, propertyId, from, to, ct).ConfigureAwait(false);

    public Task<IReadOnlyList<GstVersionRow>> HistoryAsync(int propertyId, CancellationToken ct = default) => inner.HistoryAsync(propertyId, ct);
    public Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default) => inner.BusinessDateAsync(tx, propertyId, ct);
    public Task<IReadOnlyList<GstSettingVersion>> LockActiveVersionsAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default) => inner.LockActiveVersionsAsync(tx, propertyId, ct);
    public Task<long> InsertVersionAsync(ICommandTransaction tx, int propertyId, string key, DateOnly effectiveFrom, long value, string reason, int principalId, DateTime utc, CancellationToken ct = default)
        => inner.InsertVersionAsync(tx, propertyId, key, effectiveFrom, value, reason, principalId, utc, ct);
    public Task<GstVersionRow?> LockVersionAsync(ICommandTransaction tx, long versionId, CancellationToken ct = default) => inner.LockVersionAsync(tx, versionId, ct);
    public Task WithdrawVersionAsync(ICommandTransaction tx, long versionId, int principalId, DateTime utc, CancellationToken ct = default) => inner.WithdrawVersionAsync(tx, versionId, principalId, utc, ct);
}
