using System.Diagnostics;

namespace InventoryManager.Network;

/// <summary>
/// Used where an exception is deliberately NOT propagated (closing a socket that is already closed, a UI event handler that threw,
/// best-effort cleanup). The error is never hidden: it is written to the Debug/Output window so it can still be diagnosed.
/// </summary>
public static class NetDiag
{
    public static void Ignore(Exception ex, [System.Runtime.CompilerServices.CallerMemberName] string where = "")
        => Debug.WriteLine($"[ignored] {where}: {ex.GetType().Name}: {ex.Message}");
}
