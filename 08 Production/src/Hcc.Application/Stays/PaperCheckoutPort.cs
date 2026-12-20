using Hcc.Application.Commands;
using Hcc.Application.Invoices;

namespace Hcc.Application.Stays;

/// <summary>PAP FIX1 2: the check-out of a stay billed on paper marks the stay "needs a paper invoice" in the same transaction (a refused <c>EnterPaperInvoice</c> afterwards leaves it marked).</summary>
public interface IPaperCheckoutPort
{
    Task MarkNeededAsync(ICommandTransaction tx, int propertyId, long folioId, DateOnly businessDate, CancellationToken ct);
}

/// <summary><see cref="IPaperCheckoutPort"/> over the paper invoice store.</summary>
public sealed class PaperCheckoutPort(IPaperInvoiceStore store) : IPaperCheckoutPort
{
    public Task MarkNeededAsync(ICommandTransaction tx, int propertyId, long folioId, DateOnly businessDate, CancellationToken ct) => store.SetNeededAsync(tx, propertyId, folioId, businessDate, ct);
}
