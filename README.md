# Stockora – Inventory Management System

**CS312 – Modern Development Tools | Final Integrated Project | Team 7**  
Misr University for Science and Technology (MUST)

## A. Problem Definition & Requirements

### Project description
Stockora is an integrated Windows desktop application for managing products, suppliers, stock movements, inventory reports, user accounts and LAN communication. It combines Windows Forms, GDI+ visualization, SQL Server, ADO.NET, asynchronous operations and TCP networking in one Visual Studio solution.

### Problem definition
Manual or disconnected inventory records make stock levels, shortages, supplier information and inventory value difficult to track. Quantity changes and movement history must stay consistent, long-running operations should not freeze the interface, and connected devices need a way to exchange inventory information.

### Project objectives
- Centralize inventory records and simplify everyday inventory operations.
- Validate input and preserve consistency with database constraints and transactions.
- Provide useful statistics, visual reports and low-stock alerts.
- Keep the interface responsive during database loading, report export and network activity.
- Support communication and server-side stock requests over a trusted LAN.

### Target users & main actors
- **Inventory staff / operators:** manage products, suppliers and stock movements, search records and run reports.
- **Inventory managers:** monitor inventory value, shortages and movement history.
- **Application administrators:** create and manage user accounts, reset passwords and assign roles.
- **Network server and client operators:** start a server or connect to it, exchange messages and query or request adjustments to server stock.

### Main functional requirements and modules
| Module | Main functionality | Source location (under `InventoryManager/`) |
|---|---|---|
| Authentication | First administrator setup, login, password changes and administrator-only user management | `Auth/` |
| Dashboard | KPI cards, category-value bar chart, stock-status donut chart, low-stock grid and email alert action | `DashboardPanel.cs`, `KpiCard.cs`, `BarChart.cs`, `DonutChart.cs` |
| Products | Add, edit, delete, search and filter products; validate product fields | `ProductsPanel.cs` |
| Suppliers | Add, edit, delete and search suppliers | `SuppliersPanel.cs` |
| Stock movements | Stock-in/out, searchable history, atomic quantity update and history insertion | `MovementsPanel.cs`, `Db.cs` |
| Reports | Five database reports, statistics, charts and cancellable CSV export | `ReportsPanel.cs` |
| Settings | SMTP configuration and testing for optional low-stock email alerts | `SettingsPanel.cs`, `AlertService.cs` |
| Networking | TCP server/client, multiple clients, device list, chat, broadcast, stock queries/adjustments and alerts | `Network/` |

## B. Technical Documentation

### Technologies used
- C#, .NET 8 (`net8.0-windows`), Windows Forms, Visual Studio 2022.
- Event-driven programming, partial designer classes, OOP and custom GDI+ controls (`OnPaint`).
- SQL Server / SQL Server Express LocalDB, ADO.NET (`Microsoft.Data.SqlClient` 5.2.2), parameterized SQL, `DataTable`, `DataSet`, `BindingSource` and `DataGridView`.
- Task-based asynchronous programming, cancellation tokens, progress reporting and thread synchronization.
- TCP sockets (`TcpListener`, `TcpClient`, `NetworkStream`), length-prefixed UTF-8 JSON messages.

### Project structure
```text
InventoryManager.sln
InventoryManager/
  InventoryManager.csproj
  Program.cs, MainForm.cs, MainForm.Designer.cs
  Db.cs, Ui.cs, AlertService.cs
  DashboardPanel.cs, ProductsPanel.cs, SuppliersPanel.cs
  MovementsPanel.cs, ReportsPanel.cs, SettingsPanel.cs
  *.Designer.cs
  KpiCard.cs, BarChart.cs, DonutChart.cs
  Auth/
  Database/InventoryManager.sql
  Database/TransactionRollbackDemo.sql
  Network/Core/
  Network/
  docs/NETWORK_GUIDE.md
  README.md
README.md
.gitignore
```
Additional technical references: [database and code map](InventoryManager/README.md) and [network guide](InventoryManager/docs/NETWORK_GUIDE.md).

## Build and run
1. Windows 10/11, Visual Studio 2022 with the **.NET desktop development** workload, .NET 8 SDK, and SQL Server Express LocalDB installed (verify it in Visual Studio Installer or install it separately). Internet access may be needed for first-time NuGet restore.
2. Clone or download this repository and open `InventoryManager.sln`. Restore NuGet packages, choose **Build → Rebuild Solution**, then press **F5**.
3. First start: create the administrator account on the first-run screen, then sign in.

## Database setup
* Automatic: on first start the program creates the database `InventoryManagerDb` on `(localdb)\MSSQLLocalDB` and runs `InventoryManager/Database/InventoryManager.sql` (tables, keys, sample data).
* Manual: open that script in SSMS and run it (safe to repeat). `InventoryManager/Database/TransactionRollbackDemo.sql` demonstrates Commit and Rollback.
* Another SQL Server: set the environment variable `INVENTORY_DB_SERVER` (for example `.\SQLEXPRESS`) before starting.

## Network module: start the Server, connect the Clients
The Server and the Client are both in the **Network** tab (`Network/` folder). One running copy of the program is either the Server or a Client.

**Same computer (localhost) – Server + 2 Clients = 3 copies of the program**
1. Run the program (copy 1), sign in, open **Network → A. Server Configuration**, keep port **5000**, click **Start server**.
2. Run a second copy from `InventoryManager/bin/Debug/net8.0-windows/InventoryManager.exe` (copy 2), sign in, open **Network → B. Client Connection**:
   Server address **127.0.0.1**, port **5000**, device name e.g. `Client-A`, click **Connect**.
3. Run a third copy (copy 3) the same way with device name `Client-B`.
4. Try: send a chat message / broadcast, **Check stock** and **Apply change** for a SKU (for example `EL-001`), then stop the server and restart it.

**Different computers:** use the Server's LAN IPv4 address (shown in the Network tab as "Clients connect to ...") instead of 127.0.0.1, allow the program through Windows Firewall (Private networks).

| Setting | Default |
|---|---|
| Server IP (client side) | `127.0.0.1` (localhost) or the server's LAN IPv4 |
| Port | `5000` (1–65535) |
| Optional access code | empty |

## Implemented Multithreading and Asynchronous Programming features
* **Reports tab – cancellable export with progress** (`ReportsPanel.cs`): *Export CSV* (selected report) and *Export all reports* (5 reports → 5 CSV files) run in `Task.Run`.
  `CancellationTokenSource` + `ThrowIfCancellationRequested`, **Cancel** button, `Progress<int>` → `ProgressBar` and status label
  (Ready / Processing / In progress n % / Completed / Cancelled / Failed). A cancelled or failed export deletes its partial file(s);
  controls are restored in `finally` and the export can be started again. Tick **Slow demo** to add a short pause per row so Cancel can be tried on the small sample data.
* **Async database loading**: Dashboard, Reports, Products, Suppliers and Stock Movements load their data with `await Task.Run(...)`, so the window stays responsive.
  A sequence number / `CancellationToken` makes sure only the newest search result fills a grid. Handlers may be raised from any thread and re-post themselves with `InvokeRequired` / `BeginInvoke`.
* **Async e-mail alerts** (`AlertService.cs`): `async/await` with timeouts through `CancellationTokenSource`.
* **Thread-safe GUI updates**: `Progress<T>`, `SynchronizationContext.Post` (network controller), `InvokeRequired` + `BeginInvoke`. Cross-thread checking is never disabled.
* **Synchronization**: `lock` around the connected-client list, a per-connection `SemaphoreSlim` so frames are never interleaved, `Interlocked` counters, `ConcurrentDictionary` for client handlers and pending requests.
* **Exception handling**: `try/catch/finally`, `OperationCanceledException` handled separately from errors, and diagnostic logging for ignored network exceptions through `NetDiag.Ignore`.

## Implemented Network Application features
* **TCP server** (`Network/Core/NetworkServer.cs`): `TcpListener`, `AcceptTcpClientAsync`, one asynchronous handler per client, device registry, idle watchdog, graceful `StopAsync` (goodbye message, half-close, then close).
* **TCP client** (`Network/Core/NetworkClient.cs`): `TcpClient.ConnectAsync` with timeout, asynchronous receive loop, heartbeat, request/response matching, "Test connection".
* **Data transmission**: `NetworkStream.ReadAsync/WriteAsync`; JSON messages converted with `Encoding.UTF8.GetBytes/GetString`; **length-prefixed framing** (`FrameCodec`) so single messages are recovered from the TCP byte stream.
* **Multi-client**: many clients at once, each handled independently; one client leaving does not affect the others.
* **Project-specific features**: stock requests (`GET` / `ADJUST` a product's quantity on the server's database in one SQL transaction), automatic stock-update and low-stock broadcasts to all devices, chat to one device or broadcast, connected-device list on every machine.
* **GUI**: Start/Stop server, port, status, connected-device grid, log grid, toast notifications; client address/port/name, Connect/Disconnect/Test, send box, history. Controls are enabled/disabled according to the connection state.
* **Validation and errors**: empty/invalid address and port, empty message, not connected, server already running, already connected, port in use, server not running, timeouts, unexpected disconnections, server shutdown with clients connected.
* **Graceful shutdown**: closing the window stops the server / disconnects the client asynchronously before the window closes.


## Database design and integrity
The `InventoryManagerDb` database contains `Suppliers`, `Products`, `StockMovements`, `Settings` and `Users`. Suppliers have a one-to-many relationship with products; products have a one-to-many relationship with stock movements. The embedded SQL script creates the schema and sample records. `Db.ApplyStockMovement` updates the quantity and inserts a movement record within a single transaction, rolling back on failure. Windows authentication is used for the SQL connection; the configured Windows user needs the required database permissions.

## Operational notes
- Each application instance acts as server or client. Client stock requests operate on the server database; other local inventory tabs still use their own configured database. This is not full database replication.
- Network traffic uses plain TCP. Use a trusted private network and do not expose the port publicly.
- Email alerts require valid SMTP settings; never commit real passwords or database files. No default application administrator password is supplied.

## Final testing checklist
Run these checks on Windows before submission. This checklist describes tests to perform, not a claim that they have been executed for this package.

- Restore NuGet, rebuild the solution and run the application.
- Confirm first-run database setup and administrator creation/sign-in.
- Add, edit, delete, search and filter products and suppliers; verify grid refresh.
- Record stock-in/out, reject invalid stock-out and verify movement history; optionally run the rollback demo on a test database.
- Verify dashboard totals, charts and reports against database records.
- Export one or all reports; use Slow demo and Cancel; confirm the UI remains responsive and export can restart.
- Start server on port 5000, connect two clients with unique names, verify device list, private messages and broadcasts.
- Check stock and apply a test adjustment from a client, verify server quantity/history and alerts; disconnect a client and stop the server gracefully.
- Test invalid inputs, failed connections and optional SMTP configuration without publishing credentials.

## Team members
| Name | Student ID |
|---|---|
| Donia Ashraf | 200041181 |
| Fares Ahmed | 200042841 |
| Nada Osama | 200043782 |
| Ziad Amr | 200054096 |
| Mohamed Amr | 200053998 |
| Mark John | 200036305 |

Developed for academic purposes as part of CS312 – Modern Development Tools.
