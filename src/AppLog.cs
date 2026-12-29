using System.Diagnostics;
using System.Text;

static class AppLog
{
    public const long MaxLogFileBytes = 2 * 1024 * 1024;
    const string DefaultLogFileName = "ImageAnonymizer.log";

    static readonly object FileLock = new();
    static readonly UTF8Encoding Utf8 = new(false);
    static string? logFilePath;
    static long logFileSize;
    static bool fileLogging;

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

    public static void EnableFileLog(string? path, string root)
    {
        try
        {
            var fullPath = string.IsNullOrWhiteSpace(path)
                ? Path.Combine(root, DefaultLogFileName)
                : Path.IsPathFullyQualified(path)
                    ? path
                    : Path.Combine(root, path);
            fullPath = Path.GetFullPath(fullPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            lock (FileLock)
            {
                logFilePath = fullPath;
                using (new FileStream(fullPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
                logFileSize = new FileInfo(fullPath).Length;
                if (logFileSize > MaxLogFileBytes) CompactLocked();
                fileLogging = true;
            }

            var writer = new FileTeeWriter();
            Console.SetOut(new TeeTextWriter(Console.Out, writer));
            Console.SetError(new TeeTextWriter(Console.Error, writer));
        }
        catch (Exception)
        {
            fileLogging = false;
            // Logging must never prevent the app from starting.
        }
    }

    static void AppendLogText(string text)
    {
        if (!fileLogging || string.IsNullOrEmpty(text)) return;
        lock (FileLock)
        {
            if (!fileLogging) return;
            try
            {
                var bytes = Utf8.GetByteCount(text);
                if (logFileSize + bytes > MaxLogFileBytes) CompactLocked();
                using var stream = new FileStream(
                    logFilePath!, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                var data = Utf8.GetBytes(text);
                stream.Write(data, 0, data.Length);
                logFileSize += data.Length;
            }
            catch (Exception)
            {
                fileLogging = false;
            }
        }
    }

    static void CompactLocked()
    {
        try
        {
            if (logFilePath is null || !File.Exists(logFilePath))
            {
                logFileSize = 0;
                return;
            }

            using var stream = new FileStream(
                logFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            long keep = MaxLogFileBytes / 2;
            if (stream.Length <= keep)
            {
                logFileSize = stream.Length;
                return;
            }

            stream.Seek(stream.Length - keep, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Utf8, false, 4096, leaveOpen: true);
            reader.ReadLine();
            var tail = reader.ReadToEnd();
            var data = Utf8.GetBytes(tail);
            stream.SetLength(0);
            stream.Seek(0, SeekOrigin.Begin);
            stream.Write(data, 0, data.Length);
            stream.SetLength(data.Length);
            logFileSize = data.Length;
        }
        catch (Exception)
        {
            fileLogging = false;
        }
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

    sealed class FileTeeWriter
    {
        public void WriteLine(string line)
        {
            AppendLogText($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
    }

    sealed class TeeTextWriter : TextWriter
    {
        private readonly TextWriter inner;
        private readonly FileTeeWriter file;
        private readonly object sync = new();
        private readonly StringBuilder pending = new();

        public TeeTextWriter(TextWriter inner, FileTeeWriter file)
        {
            this.inner = inner;
            this.file = file;
        }

        public override Encoding Encoding => inner.Encoding;

        public override void Write(char value)
        {
            inner.Write(value);
            Feed(value.ToString());
        }

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            inner.Write(value);
            Feed(value);
        }

        public override void WriteLine()
        {
            inner.WriteLine();
            Feed(Environment.NewLine);
        }

        public override void WriteLine(string? value)
        {
            inner.WriteLine(value);
            Feed(value ?? "");
            Feed(Environment.NewLine);
        }

        public override void Flush()
        {
            inner.Flush();
            lock (sync)
            {
                if (pending.Length > 0)
                {
                    var line = pending.ToString();
                    pending.Clear();
                    file.WriteLine(line);
                }
            }
        }

        void Feed(string text)
        {
            lock (sync)
            {
                foreach (char value in text)
                {
                    if (value == '\n')
                    {
                        var line = pending.ToString();
                        pending.Clear();
                        file.WriteLine(line);
                    }
                    else if (value != '\r')
                    {
                        pending.Append(value);
                    }
                }
            }
        }
    }
}
