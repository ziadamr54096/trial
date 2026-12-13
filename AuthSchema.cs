namespace InventoryManager.Auth;

/// <summary>
/// The Users table is created by Database/InventoryManager.sql (run by Db.Init at start-up).
/// This check gives a clear message if the table is missing instead of a raw SQL error at the sign-in screen.
/// </summary>
public static class AuthSchema
{
    public static void Ensure()
    {
        long n = Db.Scalar<long>("SELECT COUNT(*) FROM sys.tables WHERE name = N'Users'");
        if (n == 0)
            throw new InvalidOperationException("The Users table is missing. Run Database/InventoryManager.sql on your SQL Server.");
    }
}
