using Hcc.Application.Commands;
using Hcc.Application.Tax;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Groups.Tests.Kernel;

/// <summary>A limit check reads the GST master once, however many nights it prices; the next check reads it again (no cache that outlives the check).</summary>
public sealed class GstOncePerCheckTests
{
    private sealed class CountingStore : IGstMasterStore
    {
        public int Versions;
        public int Tariffs;

        public Task<IReadOnlyList<GstSettingVersion>> ActiveVersionsAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct = default)
        {
            Versions++;
            return Task.FromResult<IReadOnlyList<GstSettingVersion>>(GstSeed.AllVersions.ToList());
        }

        public Task<long> MaxUnitTariffAsync(ICommandTransaction? tx, int propertyId, DateOnly from, DateOnly to, CancellationToken ct = default)
        {
            Tariffs++;
            return Task.FromResult(300_000L);
        }

        public Task<IReadOnlyList<GstVersionRow>> HistoryAsync(int propertyId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<GstSettingVersion>> LockActiveVersionsAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long> InsertVersionAsync(ICommandTransaction tx, int propertyId, string key, DateOnly effectiveFrom, long value, string reason, int principalId, DateTime utc, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GstVersionRow?> LockVersionAsync(ICommandTransaction tx, long versionId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task WithdrawVersionAsync(ICommandTransaction tx, long versionId, int principalId, DateTime utc, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task One_check_reads_the_master_once_and_prices_as_the_resolver_does()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new CountingStore();
        IGstRateResolver resolver = new GstRateResolver(store);
        var night = new DateOnly(2026, 10, 24);
        var plain = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            plain.Add((await resolver.RoomNightAsync(null, 1, night.AddDays(i), new Paise(800_000), ct)).Bps);
            plain.Add((await resolver.ChargeAsync(null, 1, night.AddDays(i), GstCategory.Food, ct)).Bps);
        }

        Assert.Equal((6, 3), (store.Versions, store.Tariffs));

        (store.Versions, store.Tariffs) = (0, 0);
        var check = resolver.ForOneCheck();
        var once = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            once.Add((await check.RoomNightAsync(null, 1, night.AddDays(i), new Paise(800_000), ct)).Bps);
            once.Add((await check.ChargeAsync(null, 1, night.AddDays(i), GstCategory.Food, ct)).Bps);
        }

        Assert.Equal((1, 1), (store.Versions, store.Tariffs));
        Assert.Equal(plain, once);

        await resolver.ForOneCheck().RoomNightAsync(null, 1, night, new Paise(800_000), ct); // the next check reads again
        Assert.Equal(2, store.Versions);
    }
}
