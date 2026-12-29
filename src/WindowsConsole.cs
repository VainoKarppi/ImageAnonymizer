using System.Runtime.InteropServices;

static class WindowsConsole
{
    const uint ParentProcess = 0xffffffff;
    const int StandardInput = -10;

    public static void Connect()
    {
        // WinExe can inherit handle values without being attached to the terminal.
        // Attach before System.Console caches its streams. Windows preserves explicit
        // standard-handle redirection when the parent supplies STARTF_USESTDHANDLES.
        if (AttachConsole(ParentProcess)) return;

        var input = GetStdHandle(StandardInput);
        if ((input == IntPtr.Zero || input == new IntPtr(-1)) && Environment.UserInteractive)
        {
            AllocConsole();
        }
    }

    public static void ShowStartupError(string message) =>
        MessageBoxW(IntPtr.Zero, message, "ImageAnonymizer", 0x10);

    public static bool HideOwnedConsoleWindow()
    {
        var window = GetConsoleWindow();
        if (window == IntPtr.Zero) return false;

        var processes = new uint[2];
        // Hide the console only when it belongs to this process alone (double-click
        // launch); leave a terminal window that the user opened visible.
        if (GetConsoleProcessList(processes, (uint)processes.Length) != 1) return false;

        ShowWindow(window, 0);
        return true;
    }

    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll")]
    static extern bool AllocConsole();

    [DllImport("kernel32.dll")]
    static extern IntPtr GetConsoleWindow();

    [DllImport("kernel32.dll")]
    static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
