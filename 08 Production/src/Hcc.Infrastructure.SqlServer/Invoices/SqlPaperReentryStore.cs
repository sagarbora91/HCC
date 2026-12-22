using System.Data;
using System.Globalization;
using Hcc.Application.Commands;
using Hcc.Application.Invoices;
using Hcc.Contracts.Invoices;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Invoices;

/// <summary>SQL persistence of the paper outage, receipts and shifts (PAP lanes 3-4): <c>ivc.paper_outage</c>, <c>ivc.paper_outage_day</c> (5014), <c>ivc.paper_receipt</c>, <c>ivc.paper_shift</c>, <c>ivc.paper_shift_receipt</c> (5015).</summary>
public sealed class SqlPaperReentryStore(SqlConnectionFactory connections) : IPaperReentryStore
{
    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The paper re-entry store needs the SQL command transaction.");

    private static void P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    private static object Date(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly D(SqlDataReader rd, int i) => DateOnly.FromDateTime(rd.GetDateTime(i));

    private static DateOnly? Dn(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : D(rd, i);

    private static string? S(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetString(i).Trim();

    private static int? In(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetInt32(i);

    private async Task<T> ReadAsync<T>(string sql, Func<SqlCommand, Task<T>> work, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command(sql, conn);
        return await work(cmd).ConfigureAwait(false);
    }

    private const string OutageColumns = "outage_id, property_id, serial, start_date, start_time, cause, first_invoice_no, first_receipt_no, first_grc_no, declared_by, declared_utc, status, restored_date, restored_time, restore_note, closed_by, close_reason, countersigned_by";

    private static OutageRow ReadOutage(SqlDataReader rd) => new(rd.GetInt64(0), rd.GetInt32(1), rd.GetInt32(2), D(rd, 3), S(rd, 4), rd.GetString(5), S(rd, 6), S(rd, 7), S(rd, 8), rd.GetInt32(9),
        DateTime.SpecifyKind(rd.GetDateTime(10), DateTimeKind.Utc), rd.GetString(11), Dn(rd, 12), S(rd, 13), S(rd, 14), In(rd, 15), S(rd, 16), In(rd, 17));

    public async Task<bool> AnyOutageAsync(ICommandTransaction tx, int propertyId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ivc.paper_outage WHERE property_id = @p;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    public async Task<OutageRow?> NotClosedAsync(ICommandTransaction tx, int propertyId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command($"SELECT {OutageColumns} FROM ivc.paper_outage WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND status <> 'Closed';");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? ReadOutage(rd) : null;
    }

    public async Task<OutageRow?> ByIdAsync(ICommandTransaction tx, int propertyId, long outageId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command($"SELECT {OutageColumns} FROM ivc.paper_outage WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND outage_id = @o;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@o", SqlDbType.BigInt, outageId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? ReadOutage(rd) : null;
    }

    public Task<IReadOnlyList<OutageRow>> AllAsync(int propertyId, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<OutageRow>>($"SELECT {OutageColumns} FROM ivc.paper_outage WHERE property_id = @p ORDER BY serial;", async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            var list = new List<OutageRow>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadOutage(rd));
            return list;
        }, ct);

    public async Task<long> InsertOutageAsync(ICommandTransaction tx, int propertyId, DateOnly startDate, string? startTime, string cause, string? firstInvoiceNo, string? firstReceiptNo, string? firstGrcNo, int by, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT ivc.paper_outage(property_id, serial, start_date, start_time, cause, first_invoice_no, first_receipt_no, first_grc_no, declared_by, declared_utc, status)
            OUTPUT INSERTED.outage_id
            VALUES (@p, (SELECT COALESCE(MAX(serial), 0) + 1 FROM ivc.paper_outage WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p), @sd, @st, @c, @fi, @fr, @fg, @by, @utc, 'Open');
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@sd", SqlDbType.Date, Date(startDate));
        P(cmd, "@st", SqlDbType.Char, startTime, 5);
        P(cmd, "@c", SqlDbType.NVarChar, cause, 200);
        P(cmd, "@fi", SqlDbType.VarChar, firstInvoiceNo, 16);
        P(cmd, "@fr", SqlDbType.VarChar, firstReceiptNo, 10);
        P(cmd, "@fg", SqlDbType.NVarChar, firstGrcNo, 20);
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public async Task RestoreAsync(ICommandTransaction tx, long outageId, DateOnly date, string? time, string? note, int by, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("UPDATE ivc.paper_outage SET status = 'Restored', restored_date = @d, restored_time = @t, restore_note = @n, restored_by = @by WHERE outage_id = @o AND status = 'Open';");
        P(cmd, "@o", SqlDbType.BigInt, outageId);
        P(cmd, "@d", SqlDbType.Date, Date(date));
        P(cmd, "@t", SqlDbType.Char, time, 5);
        P(cmd, "@n", SqlDbType.NVarChar, note, 200);
        P(cmd, "@by", SqlDbType.Int, by);
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1) throw new InvalidOperationException("The outage is no longer open.");
    }

    public async Task UpsertDayAsync(ICommandTransaction tx, long outageId, DateOnly date, int invoiceCount, long invoiceTotal, long collections, int by, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            UPDATE ivc.paper_outage_day SET invoice_count = @c, invoice_total_paise = @t, collections_paise = @col, entered_by = @by, entered_utc = @utc WHERE outage_id = @o AND day_date = @d;
            IF @@ROWCOUNT = 0
              INSERT ivc.paper_outage_day(outage_id, day_date, invoice_count, invoice_total_paise, collections_paise, entered_by, entered_utc) VALUES (@o, @d, @c, @t, @col, @by, @utc);
            """);
        P(cmd, "@o", SqlDbType.BigInt, outageId);
        P(cmd, "@d", SqlDbType.Date, Date(date));
        P(cmd, "@c", SqlDbType.Int, invoiceCount);
        P(cmd, "@t", SqlDbType.BigInt, invoiceTotal);
        P(cmd, "@col", SqlDbType.BigInt, collections);
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<OutageDayRow>> DaysAsync(long outageId, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<OutageDayRow>>("SELECT day_date, invoice_count, invoice_total_paise, collections_paise FROM ivc.paper_outage_day WHERE outage_id = @o ORDER BY day_date;", async cmd =>
        {
            P(cmd, "@o", SqlDbType.BigInt, outageId);
            var list = new List<OutageDayRow>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(new OutageDayRow(D(rd, 0), rd.GetInt32(1), rd.GetInt64(2), rd.GetInt64(3)));
            return list;
        }, ct);

    public async Task CloseAsync(ICommandTransaction tx, long outageId, int by, DateTime utc, string? reason, bool countersign, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            UPDATE ivc.paper_outage SET status = 'Closed', closed_by = @by, closed_utc = @utc, close_reason = @r,
              countersigned_by = CASE WHEN @cs = 1 THEN @by ELSE NULL END, countersigned_utc = CASE WHEN @cs = 1 THEN @utc ELSE NULL END WHERE outage_id = @o AND status = 'Restored';
            """);
        P(cmd, "@o", SqlDbType.BigInt, outageId);
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        P(cmd, "@r", SqlDbType.NVarChar, reason, 200);
        P(cmd, "@cs", SqlDbType.Bit, countersign);
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1) throw new InvalidOperationException("The outage is no longer restored.");
    }

    public async Task CountersignAsync(ICommandTransaction tx, long outageId, int by, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("UPDATE ivc.paper_outage SET countersigned_by = @by, countersigned_utc = @utc WHERE outage_id = @o AND status = 'Closed' AND countersigned_by IS NULL;");
        P(cmd, "@o", SqlDbType.BigInt, outageId);
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1) throw new InvalidOperationException("The outage is not waiting for a countersignature.");
    }

    public Task<IReadOnlyList<string>> OpenInvoiceItemsAsync(int propertyId, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<string>>("""
            SELECT CASE p.status WHEN 'Needed' THEN CONCAT(N'Paper invoice number not entered yet · ', r.guest_name, N' · ', r.public_no)
                                 ELSE CONCAT(N'Paper invoice ', p.invoice_no, N' waits for confirmation · ', r.guest_name, N' · ', r.public_no) END
              FROM ivc.paper_invoice p JOIN bill.folio f ON f.folio_id = p.folio_id JOIN inv.reservation r ON r.reservation_id = f.reservation_id
             WHERE p.property_id = @p AND p.status IN ('Needed', 'Pending') ORDER BY p.paper_id;
            """, async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            var list = new List<string>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(rd.GetString(0));
            return list;
        }, ct);

    /// <summary>The scope clause of a document table: the shared first / last day of an outage belongs to one outage only (audit R1).</summary>
    private static string ScopeSql(string dateCol, string utcCol) =>
        $" AND NOT (@ss IS NOT NULL AND {dateCol} = @ss AND {utcCol} < @own) AND NOT (@se IS NOT NULL AND {dateCol} = @se AND {utcCol} >= @next)";

    private static void PScope(SqlCommand cmd, OutageScope scope)
    {
        P(cmd, "@ss", SqlDbType.Date, scope.SharedStart is { } a ? Date(a) : DBNull.Value);
        P(cmd, "@own", SqlDbType.DateTime2, scope.OwnFrom < new DateTime(1753, 1, 1) ? new DateTime(1753, 1, 1) : scope.OwnFrom);
        P(cmd, "@se", SqlDbType.Date, scope.SharedEnd is { } b ? Date(b) : DBNull.Value);
        P(cmd, "@next", SqlDbType.DateTime2, scope.NextFrom > new DateTime(9999, 1, 1) ? new DateTime(9999, 1, 1) : scope.NextFrom);
    }

    public Task<IReadOnlyList<PaperLogRow>> LogAsync(int propertyId, DateOnly from, DateOnly to, OutageScope scope, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<PaperLogRow>>(
            "SELECT 'Invoice', invoice_no, paper_date, CAST(buyer_name AS NVARCHAR(200)), total_paise, status FROM ivc.paper_invoice WHERE property_id = @p AND status IN ('Pending', 'Confirmed') AND paper_date BETWEEN @f AND @t"
            + ScopeSql("paper_date", "COALESCE(entered_utc, '1753-01-01')")
            + " UNION ALL SELECT 'Receipt', pr.paper_no, pr.paper_date, CAST(r.method AS NVARCHAR(200)), r.amount_paise, 'Entered' FROM ivc.paper_receipt pr JOIN pay.receipt r ON r.receipt_id = pr.receipt_id WHERE pr.property_id = @p AND pr.paper_date BETWEEN @f AND @t"
            + ScopeSql("pr.paper_date", "pr.entered_utc")
            + " UNION ALL SELECT 'Cancelled number', invoice_no, CAST(DATEADD(MINUTE, 330, cancelled_utc) AS DATE), CAST(reason AS NVARCHAR(200)), NULL, 'Cancelled' FROM ivc.paper_cancelled WHERE property_id = @p AND cancelled_utc >= @own AND cancelled_utc < @next AND CAST(DATEADD(MINUTE, 330, cancelled_utc) AS DATE) BETWEEN @f AND @t"
            // SRV1 gap B: the paper shift sheets (FO-10) are part of the log, as the prototype's ppOutageLog lists them (number PSH-n, "cashier · shift from-to", the counted cash, difference in the status)
            + " UNION ALL SELECT 'Shift', 'PSH-' + CAST(paper_shift_id AS VARCHAR(20)), shift_date, CAST(ISNULL(cashier, N'') + N' · ' + shift_name + N' ' + ISNULL(from_time, '') + N'-' + ISNULL(to_time, '') AS NVARCHAR(200)), counted_paise,"
            + " CASE WHEN difference_paise = 0 THEN 'Entered' ELSE 'Entered, difference ' + FORMAT(CAST(difference_paise AS DECIMAL(19, 2)) / 100, 'N2', 'en-US') END FROM ivc.paper_shift WHERE property_id = @p AND shift_date BETWEEN @f AND @t"
            + ScopeSql("shift_date", "entered_utc")
            + " ORDER BY 3, 2;", async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@f", SqlDbType.Date, Date(from));
            P(cmd, "@t", SqlDbType.Date, Date(to));
            PScope(cmd, scope);
            var list = new List<PaperLogRow>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false))
                list.Add(new PaperLogRow(rd.GetString(0), rd.GetString(1).Trim(), D(rd, 2), rd.GetString(3), rd.IsDBNull(4) ? null : rd.GetInt64(4), rd.GetString(5)));
            return list;
        }, ct);

    public Task<IReadOnlyList<string>> EnteredNumbersAsync(int propertyId, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<string>>("SELECT invoice_no FROM ivc.paper_invoice WHERE property_id = @p AND invoice_no IS NOT NULL;", async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            var list = new List<string>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(rd.GetString(0).Trim());
            return list;
        }, ct);

    public Task<IReadOnlyList<(string No, DateTime Utc)>> CancelledNumbersAsync(int propertyId, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<(string No, DateTime Utc)>>("SELECT invoice_no, cancelled_utc FROM ivc.paper_cancelled WHERE property_id = @p ORDER BY invoice_no;", async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            var list = new List<(string, DateTime)>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add((rd.GetString(0).Trim(), rd.GetDateTime(1)));
            return list;
        }, ct);

    public Task<IReadOnlyList<string>> UsedNumbersAsync(int propertyId, DateOnly from, DateOnly to, OutageScope scope, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<string>>("SELECT invoice_no FROM ivc.paper_invoice WHERE property_id = @p AND invoice_no IS NOT NULL AND paper_date BETWEEN @f AND @t" + ScopeSql("paper_date", "COALESCE(entered_utc, '1753-01-01')") + ";", async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@f", SqlDbType.Date, Date(from));
            P(cmd, "@t", SqlDbType.Date, Date(to));
            PScope(cmd, scope);
            var list = new List<string>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(rd.GetString(0).Trim());
            return list;
        }, ct);

    private const string ReceiptSelect = """
        SELECT pr.receipt_id, pr.paper_no, pr.paper_date, r.method, r.kind, r.amount_paise, CASE WHEN EXISTS (SELECT 1 FROM ivc.paper_shift_receipt s WHERE s.property_id = pr.property_id AND s.paper_no = pr.paper_no) THEN 1 ELSE 0 END
          FROM ivc.paper_receipt pr JOIN pay.receipt r ON r.receipt_id = pr.receipt_id
        """;

    private static PaperReceiptRow ReadReceipt(SqlDataReader rd) => new(rd.GetInt64(0), rd.GetString(1).Trim(), D(rd, 2), rd.GetString(3), rd.GetString(4), rd.GetInt64(5), rd.GetInt32(6) == 1);

    public Task<IReadOnlyList<PaperReceiptRow>> ReceiptsAsync(int propertyId, DateOnly from, DateOnly to, OutageScope scope, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<PaperReceiptRow>>(ReceiptSelect + " WHERE pr.property_id = @p AND pr.paper_date BETWEEN @f AND @t" + ScopeSql("pr.paper_date", "pr.entered_utc") + " ORDER BY pr.paper_no;", async cmd =>
        {
            PScope(cmd, scope);
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@f", SqlDbType.Date, Date(from));
            P(cmd, "@t", SqlDbType.Date, Date(to));
            var list = new List<PaperReceiptRow>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadReceipt(rd));
            return list;
        }, ct);

    public Task<(int Count, long Total)> ConfirmedInvoicesOnAsync(int propertyId, DateOnly date, OutageScope scope, CancellationToken ct) =>
        ReadAsync("SELECT COUNT(*), COALESCE(SUM(total_paise), 0) FROM ivc.paper_invoice WHERE property_id = @p AND status = 'Confirmed' AND paper_date = @d" + ScopeSql("paper_date", "COALESCE(entered_utc, '1753-01-01')") + ";", async cmd =>
        {
            PScope(cmd, scope);
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@d", SqlDbType.Date, Date(date));
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await rd.ReadAsync(ct).ConfigureAwait(false);
            return (rd.GetInt32(0), rd.GetInt64(1));
        }, ct);

    public Task<IReadOnlyList<PaperStayView>> StaysAsync(int propertyId, CancellationToken ct) =>
        ReadAsync<IReadOnlyList<PaperStayView>>("""
            SELECT f.reservation_id, p.folio_id, p.status, p.invoice_no, COALESCE(p.paper_date, p.needed_date), p.total_paise, p.over_band /* F4-2: a Needed row has no paper date yet: it carries the day recorded at check-out, which is the day the entry must be dated */
              FROM ivc.paper_invoice p JOIN bill.folio f ON f.folio_id = p.folio_id WHERE p.property_id = @p ORDER BY p.paper_id;
            """, async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            var list = new List<PaperStayView>();
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false))
                list.Add(new PaperStayView(rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), S(rd, 3), Dn(rd, 4), rd.IsDBNull(5) ? null : rd.GetInt64(5), rd.GetBoolean(6)));
            return list;
        }, ct);

    public Task<DateOnly> BusinessDateAsync(int propertyId, CancellationToken ct) =>
        ReadAsync("SELECT business_date FROM inv.property WHERE property_id = @p;", async cmd =>
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            return DateOnly.FromDateTime((DateTime)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!);
        }, ct);

    public async Task<bool> ReceiptNoExistsAsync(ICommandTransaction tx, int propertyId, string no, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ivc.paper_receipt WHERE property_id = @p AND paper_no = @n;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, no, 40);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    public async Task LockReceiptNoAsync(ICommandTransaction tx, int propertyId, string no, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            DECLARE @res NVARCHAR(255) = CONCAT(N'paper-receipt:', @p, N':', @n);
            DECLARE @lock INT;
            EXEC @lock = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            SELECT @lock;
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.NVarChar, no, 40);
        if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) < 0)
            throw new Hcc.Domain.Errors.HccException(Hcc.Contracts.HccErrorCode.UNAVAILABLE, "This paper receipt number is being entered by someone else; try again in a moment.");
    }

    public async Task<bool> IsPaperReceiptAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ivc.paper_receipt WHERE receipt_id = @r;");
        P(cmd, "@r", SqlDbType.BigInt, receiptId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    public async Task<long> CashOnFolioDayAsync(ICommandTransaction tx, long folioId, DateOnly date, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT ISNULL(SUM(r.amount_paise), 0) FROM pay.receipt_books r WHERE r.folio_id = @f AND r.business_date = @d AND r.kind IN ('payment','deposit') AND (r.shift_id IS NOT NULL OR EXISTS (SELECT 1 FROM ivc.paper_receipt pr WHERE pr.receipt_id = r.receipt_id AND pr.is_cash = 1));");
        P(cmd, "@f", SqlDbType.BigInt, folioId);
        P(cmd, "@d", SqlDbType.Date, Date(date));
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    public async Task<long> CashOnFolioAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT ISNULL(SUM(r.amount_paise), 0) FROM pay.receipt_books r WHERE r.folio_id = @f AND r.kind IN ('payment','deposit') AND (r.shift_id IS NOT NULL OR EXISTS (SELECT 1 FROM ivc.paper_receipt pr WHERE pr.receipt_id = r.receipt_id AND pr.is_cash = 1));");
        P(cmd, "@f", SqlDbType.BigInt, folioId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    public async Task<(int Serial, DateOnly Date, string? Time)?> LastRestorationAsync(ICommandTransaction tx, int propertyId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT TOP (1) serial, restored_date, restored_time FROM ivc.paper_outage WHERE property_id = @p AND restored_date IS NOT NULL ORDER BY restored_date DESC, serial DESC;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? (rd.GetInt32(0), D(rd, 1), rd.IsDBNull(2) ? null : rd.GetString(2).Trim()) : null;
    }

    public async Task InsertPaperReceiptAsync(ICommandTransaction tx, long receiptId, int propertyId, string no, DateOnly date, bool isCash, int by, DateTime utc, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("INSERT ivc.paper_receipt(receipt_id, property_id, paper_no, paper_date, is_cash, entered_by, entered_utc) VALUES (@r, @p, @n, @d, @c, @by, @utc);");
        P(cmd, "@c", SqlDbType.Bit, isCash);
        P(cmd, "@r", SqlDbType.BigInt, receiptId);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@n", SqlDbType.VarChar, no, 10);
        P(cmd, "@d", SqlDbType.Date, Date(date));
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PaperReceiptRow>> ReceiptsByNoAsync(ICommandTransaction tx, int propertyId, IReadOnlyList<string> nos, CancellationToken ct)
    {
        var list = new List<PaperReceiptRow>();
        foreach (var no in nos)
        {
            await using var cmd = Sql(tx).Command(ReceiptSelect + " WHERE pr.property_id = @p AND pr.paper_no = @n;");
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@n", SqlDbType.VarChar, no, 40);
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadReceipt(rd));
        }

        return list;
    }

    public async Task<bool> ShiftExistsAsync(ICommandTransaction tx, int propertyId, DateOnly date, string shift, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ivc.paper_shift WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND shift_date = @d AND shift_name = @s;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@d", SqlDbType.Date, Date(date));
        P(cmd, "@s", SqlDbType.VarChar, shift, 7);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    public async Task<long> InsertShiftAsync(ICommandTransaction tx, int propertyId, PaperShiftSave v, IReadOnlyList<string> receiptNos, CancellationToken ct)
    {
        long id;
        await using (var cmd = Sql(tx).Command("""
            INSERT ivc.paper_shift(property_id, shift_date, shift_name, from_time, to_time, cashier, opening_paise, handover_paise, counted_paise, expected_paise, difference_paise, difference_reason, paid_outs_json, entered_by, entered_utc)
            OUTPUT INSERTED.paper_shift_id VALUES (@p, @d, @s, @f, @t, @c, @o, @h, @cn, @e, @df, @dr, @po, @by, @utc);
            """))
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@d", SqlDbType.Date, Date(v.Date));
            P(cmd, "@s", SqlDbType.VarChar, v.Shift, 7);
            P(cmd, "@f", SqlDbType.Char, v.From, 5);
            P(cmd, "@t", SqlDbType.Char, v.To, 5);
            P(cmd, "@c", SqlDbType.NVarChar, v.Cashier, 60);
            P(cmd, "@o", SqlDbType.BigInt, v.Opening);
            P(cmd, "@h", SqlDbType.BigInt, v.Handover);
            P(cmd, "@cn", SqlDbType.BigInt, v.Counted);
            P(cmd, "@e", SqlDbType.BigInt, v.Expected);
            P(cmd, "@df", SqlDbType.BigInt, v.Difference);
            P(cmd, "@dr", SqlDbType.NVarChar, v.DifferenceReason, 200);
            P(cmd, "@po", SqlDbType.NVarChar, v.PaidOutsJson);
            P(cmd, "@by", SqlDbType.Int, v.EnteredBy);
            P(cmd, "@utc", SqlDbType.DateTime2, v.EnteredUtc);
            id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        foreach (var no in receiptNos)
        {
            await using var cmd = Sql(tx).Command("INSERT ivc.paper_shift_receipt(property_id, paper_no, paper_shift_id) VALUES (@p, @n, @s);");
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@n", SqlDbType.VarChar, no, 10);
            P(cmd, "@s", SqlDbType.BigInt, id);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return id;
    }
}
