using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Infrastructure.SqlServer.Commands;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Billing;

/// <summary>SF3-B1 SQL adapter (bill.receipt_method_change and its request, migration 4972). Every method runs inside the command transaction; the tables are append-only.</summary>
public sealed class SqlReceiptMethodChangeStore : IReceiptMethodChangeStore
{
    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The receipt method change store needs the SQL command transaction.");

    private static void P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    public async Task<string?> CurrentMethodAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT TOP (1) to_method FROM bill.receipt_method_change WHERE receipt_id = @r ORDER BY change_id DESC;");
        P(cmd, "@r", SqlDbType.BigInt, receiptId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    public async Task<int?> ReceiptTillAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT till_id FROM pay.receipt WHERE receipt_id = @r;");
        P(cmd, "@r", SqlDbType.BigInt, receiptId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is int t ? t : null;
    }

    public async Task<long?> ReceiptFolioAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT folio_id FROM pay.receipt WHERE receipt_id = @r;");
        P(cmd, "@r", SqlDbType.BigInt, receiptId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is long f ? f : null;
    }

    public async Task<long> RefundedAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT ISNULL(SUM(amount_paise), 0) FROM pay.receipt WHERE refund_of = @r AND kind = 'refund';");
        P(cmd, "@r", SqlDbType.BigInt, receiptId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task InsertRequestAsync(ICommandTransaction tx, long approvalId, string toMethod, string? reference, int? tillId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("INSERT bill.receipt_method_change_request(approval_id, to_method, reference, till_id) VALUES (@a, @m, @ref, @t);");
        P(cmd, "@a", SqlDbType.BigInt, approvalId);
        P(cmd, "@m", SqlDbType.NVarChar, toMethod, 60);
        P(cmd, "@ref", SqlDbType.NVarChar, reference, 120);
        P(cmd, "@t", SqlDbType.Int, tillId);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<ReceiptMethodChangeRequestRow?> RequestAsync(ICommandTransaction tx, long approvalId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT to_method, reference, till_id FROM bill.receipt_method_change_request WHERE approval_id = @a;");
        P(cmd, "@a", SqlDbType.BigInt, approvalId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return new ReceiptMethodChangeRequestRow(rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetInt32(2));
    }

    public async Task<long> InsertChangeAsync(ICommandTransaction tx, NewReceiptMethodChange c, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT bill.receipt_method_change(property_id, receipt_id, folio_id, kind, from_method, to_method, amount_paise, receipt_date, business_date, reason, reference, approval_id,
                requested_by, approved_by, requested_utc, approved_utc, from_cash, to_cash, cash_till_id, cash_shift_id, cash_movement_id)
            OUTPUT INSERTED.change_id
            VALUES (@p, @r, @f, @k, @from, @to, @amt, @rd, @bd, @why, @ref, @a, @rb, @ab, @ru, @au, @fc, @tc, @till, @shift, @mv);
            """);
        P(cmd, "@p", SqlDbType.Int, c.PropertyId);
        P(cmd, "@r", SqlDbType.BigInt, c.ReceiptId);
        P(cmd, "@f", SqlDbType.BigInt, c.FolioId);
        P(cmd, "@k", SqlDbType.VarChar, Hcc.Domain.Money.FolioTotals.KindCode(c.Kind), 16);
        P(cmd, "@from", SqlDbType.NVarChar, c.FromMethod, 60);
        P(cmd, "@to", SqlDbType.NVarChar, c.ToMethod, 60);
        P(cmd, "@amt", SqlDbType.BigInt, c.Amount.Value);
        P(cmd, "@rd", SqlDbType.Date, c.ReceiptDate.ToDateTime(TimeOnly.MinValue));
        P(cmd, "@bd", SqlDbType.Date, c.BusinessDate.ToDateTime(TimeOnly.MinValue));
        P(cmd, "@why", SqlDbType.NVarChar, c.Reason, 200);
        P(cmd, "@ref", SqlDbType.NVarChar, c.Reference, 120);
        P(cmd, "@a", SqlDbType.BigInt, c.ApprovalId);
        P(cmd, "@rb", SqlDbType.Int, c.RequestedBy);
        P(cmd, "@ab", SqlDbType.Int, c.ApprovedBy);
        P(cmd, "@ru", SqlDbType.DateTime2, c.RequestedUtc);
        P(cmd, "@au", SqlDbType.DateTime2, c.ApprovedUtc);
        P(cmd, "@fc", SqlDbType.Bit, c.FromCash);
        P(cmd, "@tc", SqlDbType.Bit, c.ToCash);
        P(cmd, "@till", SqlDbType.Int, c.TillId);
        P(cmd, "@shift", SqlDbType.BigInt, c.ShiftId);
        P(cmd, "@mv", SqlDbType.BigInt, c.MovementId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }
}
