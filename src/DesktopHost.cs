using Photino.NET;

static class DesktopHost
{
    public static void Run(WebApplication app, string appUrl)
    {
        try
        {
            if (!ShowGuiWindow(appUrl, app, out var error))
            {
                throw new InvalidOperationException($"Desktop window unavailable: {error}. Use --server for headless operation.");
            }
        }
        finally
        {
            app.StopAsync().GetAwaiter().GetResult();
        }
    }

    static bool ShowGuiWindow(string url, WebApplication app, out string? error)
    {
        error = null;

        if (OperatingSystem.IsLinux()
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            error = "no display detected";
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            try
            {
                var window = CreateGuiWindow(url);
                CloseWithApp(window, app, static () => false);
                window.WaitForClose();
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        // WebView2 requires an STA thread and the main thread's apartment cannot be
        // changed after startup, so run the window on its own STA thread.
        PhotinoWindow? guiWindow = null;
        Exception? failure = null;
        var windowClosed = false;
        using var created = new ManualResetEventSlim();
        using var closed = new ManualResetEventSlim();

        var thread = new Thread(() =>
        {
            try
            {
                guiWindow = CreateGuiWindow(url);
                created.Set();
                guiWindow.WaitForClose();
            }
            catch (Exception exception)
            {
                failure = exception;
                created.Set();
            }
            finally
            {
                Volatile.Write(ref windowClosed, true);
                closed.Set();
            }
        });

        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        created.Wait();

        if (failure is not null || guiWindow is null)
        {
            error = failure?.Message ?? "window creation failed";
            return false;
        }

        CloseWithApp(guiWindow, app, () => Volatile.Read(ref windowClosed));
        closed.Wait();

        if (failure is not null)
        {
            error = failure.Message;
            return false;
        }

        return true;
    }

    static PhotinoWindow CreateGuiWindow(string url)
    {
        // Give the web view its own profile folder instead of Photino's shared default.
        var profileDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ImageAnonymizer");
        Directory.CreateDirectory(profileDirectory);

        var window = new PhotinoWindow { LogVerbosity = 0 }
            .SetTemporaryFilesPath(profileDirectory)
            .SetTitle("ImageAnonymizer")
            .SetUseOsDefaultSize(false)
            .SetSize(1200, 1000)
            .SetMinSize(320, 420)
            .SetResizable(true)
            .Center()
            .SetDevToolsEnabled(false);

        if (OperatingSystem.IsWindows())
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "web", "logo.ico");
            if (File.Exists(iconPath))
            {
                window.SetIconFile(iconPath);
            }
        }

        // Some WebViews clear their browser storage when the last window exits.
        var languagePath = Path.Combine(profileDirectory, "language.txt");
        window.RegisterWebMessageReceivedHandler((_, message) =>
        {
            try
            {
                if (message == "language:get" && File.Exists(languagePath))
                {
                    var saved = File.ReadAllText(languagePath).Trim();
                    if (SupportedLanguages.IsSupported(saved)) window.SendWebMessage("language:" + saved);
                }
                else if (message.StartsWith("language:", StringComparison.Ordinal) && SupportedLanguages.IsSupported(message[9..]))
                {
                    File.WriteAllText(languagePath, message[9..]);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Browser storage remains available if the profile cannot be accessed.
            }
        });
        return window.Load(url);
    }

    static void CloseWithApp(PhotinoWindow window, WebApplication app, Func<bool> isClosed)
    {
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            if (isClosed())
            {
                return;
            }

            try
            {
                window.Close();
            }
            catch
            {
                // The window may already be closed.
            }
        });
    }
}
