# Inventory Manager / Stockora (CS 312 group project)

C# / .NET 8 Windows Forms + **SQL Server** (ADO.NET, `Microsoft.Data.SqlClient`).

## Run (Visual Studio 2022)
1. Install the **".NET desktop development"** workload, .NET 8 SDK and **SQL Server Express LocalDB** (verify installation).
2. Open `InventoryManager.sln`, press **F5**. NuGet restores `Microsoft.Data.SqlClient`.
3. First start: the program creates the database `InventoryManagerDb` on `(localdb)\MSSQLLocalDB`, creates the tables and inserts the sample
   data by running **`InventoryManager/Database/InventoryManager.sql`** (embedded in the program). Nothing has to be set up by hand.
4. The first-run screen asks you to create the administrator account (no default password exists), then sign in.

Using another SQL Server (e.g. SQL Express)? Set the environment variable `INVENTORY_DB_SERVER` (for example `.\SQLEXPRESS`) before starting.
Prefer to build the database by hand? Open `Database/InventoryManager.sql` in SSMS and run it (safe to run repeatedly).
`Database/TransactionRollbackDemo.sql` shows Commit and Rollback on the real tables.

## Database design (`Database/InventoryManager.sql`)
```
Suppliers 1 ----< Products 1 ----< StockMovements          Settings (key/value)        Users (sign-in accounts)
 PK Id             PK Id             PK Id                    PK SettingKey               PK Id, UQ Username
 UQ Name           UQ Sku            FK ProductId -> Products
                   FK SupplierId -> Suppliers (ON DELETE SET NULL)    FK ProductId ON DELETE CASCADE
                   CHECK UnitPrice/Quantity/ReorderLevel >= 0
```
Data types: `INT IDENTITY` keys, `NVARCHAR(n)` text, `DECIMAL(10,2)` prices, `INT` quantities, `DATETIME2(0)` dates, `BIT` flags.
Sample data: 3 suppliers, 12 products, initial stock movements.

## Where each required item lives
| # | Assignment item | Where in the code |
|---|-----------------|-------------------|
| 1 | Database design, keys, sample data | `Database/InventoryManager.sql` |
| 2 | ADO.NET connectivity | `Db.cs`: `SqlConnectionStringBuilder`, `SqlConnection` in `using`, `SqlCommand`, errors shown by `Ui.Error` (maps `SqlException.Number`) |
| 3 | Reading data | `ExecuteReader` -> `Db.GetSetting` (NULL handled with `IsDBNull`); `ExecuteScalar` -> `Db.Scalar` (counts, totals); `SELECT` everywhere |
| 4 | CRUD | Products / Suppliers panels (Add, Update, Delete via `ExecuteNonQuery`; the affected-row count is checked for Update/Delete), Stock Movements (insert), Users (admin) |
| 5 | Parameterised SQL | every query uses `@parameters` (`Db.Bind` creates typed `SqlParameter`s: NVarChar, Int, BigInt, Decimal, Bit, DateTime2); no user text is concatenated into SQL |
| 6 | Search + filtering | Products: live search + status filter (all / low / out); Suppliers search; Movements history search |
| 7 | DataTable / DataSet / SqlDataAdapter | `Db.Query` (`SqlDataAdapter.Fill` -> `DataTable`); `Db.QuerySet` -> `DataSet` (Suppliers + Categories lookups in `ProductsPanel.Reload`); `SqlDataReader` for the connected case |
| 8 | Data binding | `DataTable` -> `BindingSource` -> `DataGridView` (Products, Suppliers, Movements); combo boxes bound with `DataSource/DisplayMember/ValueMember` |
| 9 | DataGridView | all list screens; click a row to load it for editing; refreshed after every change |
| 10 | Refresh after changes | `Db.DataChanged` event -> every open panel reloads from the database |
| 11 | Select -> edit | `FillFromSelection` -> Update uses the primary key `Id` |
| 12 | Input validation | SKU regex, name length, price > 0, phone / e-mail formats, stock-out <= stock, reason length, password policy; messages via `Ui.Warn` |
| 13 | Exception handling | `try/catch/finally` in `Db` and every handler; `Ui.Error` turns `SqlException` numbers (duplicate key 2627/2601, constraint 547, NULL 515, too long 8152, connection errors) into plain messages; global handlers in `Program.cs` |
| 14 | Transactions | `Db.ApplyStockMovement`: `BeginTransaction` -> UPDATE quantity + INSERT history on the same connection/transaction -> `Commit`, or `Rollback` of both when either fails. Used by Stock Movements and by network stock requests |
| 15 | Reports / statistics / charts | Reports tab (5 SQL reports with total / average / min / max + chart, CSV export), Dashboard KPIs + GDI+ bar and donut charts, all computed from the database |

## Other features (earlier weeks)
GDI+ custom controls (`KpiCard`, `BarChart`, `DonutChart`), async loading (`Task.Run`), SMTP low-stock e-mail, sign-in with PBKDF2 password
hashes, LAN client/server networking.

| # | Earlier requirement | Where |
|---|---------------------|-------|
| 1-3 | GUI / Windows Forms / C# | `MainForm` + one `UserControl` per tab, each with its own `.Designer.cs` |
| 10 | GDI+ | `KpiCard.cs`, `BarChart.cs`, `DonutChart.cs`: custom `OnPaint` controls (Toolbox items) |
| 11 | Multithreading / async | dashboard loads via `Task.Run`; CSV export with progress; SMTP send/test are `async` |
| 12 | Networking | `AlertService.cs` (TCP + SMTP), `Network/` (LAN client/server) |

## The error "Failed to enable constraints..."
This is `System.Data.ConstraintException`. It is raised when a `DataTable`/`DataSet` that has
constraints (primary key, unique, NOT NULL / AllowDBNull = false, foreign key - typically from a typed
DataSet `.xsd`) is filled with rows that violate them. The usual causes are a JOIN query that repeats the
key column, NULL values in a column marked not-null, or duplicate / orphan keys.

How this project avoids it: `Db.Query()` fills a plain `DataTable` (SqlDataAdapter.Fill, no FillSchema) with no constraints; integrity is
enforced by SQL Server (UNIQUE, NOT NULL, FOREIGN KEY, CHECK) and by form validation, and violations are shown as
readable messages by `Ui.Error()`.

If you keep a DataSet/TableAdapter in another project, fix it with one of:
```csharp
ds.EnforceConstraints = false;      // before Fill()
adapter.Fill(ds.Products);
// find the offending rows instead of guessing:
foreach (DataRow r in ds.Products.GetErrors()) Console.WriteLine(r.RowError);
```
or in the designer: set the table's key / `AllowDBNull` to match the real data, and never mark the key
column of a JOINed table as a primary key.

## E-mail alerts (Settings tab)
Gmail: smtp.gmail.com, port 587, SSL on, and an **App Password** (2-Step Verification must be on).
The password is stored in the local database - fine for coursework, use a secret store for real deployments.

## Visual Studio Designer support
Every screen is a `partial` class split into two files:

| Component | Code (runtime logic) | Designer (layout, editable visually) |
|-----------|----------------------|--------------------------------------|
| Main window | `MainForm.cs` | `MainForm.Designer.cs` |
| Dashboard | `DashboardPanel.cs` | `DashboardPanel.Designer.cs` |
| Products | `ProductsPanel.cs` | `ProductsPanel.Designer.cs` |
| Suppliers | `SuppliersPanel.cs` | `SuppliersPanel.Designer.cs` |
| Stock Movements | `MovementsPanel.cs` | `MovementsPanel.Designer.cs` |
| Reports | `ReportsPanel.cs` | `ReportsPanel.Designer.cs` |
| Settings | `SettingsPanel.cs` | `SettingsPanel.Designer.cs` |
| KPI card / bar chart / donut chart | `KpiCard.cs`, `BarChart.cs`, `DonutChart.cs` | custom controls (Toolbox) |

Rules used: constructors only call `InitializeComponent()`; all database / subscription work happens in `OnLoad`
and is skipped when `Ui.InDesigner(this)` is true, so the Designer never needs a database.
To use the Designer: **Build the project first** (custom controls must be compiled), then double-click a `.cs`
file (or right-click > View Designer). Do not put code inside `InitializeComponent()`.
Not in the Designer by design: the report-name list in `ReportsPanel` (filled from `Defs` so it cannot drift from the SQL),
and grid columns (generated from the query at runtime).

## Sign-in and account management (Auth/)
Start-up flow: `Program.Main` -> `Db.Init()` -> `AuthSchema.Ensure()` -> `StartupFlow.Run()`:
**[first-run admin setup] -> LoginForm -> MainForm -> (Log out) -> LoginForm ...**

* The embedded SQL Server script creates `Users` if missing; `AuthSchema.Ensure()` checks that the table exists. Existing inventory tables are not dropped.
* Passwords: salted PBKDF2-HMAC-SHA256 (600,000 iterations, per-user random salt, constant-time compare); no plain text anywhere.
* No self-registration. Accounts are created only by an Admin (**Manage users**). The first Admin is created by the person who
  starts the app for the first time (setup form) - no default account or password exists. Setup is refused once an active Admin exists.
* Inactive accounts cannot sign in. 5 wrong passwords lock the account for 5 minutes.
* Admin-created / reset passwords are temporary: the user must choose their own at the next sign-in.
* Commands live in the main window's **system menu** (click the window icon / right-click the title bar / Alt+Space):
  *Signed in as ...*, *Change my password...*, *Manage users...* (admins only), *Log out*. MainForm itself is unchanged.
* Forms (LoginForm, FirstAdminSetupForm, ChangePasswordForm, UserManagementForm) and the BrandHeader control are all editable in the Designer.
* "Remember me" stores only the username in `%LOCALAPPDATA%\InventoryManager\last-user.txt`.
* Lost the only admin password? Close the app and delete the admin row from `Users` (e.g. in SSMS: `DELETE FROM dbo.Users WHERE Role = N'Admin'`);
  the next start offers the first-run setup again.

## LAN networking (Network tab)
New **Network** tab: TCP client/server over the LAN (server on one PC, clients connect by IP + port), live device list, messaging,
broadcast, pop-up notifications, stock-update / low-stock alerts, client-to-server stock requests. See **docs/NETWORK_GUIDE.md**
(architecture, two-computer test plan, firewall setup, demonstration script).
All code is in `Network/` (protocol + sockets in `Network/Core`, which has no WinForms/database dependency).
