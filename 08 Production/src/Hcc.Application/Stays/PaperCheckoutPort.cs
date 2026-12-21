using Hcc.Application.Commands;
using Hcc.Application.Invoices;

namespace Hcc.Application.Stays;

/// <summary>PAP FIX1 2: the check-out of a stay billed on paper marks the stay "needs a paper invoice" in the same transaction (a refused <c>EnterPaperInvoice</c> afterwards leaves it marked).</summary>
public interface IPaperCheckoutPort
{
    Task MarkNeededAsync(ICommandTransaction tx, int propertyId, long folioId, DateOnly businessDate, CancellationToken ct);
}

/// <summary><see cref="IPaperCheckoutPort"/> over the paper invoice store.</summary>
public sealed class PaperCheckoutPort(IPaperInvoiceStore store, IPaperReentryStore outages) : IPaperCheckoutPort
{
    public async Task MarkNeededAsync(ICommandTransaction tx, int propertyId, long folioId, DateOnly businessDate, CancellationToken ct)
    {
        // audit S1: a paper check-out needs an open outage once one is on record (the mark and the check-out roll back together when it is refused)
        await PaperOutageGuard.EnsureAsync(outages, tx, propertyId, businessDate, businessDate, ct).ConfigureAwait(false);
        await store.SetNeededAsync(tx, propertyId, folioId, businessDate, ct).ConfigureAwait(false);
    }
}
