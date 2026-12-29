using System.Diagnostics;

static class AppLog
{
    public static bool Verbose { get; set; }
    public static string? EventLogSource { get; set; }

    public static void Debug(string message)
    {
        if (Verbose)
        {
            Console.WriteLine("[debug] " + message);
        }
    }

    public static void Error(string message)
    {
        Console.Error.WriteLine(message);
        WriteEventLog(message);
    }

    public static void Error(string message, Exception exception)
    {
        var text = Verbose ? $"{message}: {exception}" : $"{message}: {exception.Message}";
        Console.Error.WriteLine(text);
        WriteEventLog(text);
    }

    static void WriteEventLog(string message)
    {
        if (EventLogSource is null || !OperatingSystem.IsWindows()) return;

        try
        {
            EventLog.WriteEntry(EventLogSource, message, EventLogEntryType.Error);
        }
        catch (Exception)
        {
            // The service installer registers the source; ignore logging failures.
        }
    }
}
