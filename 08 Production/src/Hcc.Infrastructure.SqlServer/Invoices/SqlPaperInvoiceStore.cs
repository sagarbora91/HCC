using System.Data;
using Hcc.Application.Commands;
using Hcc.Application.Invoices;
using Hcc.Infrastructure.SqlServer.Commands;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Invoices;

/// <summary>
/// SQL persistence of the paper invoices (PAP lanes 1-2): <c>ivc.paper_invoice</c> (5011), <c>ivc.paper_book</c> and <c>ivc.paper_cancelled</c> (5012), and the <c>ivc.series</c> row of the manual series.
/// Always inside the command's transaction.
/// </summary>
public sealed class SqlPaperInvoiceStore : IPaperInvoiceStore
{
    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The paper invoice store needs the SQL command transaction.");

    private static void P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    private static object Date(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Dn(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : DateOnly.FromDateTime(rd.GetDateTime(i));

    private static DateTime? Utcn(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : DateTime.SpecifyKind(rd.GetDateTime(i), DateTimeKind.Utc);

    private static string? S(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetString(i);

    private static long? Ln(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetInt64(i);

    private static int? In(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetInt32(i);

    private const string Columns = """
        paper_id, property_id, folio_id, status, needed_date, invoice_no, fy_code, seq, paper_date, paper_time, copy_tick, supply_type, buyer_name, buyer_gstin, buyer_address,
        lines_json, hcc_json, variance_json, over_band, variance_reason, round_off_paise, total_paise, entered_by, entered_utc, confirmed_by, confirmed_utc, invoice_id
        """;

    public async Task<PaperRow?> ForFolioAsync(ICommandTransaction tx, int propertyId, long folioId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command($"SELECT {Columns} FROM ivc.paper_invoice WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND folio_id = @f;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@f", SqlDbType.BigInt, folioId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return new PaperRow(rd.GetInt64(0), rd.GetInt32(1), rd.GetInt64(2), rd.GetString(3), Dn(rd, 4), S(rd, 5), rd.IsDBNull(6) ? null : rd.GetString(6).Trim(), In(rd, 7), Dn(rd, 8), rd.IsDBNull(9) ? null : rd.GetString(9).Trim(),
            S(rd, 10), S(rd, 11), S(rd, 12), rd.IsDBNull(13) ? null : rd.GetString(13).Trim(), S(rd, 14), S(rd, 15), S(rd, 16), S(rd, 17), rd.GetBoolean(18), S(rd, 19), Ln(rd, 20), Ln(rd, 21), In(rd, 22), Utcn(rd, 23), In(rd, 24), Utcn(rd, 25), Ln(rd, 26));
    }

    public async Task<bool> NumberInUseAsync(ICommandTransaction tx, int propertyId, string invoiceNo, long exceptFolioId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM ivc.paper_invoice WHERE property_id = @p AND invoice_no = @n AND folio_id <> @f)
                          OR EXISTS (SELECT 1 FROM ivc.invoice WHERE property_id = @p AND invoice_no = @n)
                          OR EXISTS (SELECT 1 FROM ivc.credit_note WHERE property_id = @p AND credit_note_no = @n) THEN 1 ELSE 0 END;
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, invoiceNo, 40);
        P(cmd, "@f", SqlDbType.BigInt, exceptFolioId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    public async Task<bool> HasRowAsync(ICommandTransaction tx, int propertyId, long folioId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ivc.paper_invoice WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND folio_id = @f;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@f", SqlDbType.BigInt, folioId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    public async Task LockNumberAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            DECLARE @res NVARCHAR(255) = CONCAT(N'paper-no:', @p, N':', @n);
            DECLARE @lock INT;
            EXEC @lock = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            SELECT @lock;
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.NVarChar, invoiceNo, 40);
        // audit FIX1 small issue: a lock timeout has its own plain message (it was a raw "database rejected the request")
        if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) < 0)
            throw new Hcc.Domain.Errors.HccException(Hcc.Contracts.HccErrorCode.UNAVAILABLE, "This paper number is being entered or cancelled by someone else; try again in a moment.");
    }

    public async Task<bool> DeleteCancelledAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("DELETE ivc.paper_cancelled WHERE property_id = @p AND invoice_no = @n;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, invoiceNo, 40);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    public async Task<DateOnly?> CancelledOnAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT CAST(DATEADD(MINUTE, 330, cancelled_utc) AS DATE) FROM ivc.paper_cancelled WHERE property_id = @p AND invoice_no = @n;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, invoiceNo, 40);
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is DateTime d ? DateOnly.FromDateTime(d) : null;
    }

    public async Task<bool> DeleteNeededAsync(ICommandTransaction tx, long paperId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("DELETE ivc.paper_invoice WHERE paper_id = @id AND status = 'Needed';");
        P(cmd, "@id", SqlDbType.BigInt, paperId);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    public async Task<bool> IsCancelledAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ivc.paper_cancelled WHERE property_id = @p AND invoice_no = @n;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, invoiceNo, 40);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    public async Task<IReadOnlyList<(int From, int To)>> BooksAsync(ICommandTransaction tx, int propertyId, string fyCode, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT from_seq, to_seq FROM ivc.paper_book WHERE property_id = @p AND fy_code = @fy ORDER BY from_seq;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@fy", SqlDbType.Char, fyCode, 4);
        var list = new List<(int, int)>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add((rd.GetInt32(0), rd.GetInt32(1)));
        return list;
    }

    public async Task InsertBookAsync(ICommandTransaction tx, int propertyId, string fyCode, int from, int to, string? issuedTo, DateOnly issuedOn, int by, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT ivc.paper_book(property_id, fy_code, from_seq, to_seq, issued_to, issued_on, recorded_by, recorded_utc) VALUES (@p, @fy, @from, @to, @who, @on, @by, @utc);
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@fy", SqlDbType.Char, fyCode, 4);
        P(cmd, "@from", SqlDbType.Int, from);
        P(cmd, "@to", SqlDbType.Int, to);
        P(cmd, "@who", SqlDbType.NVarChar, issuedTo, 60);
        P(cmd, "@on", SqlDbType.Date, Date(issuedOn));
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task InsertCancelledAsync(ICommandTransaction tx, int propertyId, string invoiceNo, string fyCode, int seq, string reason, int by, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT ivc.paper_cancelled(property_id, invoice_no, fy_code, seq, reason, cancelled_by, cancelled_utc) VALUES (@p, @n, @fy, @seq, @r, @by, @utc);
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, invoiceNo, 40);
        P(cmd, "@fy", SqlDbType.Char, fyCode, 4);
        P(cmd, "@seq", SqlDbType.Int, seq);
        P(cmd, "@r", SqlDbType.NVarChar, reason, 200);
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task SetNeededAsync(ICommandTransaction tx, int propertyId, long folioId, DateOnly neededDate, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            IF NOT EXISTS (SELECT 1 FROM ivc.paper_invoice WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND folio_id = @f)
              INSERT ivc.paper_invoice(property_id, folio_id, status, needed_date) VALUES (@p, @f, 'Needed', @d);
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@f", SqlDbType.BigInt, folioId);
        P(cmd, "@d", SqlDbType.Date, Date(neededDate));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<long> SavePendingAsync(ICommandTransaction tx, int propertyId, long folioId, PaperSave s, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            DECLARE @id BIGINT = (SELECT paper_id FROM ivc.paper_invoice WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND folio_id = @f);
            IF @id IS NULL
            BEGIN
              INSERT ivc.paper_invoice(property_id, folio_id, status, needed_date, invoice_no, fy_code, seq, paper_date, paper_time, copy_tick, supply_type, buyer_name, buyer_gstin, buyer_address,
                lines_json, hcc_json, variance_json, over_band, variance_reason, round_off_paise, total_paise, entered_by, entered_utc)
              VALUES (@p, @f, 'Pending', @pd, @no, @fy, @seq, @pd, @pt, @copy, @st, @bn, @bg, @ba, @lines, @hcc, @var, @over, @vr, @ro, @tot, @by, @utc);
              SELECT SCOPE_IDENTITY();
            END
            ELSE
            BEGIN
              UPDATE ivc.paper_invoice SET status = 'Pending', invoice_no = @no, fy_code = @fy, seq = @seq, paper_date = @pd, paper_time = @pt, copy_tick = @copy, supply_type = @st, buyer_name = @bn,
                buyer_gstin = @bg, buyer_address = @ba, lines_json = @lines, hcc_json = @hcc, variance_json = @var, over_band = @over, variance_reason = @vr, round_off_paise = @ro, total_paise = @tot,
                entered_by = @by, entered_utc = @utc, confirmed_by = NULL, confirmed_utc = NULL, invoice_id = NULL WHERE paper_id = @id;
              SELECT @id;
            END
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@f", SqlDbType.BigInt, folioId);
        P(cmd, "@no", SqlDbType.VarChar, s.InvoiceNo, 40);
        P(cmd, "@fy", SqlDbType.Char, s.FyCode, 4);
        P(cmd, "@seq", SqlDbType.Int, s.Seq);
        P(cmd, "@pd", SqlDbType.Date, Date(s.PaperDate));
        P(cmd, "@pt", SqlDbType.Char, s.PaperTime.Length == 5 ? s.PaperTime : null, 5);
        P(cmd, "@copy", SqlDbType.VarChar, string.IsNullOrEmpty(s.CopyTick) ? null : s.CopyTick, 20);
        P(cmd, "@st", SqlDbType.VarChar, s.SupplyType, 3);
        P(cmd, "@bn", SqlDbType.NVarChar, s.BuyerName, 120);
        P(cmd, "@bg", SqlDbType.Char, s.BuyerGstin, 15);
        P(cmd, "@ba", SqlDbType.NVarChar, s.BuyerAddress, 200);
        P(cmd, "@lines", SqlDbType.NVarChar, s.LinesJson);
        P(cmd, "@hcc", SqlDbType.NVarChar, s.HccJson);
        P(cmd, "@var", SqlDbType.NVarChar, s.VarianceJson);
        P(cmd, "@over", SqlDbType.Bit, s.OverBand);
        P(cmd, "@vr", SqlDbType.NVarChar, s.VarianceReason, 200);
        P(cmd, "@ro", SqlDbType.BigInt, s.RoundOffPaise);
        P(cmd, "@tot", SqlDbType.BigInt, s.TotalPaise);
        P(cmd, "@by", SqlDbType.Int, s.EnteredBy);
        P(cmd, "@utc", SqlDbType.DateTime2, s.EnteredUtc);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task ConfirmAsync(ICommandTransaction tx, long paperId, int confirmedBy, DateTime utc, long invoiceId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("UPDATE ivc.paper_invoice SET status = 'Confirmed', confirmed_by = @by, confirmed_utc = @utc, invoice_id = @inv WHERE paper_id = @id AND status = 'Pending';");
        P(cmd, "@id", SqlDbType.BigInt, paperId);
        P(cmd, "@by", SqlDbType.Int, confirmedBy);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        P(cmd, "@inv", SqlDbType.BigInt, invoiceId);
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1) throw new InvalidOperationException("The paper invoice is no longer pending.");
    }

    public async Task ResetToNeededAsync(ICommandTransaction tx, long paperId, DateOnly neededDate, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            UPDATE ivc.paper_invoice SET status = 'Needed', needed_date = @d, invoice_no = NULL, fy_code = NULL, seq = NULL, paper_date = NULL, paper_time = NULL, copy_tick = NULL, supply_type = NULL,
              buyer_name = NULL, buyer_gstin = NULL, buyer_address = NULL, lines_json = NULL, hcc_json = NULL, variance_json = NULL, over_band = 0, variance_reason = NULL, round_off_paise = NULL,
              total_paise = NULL, entered_by = NULL, entered_utc = NULL, confirmed_by = NULL, confirmed_utc = NULL, invoice_id = NULL WHERE paper_id = @id AND status = 'Pending';
            """);
        P(cmd, "@id", SqlDbType.BigInt, paperId);
        P(cmd, "@d", SqlDbType.Date, Date(neededDate));
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1) throw new InvalidOperationException("The paper invoice is no longer pending.");
    }

    public async Task EnsureSeriesAsync(ICommandTransaction tx, int propertyId, string fyCode, string prefix, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            DECLARE @res NVARCHAR(255) = CONCAT(N'ivc.series:', @p, N':', @fy, N':MAN');
            DECLARE @lock INT;
            EXEC @lock = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @lock < 0 THROW 52406, 'The numbering series is busy; try again.', 1;
            -- The row exists only because ivc.invoice's foreign key needs a series. HCC never numbers anything in it: last_seq stays 0 (the trigger TR_series_forward would refuse a jump anyway);
            -- the numbers in use are the invoices' own seq column.
            IF NOT EXISTS (SELECT 1 FROM ivc.series WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND fy_code = @fy AND doc_type = 'MAN')
              INSERT ivc.series(property_id, fy_code, doc_type, prefix, last_seq, created_utc) VALUES (@p, @fy, 'MAN', @prefix, 0, @utc);
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@fy", SqlDbType.Char, fyCode, 4);
        P(cmd, "@prefix", SqlDbType.VarChar, prefix, 6);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
