/* =====================================================================
   CS312 - Inventory Manager (Stockora)
   SQL Server database script: database + tables + keys + sample data.
   Safe to run more than once (every statement checks before it creates).

   Two ways to use it
     1. Automatic: the application runs this script at start-up
        (it is embedded in the .exe), so nothing has to be done by hand.
     2. Manual: open it in SSMS / Azure Data Studio / sqlcmd and run it.
        Default server for the app: (localdb)\MSSQLLocalDB
   ===================================================================== */

IF DB_ID(N'InventoryManagerDb') IS NULL
    CREATE DATABASE InventoryManagerDb;
GO

USE InventoryManagerDb;
GO

/* ---------- Suppliers (1) -> (many) Products ---------- */
IF OBJECT_ID(N'dbo.Suppliers', N'U') IS NULL
CREATE TABLE dbo.Suppliers (
    Id      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Suppliers PRIMARY KEY,
    Name    NVARCHAR(100) NOT NULL CONSTRAINT UQ_Suppliers_Name UNIQUE,
    Phone   NVARCHAR(30)  NULL,
    Email   NVARCHAR(100) NULL,
    Address NVARCHAR(500) NULL
);
GO

/* ---------- Products ---------- */
IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
CREATE TABLE dbo.Products (
    Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    Sku          NVARCHAR(20)  NOT NULL CONSTRAINT UQ_Products_Sku UNIQUE,
    Name         NVARCHAR(150) NOT NULL,
    Category     NVARCHAR(100) NULL,
    SupplierId   INT NULL
                 CONSTRAINT FK_Products_Suppliers REFERENCES dbo.Suppliers(Id) ON DELETE SET NULL,
    UnitPrice    DECIMAL(10,2) NOT NULL CONSTRAINT DF_Products_UnitPrice DEFAULT 0
                 CONSTRAINT CK_Products_UnitPrice CHECK (UnitPrice >= 0),
    Quantity     INT NOT NULL CONSTRAINT DF_Products_Quantity DEFAULT 0
                 CONSTRAINT CK_Products_Quantity CHECK (Quantity >= 0),
    ReorderLevel INT NOT NULL CONSTRAINT DF_Products_Reorder DEFAULT 5
                 CONSTRAINT CK_Products_Reorder CHECK (ReorderLevel >= 0)
);
GO

/* ---------- Stock movements (history) : Products (1) -> (many) StockMovements ---------- */
IF OBJECT_ID(N'dbo.StockMovements', N'U') IS NULL
CREATE TABLE dbo.StockMovements (
    Id        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StockMovements PRIMARY KEY,
    ProductId INT NOT NULL
              CONSTRAINT FK_StockMovements_Products REFERENCES dbo.Products(Id) ON DELETE CASCADE,
    Delta     INT NOT NULL,
    Reason    NVARCHAR(200) NULL,
    CreatedAt DATETIME2(0) NOT NULL
);
GO

/* ---------- Application settings (key / value) ---------- */
IF OBJECT_ID(N'dbo.Settings', N'U') IS NULL
CREATE TABLE dbo.Settings (
    SettingKey   NVARCHAR(50)  NOT NULL CONSTRAINT PK_Settings PRIMARY KEY,
    SettingValue NVARCHAR(500) NULL
);
GO

/* ---------- User accounts (passwords are stored as salted PBKDF2 hashes, never in clear text) ---------- */
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
CREATE TABLE dbo.Users (
    Id                 INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    Username           NVARCHAR(32)  NOT NULL CONSTRAINT UQ_Users_Username UNIQUE,   -- default collation is case-insensitive
    FullName           NVARCHAR(100) NULL,
    PasswordHash       NVARCHAR(300) NOT NULL,
    Role               NVARCHAR(10)  NOT NULL CONSTRAINT DF_Users_Role DEFAULT N'User'
                       CONSTRAINT CK_Users_Role CHECK (Role IN (N'Admin', N'User')),
    IsActive           BIT NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT 1,
    MustChangePassword BIT NOT NULL CONSTRAINT DF_Users_MustChange DEFAULT 0,
    FailedAttempts     INT NOT NULL CONSTRAINT DF_Users_Failed DEFAULT 0,
    LockedUntil        DATETIME2(0) NULL,
    CreatedAt          DATETIME2(0) NOT NULL,
    CreatedBy          NVARCHAR(50) NULL,
    LastLoginAt        DATETIME2(0) NULL
);
GO

/* ---------- Indexes on the foreign keys (faster joins / filters) ---------- */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Products_SupplierId' AND object_id = OBJECT_ID(N'dbo.Products'))
    CREATE INDEX IX_Products_SupplierId ON dbo.Products(SupplierId);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_StockMovements_ProductId' AND object_id = OBJECT_ID(N'dbo.StockMovements'))
    CREATE INDEX IX_StockMovements_ProductId ON dbo.StockMovements(ProductId);
GO

/* ---------- Sample / initial data (only when the tables are empty) ---------- */
IF NOT EXISTS (SELECT 1 FROM dbo.Suppliers) AND NOT EXISTS (SELECT 1 FROM dbo.Products)
BEGIN
    INSERT INTO dbo.Suppliers(Name, Phone, Email, Address) VALUES
     (N'Delta Electronics',    N'+20 3 555 0101', N'sales@delta-electronics.example', N'Alexandria'),
     (N'Nile Office Supplies', N'+20 2 555 0202', N'orders@nile-office.example',      N'Cairo'),
     (N'Fresh Foods Co.',      N'+20 3 555 0303', N'info@freshfoods.example',         N'Alexandria');

    INSERT INTO dbo.Products(Sku, Name, Category, SupplierId, UnitPrice, Quantity, ReorderLevel)
    SELECT v.Sku, v.Name, v.Category, s.Id, v.UnitPrice, v.Quantity, v.ReorderLevel
    FROM (VALUES
     (N'EL-001', N'USB-C Cable',          N'Electronics', N'Delta Electronics',    5.50, 120, 30),
     (N'EL-002', N'Wireless Mouse',       N'Electronics', N'Delta Electronics',   14.99,   8, 10),
     (N'EL-003', N'Bluetooth Speaker',    N'Electronics', N'Delta Electronics',   39.00,   0,  5),
     (N'EL-004', N'Phone Charger 20W',    N'Electronics', N'Delta Electronics',   12.75,  45, 15),
     (N'OF-001', N'A4 Paper Ream',        N'Office',      N'Nile Office Supplies', 4.20, 200, 50),
     (N'OF-002', N'Ballpoint Pens (box)', N'Office',      N'Nile Office Supplies', 3.10,  18, 20),
     (N'OF-003', N'Stapler',              N'Office',      N'Nile Office Supplies', 6.80,  35, 10),
     (N'OF-004', N'Whiteboard Markers',   N'Office',      N'Nile Office Supplies', 7.50,   4, 10),
     (N'FD-001', N'Olive Oil 1L',         N'Food',        N'Fresh Foods Co.',      9.90,  60, 20),
     (N'FD-002', N'Instant Coffee 200g',  N'Food',        N'Fresh Foods Co.',      6.25,  25, 15),
     (N'FD-003', N'Green Tea (box)',      N'Food',        N'Fresh Foods Co.',      2.80,   0, 10),
     (N'FD-004', N'Dates 500g',           N'Food',        N'Fresh Foods Co.',      3.40,  70, 25)
    ) AS v(Sku, Name, Category, SupplierName, UnitPrice, Quantity, ReorderLevel)
    JOIN dbo.Suppliers s ON s.Name = v.SupplierName;

    INSERT INTO dbo.StockMovements(ProductId, Delta, Reason, CreatedAt)
    SELECT Id, Quantity, N'Initial stock', SYSDATETIME() FROM dbo.Products WHERE Quantity > 0;
END
GO
