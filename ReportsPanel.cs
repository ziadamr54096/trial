using System.Data;
using System.Globalization;
using System.Text;

namespace InventoryManager;

/// <summary>Reports + statistics + chart, with an async CSV export that reports progress.</summary>
public partial class ReportsPanel : UserControl
{
    record ReportDef(string Name, string Sql, string ValueCol, bool Chart, bool UsesSince = false);

    static readonly ReportDef[] Defs =
    {
        new("Stock value by category",
            @"SELECT COALESCE(NULLIF(Category,''),'Uncategorized') AS Category, COUNT(*) AS Products,
                     SUM(Quantity) AS Units, ROUND(SUM(Quantity*UnitPrice),2) AS StockValue
              FROM Products GROUP BY COALESCE(NULLIF(Category,''),'Uncategorized') ORDER BY StockValue DESC", "StockValue", true),
        new("Reorder list (low and out of stock)",
            @"SELECT p.Sku, p.Name AS Product, p.Quantity, p.ReorderLevel,
                     CASE WHEN p.ReorderLevel*2 - p.Quantity > 0 THEN p.ReorderLevel*2 - p.Quantity ELSE 0 END AS SuggestedOrder, COALESCE(s.Name,'-') AS Supplier
              FROM Products p LEFT JOIN Suppliers s ON s.Id = p.SupplierId
              WHERE p.Quantity <= p.ReorderLevel ORDER BY p.Quantity", "SuggestedOrder", false),
        new("Stock movements - last 30 days",
            @"SELECT m.CreatedAt AS Date, p.Sku, p.Name AS Product, m.Delta, m.Reason
              FROM StockMovements m JOIN Products p ON p.Id = m.ProductId
              WHERE m.CreatedAt >= @since ORDER BY m.Id DESC", "Delta", false, true),
        new("Top 10 products by stock value",
            @"SELECT TOP (10) p.Name AS Product, p.Quantity, p.UnitPrice, ROUND(p.Quantity*p.UnitPrice,2) AS StockValue
              FROM Products p ORDER BY StockValue DESC", "StockValue", true),
        new("Supplier summary",
            @"SELECT s.Name AS Supplier, COUNT(p.Id) AS Products, COALESCE(SUM(p.Quantity),0) AS Units,
                     ROUND(COALESCE(SUM(p.Quantity*p.UnitPrice),0),2) AS StockValue
              FROM Suppliers s LEFT JOIN Products p ON p.SupplierId = s.Id
              GROUP BY s.Id, s.Name ORDER BY StockValue DESC", "StockValue", true)
    };

    bool ready;

    static readonly Color Neutral = Color.DimGray, Good = Color.SeaGreen, Warn = Color.DarkOrange, Bad = Color.Firebrick;

    CancellationTokenSource? _opCts;     // the export that is running right now (null when idle)
    CancellationTokenSource? _loadCts;   // the newest report query; an older query that finishes later is ignored

    public ReportsPanel()
    {
        InitializeComponent();   // visual layout only - see ReportsPanel.Designer.cs
    }

    // ---------- runtime initialisation (skipped inside the Visual Studio Designer) ----------

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (Ui.InDesigner(this) || ready) return;

        // The report list is data-driven (Defs above), so the combo box is filled here rather than in the Designer.
        cboReport.Items.AddRange(Defs.Select(d => (object)d.Name).ToArray());
        cboReport.SelectedIndex = 0;
        ready = true;
        Db.DataChanged -= Run;
        Db.DataChanged += Run;
        Disposed -= OnPanelDisposed;
        Disposed += OnPanelDisposed;
        SetExportBusy(false);
        SetStatus("Ready", Neutral);
        Run();
    }

    void OnPanelDisposed(object? sender, EventArgs e)
    {
        Db.DataChanged -= Run;
        _opCts?.Cancel();      // closing the screen (log out / exit) stops a running export and removes its partial files
        _loadCts?.Cancel();
    }

    // ---------- GUI state helpers (always called on the UI thread) ----------

    void SetStatus(string text, Color color)
    {
        if (IsDisposed) return;
        lblOpStatus.ForeColor = color;
        lblOpStatus.Text = text;
    }

    void SetExportBusy(bool busy)
    {
        if (IsDisposed) return;
        btnExport.Enabled = btnExportAll.Enabled = chkSlow.Enabled = !busy;
        btnCancel.Enabled = busy;
    }

    // ---------- event handlers (wired in the Designer) ----------

    void cboReport_SelectedIndexChanged(object? sender, EventArgs e) { if (ready) Run(); }
    void btnRun_Click(object? sender, EventArgs e) => Run();

    void btnCancel_Click(object? sender, EventArgs e)
    {
        if (_opCts == null) return;
        btnCancel.Enabled = false;
        SetStatus("Cancelling...", Warn);
        _opCts.Cancel();       // cooperative: the worker notices at its next ThrowIfCancellationRequested
    }

    async void btnExport_Click(object? sender, EventArgs e)
    {
        if (_opCts != null) return;
        if (dgvReport.DataSource is not DataTable shown || shown.Rows.Count == 0) { Ui.Warn("Run a report that has data first."); return; }
        using var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = $"report_{DateTime.Now:yyyyMMdd_HHmm}.csv" };
        if (dlg.ShowDialog() != DialogResult.OK) return;

        string path = dlg.FileName;
        bool slow = chkSlow.Checked;
        DataTable snapshot = shown.Copy();     // copied on the UI thread: the worker never touches the table the grid shows
        await RunExportAsync(
            (ct, prog) => Task.Run(() => { WriteCsv(snapshot, path, prog, ct, slow); return "Report saved to " + path; }, ct),
            () => TryDelete(path));
    }

    async void btnExportAll_Click(object? sender, EventArgs e)
    {
        if (_opCts != null) return;
        using var dlg = new FolderBrowserDialog { Description = "Choose a folder for the report files (one CSV file per report)." };
        if (dlg.ShowDialog() != DialogResult.OK) return;

        string folder = dlg.SelectedPath, stamp = DateTime.Now.ToString("yyyyMMdd_HHmm");
        bool slow = chkSlow.Checked;
        var created = new List<string>();      // touched only by the worker, and read after it has finished
        await RunExportAsync(
            (ct, prog) => Task.Run(() =>
            {
                for (int i = 0; i < Defs.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var def = Defs[i];
                    DataTable table = QueryReport(def);                   // real database work on the worker thread
                    string file = Path.Combine(folder, $"{i + 1:00}_{SafeName(def.Name)}_{stamp}.csv");
                    created.Add(file);
                    WriteCsv(table, file, new ScaledProgress(prog, i, Defs.Length), ct, slow);
                }
                return $"{Defs.Length} report files saved to {folder}";
            }, ct),
            () => created.ForEach(TryDelete));
    }

    /// <summary>
    /// Runs one cancellable export: disables the start buttons, shows Processing / In progress / Completed / Cancelled / Failed,
    /// and always restores the controls in finally. The IProgress is created HERE (UI thread), so its callbacks run on the UI thread.
    /// </summary>
    async Task RunExportAsync(Func<CancellationToken, IProgress<int>, Task<string>> work, Action cleanupAfterStop)
    {
        if (_opCts != null) return;
        using var cts = new CancellationTokenSource();
        _opCts = cts;
        SetExportBusy(true);
        progress.Value = 0;
        SetStatus("Processing...", Neutral);
        var prog = new Progress<int>(v =>
        {
            if (IsDisposed) return;
            progress.Value = Math.Clamp(v, 0, 100);
            SetStatus($"In progress... {progress.Value}%", Neutral);
        });
        try
        {
            string result = await work(cts.Token, prog);
            if (IsDisposed) return;
            progress.Value = 100;
            SetStatus("Completed. " + result, Good);
        }
        catch (OperationCanceledException)
        {
            cleanupAfterStop();                    // the half-written file(s) are removed
            if (IsDisposed) return;
            progress.Value = 0;
            SetStatus("Cancelled. No file was kept; you can start the export again.", Warn);
        }
        catch (Exception ex)
        {
            cleanupAfterStop();
            if (IsDisposed) return;
            progress.Value = 0;
            SetStatus("Failed: " + ex.Message, Bad);
            Ui.Error(ex);
        }
        finally
        {
            _opCts = null;                         // cleared before the source is disposed (end of the using block)
            SetExportBusy(false);                  // restore the controls after completion, cancellation AND failure
        }
    }

    // ---------- reports ----------

    static DataTable QueryReport(ReportDef def) =>
        def.UsesSince ? Db.Query(def.Sql, ("@since", DateTime.Now.AddDays(-30))) : Db.Query(def.Sql);

    /// <summary>Loads the selected report on a worker thread. Starting a new run supersedes the previous one.</summary>
    async void Run()
    {
        if (IsDisposed) return;
        if (InvokeRequired)                                    // Db.DataChanged may be raised on any thread
        {
            if (IsHandleCreated) BeginInvoke(new Action(Run));
            return;
        }

        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();    // (no timers or wait handles, so nothing needs disposing)
        var ct = cts.Token;
        try
        {
            var def = Defs[Math.Max(cboReport.SelectedIndex, 0)];
            if (_opCts == null) SetStatus($"Processing: loading \"{def.Name}\"...", Neutral);
            DataTable dt = await Task.Run(() => QueryReport(def), ct);
            if (ct.IsCancellationRequested || IsDisposed) return;      // a newer run replaced this one

            dgvReport.DataSource = dt;

            var vals = dt.AsEnumerable().Where(r => r[def.ValueCol] is not DBNull)
                         .Select(r => Convert.ToDouble(r[def.ValueCol])).ToList();
            lblStats.Text = vals.Count == 0
                ? "No data for this report."
                : $"Rows: {dt.Rows.Count}     Total: {vals.Sum():N2}     Average: {vals.Average():N2}     Max: {vals.Max():N2}     Min: {vals.Min():N2}";

            chart.Title = def.Chart ? def.Name : "";
            chart.SetData(def.Chart
                ? dt.AsEnumerable().Take(10).Select(r => (Convert.ToString(r[0]) ?? "", Convert.ToDouble(r[def.ValueCol])))
                : Enumerable.Empty<(string, double)>());
            if (_opCts == null) SetStatus("Ready", Neutral);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;     // superseded by a newer run: nothing to show
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            if (_opCts == null) SetStatus("Failed: the report could not be loaded.", Bad);
            Ui.Error(ex);
        }
    }

    // ---------- CSV writing (runs on a worker thread) ----------

    /// <summary>Slow mode is a demonstration aid: a short pause per row so a cancel request can be tried. The pause ends at once on cancel.</summary>
    static void WriteCsv(DataTable dt, string path, IProgress<int> prog, CancellationToken ct, bool slow)
    {
        using (var w = new StreamWriter(path, false, new UTF8Encoding(true)))
        {
            w.WriteLine(string.Join(",", dt.Columns.Cast<DataColumn>().Select(c => Esc(c.ColumnName))));
            for (int i = 0; i < dt.Rows.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (slow && ct.WaitHandle.WaitOne(150)) ct.ThrowIfCancellationRequested();
                w.WriteLine(string.Join(",", dt.Rows[i].ItemArray.Select(v => Esc(Convert.ToString(v, CultureInfo.InvariantCulture)))));
                prog.Report((i + 1) * 100 / dt.Rows.Count);
            }
        }
        prog.Report(100);
    }

    /// <summary>Maps one report's 0-100 progress onto its share of the whole "export all" job.</summary>
    sealed class ScaledProgress : IProgress<int>
    {
        readonly IProgress<int> _inner; readonly int _index, _count;
        public ScaledProgress(IProgress<int> inner, int index, int count) { _inner = inner; _index = index; _count = count; }
        public void Report(int value) => _inner.Report((_index * 100 + value) / _count);
    }

    static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => bad.Contains(c) || c == ' ' ? '_' : c).ToArray());
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Could not remove partial file '{path}': {ex.Message}");
        }
    }

    static string Esc(string? s)
    {
        s ??= "";
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
