/* =====================================================================
   Transaction demo (SSMS): shows Commit and Rollback on the real tables.
   The application does the same in C#: Db.ApplyStockMovement()
   (BeginTransaction / Commit / Rollback on one SqlConnection).
   ===================================================================== */
USE InventoryManagerDb;
GO

DECLARE @id INT = (SELECT Id FROM dbo.Products WHERE Sku = N'EL-001');
SELECT N'before' AS Step, Quantity FROM dbo.Products WHERE Id = @id;

/* 1) COMMIT: both commands succeed -> both are saved */
BEGIN TRANSACTION;
    UPDATE dbo.Products SET Quantity = Quantity + 10 WHERE Id = @id;
    INSERT INTO dbo.StockMovements(ProductId, Delta, Reason, CreatedAt) VALUES (@id, 10, N'Demo: committed', SYSDATETIME());
COMMIT TRANSACTION;
SELECT N'after COMMIT (+10)' AS Step, Quantity FROM dbo.Products WHERE Id = @id;

/* 2) ROLLBACK: command 1 succeeds, command 2 fails (reason longer than 200 characters) -> command 1 is undone too */
BEGIN TRY
    BEGIN TRANSACTION;
        UPDATE dbo.Products SET Quantity = Quantity + 10 WHERE Id = @id;
        INSERT INTO dbo.StockMovements(ProductId, Delta, Reason, CreatedAt)
        VALUES (@id, 10, REPLICATE(N'x', 300), SYSDATETIME());      -- fails: string would be truncated
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    SELECT N'ROLLBACK because: ' + ERROR_MESSAGE() AS Step;
END CATCH;
SELECT N'after ROLLBACK (unchanged)' AS Step, Quantity FROM dbo.Products WHERE Id = @id;
GO
