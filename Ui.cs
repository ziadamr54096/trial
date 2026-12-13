using System.ComponentModel;
using Microsoft.Data.SqlClient;

namespace InventoryManager;

/// <summary>
/// Runtime helpers shared by the screens. Visual construction no longer lives here:
/// every screen builds its own controls in its .Designer.cs (InitializeComponent).
/// </summary>
public static class Ui
{
    public const string AppTitle = "Inventory Manager";

    const string Db_Server = @"default: (localdb)\MSSQLLocalDB, or the INVENTORY_DB_SERVER environment variable";

    /// <summary>
    /// True while a control is being hosted by the Visual Studio Designer. Works inside constructors too
    /// (where Control.DesignMode is still false). Runtime-only work (database, network, timers) must be skipped when this is true.
    /// </summary>
    public static bool InDesigner(Control c) =>
        LicenseManager.UsageMode == LicenseUsageMode.Designtime || c.Site?.DesignMode == true;

    public static void Error(Exception? ex)
    {
        string msg = ex switch
        {
            null => "An unknown error occurred.",
            SqlException { Number: 2627 or 2601 } =>
                "That value already exists. SKUs, supplier names and usernames must be unique.",
            SqlException { Number: 547 } s when s.Message.Contains("CHECK constraint") =>
                "A number is out of range (price, quantity and reorder level cannot be negative).",
            SqlException { Number: 547 } =>
                "This record is linked to other data, so the operation was blocked.",
            SqlException { Number: 515 } =>
                "A required field was left empty.",
            SqlException { Number: 8152 or 2628 } =>
                "A text value is too long for its database column. Please shorten it.",
            SqlException { Number: 208 or 4060 } =>
                "The database or one of its tables was not found. Run Database/InventoryManager.sql on your SQL Server, then restart the program.",
            SqlException { Number: -1 or 2 or 53 or 40 or 50 or 233 or 258 or 10060 or 10061 or 18456 } s =>
                "The program could not connect to SQL Server (" + Db_Server + "). Make sure SQL Server LocalDB (or your SQL Server) is installed and running.\n\nDetails: " + s.Message,
            SqlException s => "Database error " + s.Number + ": " + s.Message,
            _ => ex.Message
        };
        MessageBox.Show(msg, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    public static void Warn(string m) => MessageBox.Show(m, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    public static void Info(string m) => MessageBox.Show(m, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
    public static bool Confirm(string m) =>
        MessageBox.Show(m, AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
}
