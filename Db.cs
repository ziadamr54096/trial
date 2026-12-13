using System.Data;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace InventoryManager;

/// <summary>
/// All database access (ADO.NET + Microsoft.Data.SqlClient, SQL Server / LocalDB).
///
///   Connected access    : ExecuteReader (GetSetting), ExecuteScalar (Scalar), ExecuteNonQuery (Execute / transactions)
///   Disconnected access : SqlDataAdapter.Fill -> DataTable (Query) and DataSet (QuerySet)
///   Transactions        : BeginTransaction / Commit / Rollback (ApplyStockMovement, Exec)
///
/// Every value that comes from the user is passed as a SQL parameter (never concatenated into the SQL text).
/// Query() returns a plain DataTable with NO primary key / unique / not-null constraints, so the
/// "Failed to enable constraints" ConstraintException cannot happen when loading JOIN results or NULLs.
/// </summary>
public static class Db
{
    public const string DatabaseName = "InventoryManagerDb";

    /// <summary>
    /// Default: (localdb)\MSSQLLocalDB with Windows authentication (installed with Visual Studio's ".NET desktop" workload).
    /// Another SQL Server can be used by setting the environment variable INVENTORY_DB_SERVER (e.g. .\SQLEXPRESS).
    /// </summary>
    static readonly string ConnStr = new SqlConnectionStringBuilder
    {
        DataSource = Environment.GetEnvironmentVariable("INVENTORY_DB_SERVER") is { Length: > 0 } s ? s : @"(localdb)\MSSQLLocalDB",
        InitialCatalog = DatabaseName,
        IntegratedSecurity = true,
        Encrypt = SqlConnectionEncryptOption.Optional,
        TrustServerCertificate = true,
        ConnectTimeout = 15,
        ApplicationName = "InventoryManager"
    }.ConnectionString;

    /// <summary>Raised on the calling (UI) thread after every successful write.</summary>
    public static event Action? DataChanged;

    // ---------- connection + parameters ----------

    /// <summary>Opens a new connection. Callers always wrap it in a using statement, so it is closed and disposed even when an error occurs.</summary>
    static SqlConnection Open()
    {
        var c = new SqlConnection(ConnStr);
        try { c.Open(); }
        catch { c.Dispose(); throw; }
        return c;
    }

    /// <summary>Adds typed parameters: the SqlDbType follows the CLR type of the value, so it matches the column type.</summary>
    static void Bind(SqlCommand cmd, (string Name, object? Value)[] p)
    {
        foreach (var (name, value) in p)
        {
            var prm = value switch
            {
                null or DBNull => new SqlParameter(name, SqlDbType.NVarChar) { Value = DBNull.Value },
                string s => new SqlParameter(name, SqlDbType.NVarChar, s.Length is > 0 and <= 4000 ? s.Length : s.Length == 0 ? 1 : -1) { Value = s },
                int i => new SqlParameter(name, SqlDbType.Int) { Value = i },
                long l => new SqlParameter(name, SqlDbType.BigInt) { Value = l },
                bool b => new SqlParameter(name, SqlDbType.Bit) { Value = b },
                decimal m => new SqlParameter(name, SqlDbType.Decimal) { Precision = 18, Scale = 2, Value = m },
                double d => new SqlParameter(name, SqlDbType.Float) { Value = d },
                DateTime t => new SqlParameter(name, SqlDbType.DateTime2) { Value = t },
                _ => new SqlParameter(name, value)
            };
            cmd.Parameters.Add(prm);
        }
    }

    // ---------- reads ----------

    /// <summary>Disconnected read: SqlDataAdapter.Fill() copies the rows into memory; the connection is closed again straight away.</summary>
    public static DataTable Query(string sql, params (string Name, object? Value)[] p)
    {
        using var c = Open();
        using var cmd = new SqlCommand(sql, c);
        Bind(cmd, p);
        using var adapter = new SqlDataAdapter(cmd);
        var raw = new DataTable();
        adapter.Fill(raw);
        return Normalize(raw);
    }

    /// <summary>Disconnected read of several tables into one DataSet (one SqlDataAdapter.Fill per table, one connection).</summary>
    public static DataSet QuerySet(params (string Table, string Sql)[] queries)
    {
        var ds = new DataSet("Inventory");
        using var c = Open();
        foreach (var (table, sql) in queries)
        {
            using var cmd = new SqlCommand(sql, c);
            using var adapter = new SqlDataAdapter(cmd);
            var raw = new DataTable(table);
            adapter.Fill(raw);
            var t = Normalize(raw);
            t.TableName = table;
            ds.Tables.Add(t);
        }
        return ds;
    }

    /// <summary>
    /// SQL Server returns int/short/bit/decimal; the screens work with long/double (what they always did), so the columns are widened here.
    /// DateTime values are shown as text "yyyy-MM-dd HH:mm:ss".
    /// </summary>
    static DataTable Normalize(DataTable raw)
    {
        var dt = new DataTable(raw.TableName);
        foreach (DataColumn col in raw.Columns)
        {
            Type t = col.DataType;
            Type target =
                t == typeof(int) || t == typeof(short) || t == typeof(byte) || t == typeof(sbyte) || t == typeof(bool) ? typeof(long) :
                t == typeof(decimal) || t == typeof(float) ? typeof(double) :
                t == typeof(DateTime) ? typeof(string) : t;
            dt.Columns.Add(col.ColumnName, target);
        }
        dt.BeginLoadData();
        foreach (DataRow r in raw.Rows)
        {
            var vals = new object[raw.Columns.Count];
            for (int i = 0; i < vals.Length; i++)
            {
                object v = r[i];
                if (v is DBNull) { vals[i] = DBNull.Value; continue; }
                Type target = dt.Columns[i].DataType;
                vals[i] = v is DateTime d ? d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        : v.GetType() == target ? v
                        : Convert.ChangeType(v, target, CultureInfo.InvariantCulture);
            }
            dt.Rows.Add(vals);
        }
        dt.EndLoadData();
        return dt;
    }

    /// <summary>Connected read of ONE value (count, total, max ...): ExecuteScalar. NULL becomes default(T).</summary>
    public static T Scalar<T>(string sql, params (string Name, object? Value)[] p)
    {
        using var c = Open();
        using var cmd = new SqlCommand(sql, c);
        Bind(cmd, p);
        var o = cmd.ExecuteScalar();
        if (o == null || o is DBNull) return default!;
        return (T)Convert.ChangeType(o, typeof(T), CultureInfo.InvariantCulture);
    }

    // ---------- writes ----------

    /// <summary>INSERT / UPDATE / DELETE (one or several statements) in one transaction. Returns the number of affected rows.</summary>
    public static int Execute(string sql, params (string Name, object? Value)[] p) => Exec(true, sql, p);

    static int Exec(bool notify, string sql, (string Name, object? Value)[] p)
    {
        int n;
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            try
            {
                using var cmd = new SqlCommand(sql, c, tx);
                Bind(cmd, p);
                n = cmd.ExecuteNonQuery();
                tx.Commit();
            }
            catch (Exception)
            {
                SafeRollback(tx);      // nothing of a failed statement stays in the database
                throw;                 // the screen shows a friendly message (Ui.Error)
            }
        }
        if (notify) DataChanged?.Invoke();
        return n;
    }

    static void SafeRollback(SqlTransaction tx)
    {
        try { tx.Rollback(); }
        catch (Exception swallowed) { /* the connection is already broken: the server has rolled the transaction back by itself */ InventoryManager.Network.NetDiag.Ignore(swallowed); }
    }

    /// <summary>
    /// TRANSACTION scenario: a stock movement is TWO related commands that must succeed or fail together.
    ///   1. UPDATE Products      (change the quantity)
    ///   2. INSERT StockMovements (write the history line)
    /// Both use the same connection AND the same SqlTransaction. Both succeed -> Commit; either fails -> Rollback of both.
    /// (e.g. stock-out larger than the stock violates CK_Products_Quantity in step 1; a history reason longer than 200 characters fails in step 2
    /// AFTER the quantity was already changed - the Rollback puts the quantity back.)
    /// </summary>
    public static void ApplyStockMovement(long productId, int delta, string reason)
    {
        using (var c = Open())
        using (var tx = c.BeginTransaction())
        {
            try
            {
                using (var upd = new SqlCommand("UPDATE Products SET Quantity = Quantity + @d WHERE Id = @id", c, tx))
                {
                    Bind(upd, new (string, object?)[] { ("@d", delta), ("@id", productId) });
                    if (upd.ExecuteNonQuery() != 1)
                        throw new InvalidOperationException("The product no longer exists.");
                }
                using (var ins = new SqlCommand(
                    "INSERT INTO StockMovements(ProductId, Delta, Reason, CreatedAt) VALUES(@id, @d, @r, @now)", c, tx))
                {
                    Bind(ins, new (string, object?)[] { ("@id", productId), ("@d", delta), ("@r", reason), ("@now", DateTime.Now) });
                    ins.ExecuteNonQuery();
                }
                tx.Commit();
            }
            catch (SqlException)
            {
                SafeRollback(tx);
                throw;
            }
            catch (Exception)
            {
                SafeRollback(tx);
                throw;
            }
        }
        DataChanged?.Invoke();
    }

    // ---------- settings ----------

    /// <summary>Connected read with SqlDataReader (ExecuteReader); a NULL value falls back to the default.</summary>
    public static string GetSetting(string key, string fallback = "")
    {
        using var c = Open();
        using var cmd = new SqlCommand("SELECT SettingValue FROM Settings WHERE SettingKey = @k", c);
        Bind(cmd, new (string, object?)[] { ("@k", key) });
        using var r = cmd.ExecuteReader();
        if (r.Read() && !r.IsDBNull(0))
        {
            string v = r.GetString(0);
            return v.Length == 0 ? fallback : v;
        }
        return fallback;
    }

    public static void SetSetting(string key, string value) =>
        Exec(false, @"UPDATE Settings SET SettingValue = @v WHERE SettingKey = @k;
                      IF @@ROWCOUNT = 0 INSERT INTO Settings(SettingKey, SettingValue) VALUES(@k, @v);",
             new (string, object?)[] { ("@k", key), ("@v", value) });

    public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    // ---------- schema ----------

    /// <summary>Creates the database, the tables and the sample data (Database/InventoryManager.sql, embedded in the program) when they do not exist yet.</summary>
    public static void Init()
    {
        var master = new SqlConnectionStringBuilder(ConnStr) { InitialCatalog = "master", Pooling = false };
        using (var c = new SqlConnection(master.ConnectionString))
        {
            c.Open();
            foreach (string batch in ScriptBatches())
            {
                using var cmd = new SqlCommand(batch, c) { CommandTimeout = 60 };
                cmd.ExecuteNonQuery();
            }
        }
        SqlConnection.ClearAllPools();   // the first pooled connection must not remember the 'master' context
    }

    static IEnumerable<string> ScriptBatches()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("InventoryManager.sql")
            ?? throw new InvalidOperationException("The embedded database script InventoryManager.sql was not found.");
        using var reader = new StreamReader(stream);
        string script = reader.ReadToEnd();
        foreach (string part in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (part.Trim().Length > 0) yield return part;
    }
}
