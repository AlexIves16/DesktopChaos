namespace IconRestore;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Runtime.InteropServices;

/// <summary>
/// Standalone tool to restore desktop icon positions.
/// Reads saved positions from %APPDATA%\DesktopChaos\positions.json
/// and applies them via the Windows Shell ListView.
/// </summary>

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("=== Desktop Icon Restore Tool ===");
        Console.ResetColor();
        Console.WriteLine();

        if (args.Length > 0 && args[0] == "--auto-arrange")
        {
            AutoArrange();
            return;
        }

        // Load saved positions
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopChaos"
        );
        var positionsFile = Path.Combine(appDataPath, "positions.json");

        if (!File.Exists(positionsFile))
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"No saved positions found at: {positionsFile}");
            Console.WriteLine("Run DesktopChaos first to save icon positions.");
            Console.ResetColor();
            Console.WriteLine("\nPress any key to exit...");
            Console.ReadKey();
            return;
        }

        var json = File.ReadAllText(positionsFile);
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        if (dict == null || dict.Count == 0)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("Saved positions file is empty or corrupted.");
            Console.ResetColor();
            return;
        }

        // Parse positions
        var positions = new Dictionary<int, (int X, int Y)>();
        foreach (var (key, val) in dict)
        {
            var parts = val.Split(',');
            if (parts.Length == 2 && int.TryParse(key, out int idx)
                && int.TryParse(parts[0], out int x) && int.TryParse(parts[1], out int y))
            {
                positions[idx] = (x, y);
            }
        }

        Console.WriteLine($"Loaded {positions.Count} saved icon positions.");

        // Find desktop ListView
        IntPtr listview = FindDesktopListView();
        if (listview == IntPtr.Zero)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("ERROR: Could not find desktop ListView!");
            Console.ResetColor();
            Console.WriteLine("\nPress any key to exit...");
            Console.ReadKey();
            return;
        }

        // Get current icon count
        int count = (int)SendMessage(listview, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
        Console.WriteLine($"Desktop has {count} icons.");

        // Open explorer process for shared memory
        GetWindowThreadProcessId(listview, out uint pid);
        IntPtr process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, pid);
        if (process == IntPtr.Zero)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("ERROR: Could not open explorer process!");
            Console.ResetColor();
            return;
        }

        IntPtr sharedMem = VirtualAllocEx(process, IntPtr.Zero, (IntPtr)Marshal.SizeOf<POINT>(),
            MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
        if (sharedMem == IntPtr.Zero)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("ERROR: Could not allocate shared memory!");
            Console.ResetColor();
            CloseHandle(process);
            return;
        }

        // Apply positions
        int restored = 0;
        foreach (var (idx, (x, y)) in positions)
        {
            if (idx >= count) continue;
            IntPtr lParam = (IntPtr)((y & 0xFFFF) << 16 | (x & 0xFFFF));
            SendMessage(listview, LVM_SETITEMPOSITION, (IntPtr)idx, lParam);
            restored++;
        }

        // Cleanup
        VirtualFreeEx(process, sharedMem, IntPtr.Zero, MEM_RELEASE);
        CloseHandle(process);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"Restored {restored} icon positions successfully!");
        Console.ResetColor();
        Console.WriteLine("\nPress any key to exit...");
        Console.ReadKey();
    }

    /// <summary>
    /// Trigger Windows auto-arrange as a fallback restore method.
    /// </summary>
    private static void AutoArrange()
    {
        Console.WriteLine("Triggering Windows auto-arrange...");
        // Refresh the desktop to trigger re-arrangement
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("Desktop refreshed. Icons should auto-arrange.");
        Console.ResetColor();
        Console.WriteLine("\nPress any key to exit...");
        Console.ReadKey();
    }

    // ── P/Invoke ────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, IntPtr dwSize, uint flAllocationType, uint flProtect);

    [DllImport("kernel32.dll")]
    private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, IntPtr dwSize, uint dwFreeType);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    private const uint LVM_GETITEMCOUNT = 0x1004;
    private const uint LVM_SETITEMPOSITION = 0x100F;
    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_VM_WRITE = 0x0020;
    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint MEM_RELEASE = 0x8000;
    private const uint PAGE_READWRITE = 0x04;
    private const uint SMTO_NORMAL = 0x0000;
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    private static IntPtr FindDesktopListView()
    {
        IntPtr progman = FindWindow("Progman", "Program Manager");
        if (progman != IntPtr.Zero)
        {
            IntPtr shellView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (shellView != IntPtr.Zero)
            {
                IntPtr lv = FindWindowEx(shellView, IntPtr.Zero, "SysListView32", null);
                if (lv != IntPtr.Zero) return lv;
            }
        }

        if (progman != IntPtr.Zero)
        {
            SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);
            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, _) =>
            {
                IntPtr shell = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shell != IntPtr.Zero)
                {
                    IntPtr lv = FindWindowEx(shell, IntPtr.Zero, "SysListView32", null);
                    if (lv != IntPtr.Zero) { found = lv; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        return IntPtr.Zero;
    }
}
