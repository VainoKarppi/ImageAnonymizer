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

    [DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll")]
    static extern bool AllocConsole();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
