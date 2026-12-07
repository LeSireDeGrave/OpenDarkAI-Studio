using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;

namespace Studio;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--qualification-isolated", StringComparer.Ordinal) &&
            Environment.GetEnvironmentVariable("ODAI_STUDIO_QUALIFICATION") is { Length: > 0 } root)
        {
            StudioOptions.Root = Path.GetFullPath(root);
            StudioApp.InjectCrash = args.Contains("--qualification-crash", StringComparer.Ordinal);
        }
        var session = LocalSession.Start();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.IsTerminating && e.ExceptionObject is Exception error) session?.Fatal(error);
        };
        TaskScheduler.UnobservedTaskException += (_, _) => session?.Event("unobserved_task");
        var builder = AppBuilder.Configure<StudioApp>().UsePlatformDetect();
        if (OperatingSystem.IsWindows() && args.Contains("--qualification-dpi96", StringComparer.Ordinal))
            builder.With(new Win32PlatformOptions { DpiAwareness = Win32DpiAwareness.Unaware });
        try
        {
            builder.AfterPlatformServicesSetup(_ => Dispatcher.UIThread.UnhandledException += (_, e) => session?.Fatal(e.Exception));
            builder.StartWithClassicDesktopLifetime(args);
            session?.Close();
        }
        catch (Exception error)
        {
            session?.Fatal(error);
            throw;
        }
    }
}

internal sealed class StudioApp : Application
{
    internal static bool InjectCrash { get; set; }

    public override void Initialize()
    {
        Ui.Load(StudioOptions.Load().Language);
        RequestedThemeVariant = ThemeVariant.Dark;
        NightTheme.Install(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new StudioWindow();
            if (InjectCrash)
                desktop.MainWindow.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    var error = new IOException(@"C:\private-fixture\secret-path.txt",
                        new InvalidOperationException("secret-fixture-message"));
                    error.Data["token"] = "secret-fixture-token";
                    throw error;
                });
        }
        base.OnFrameworkInitializationCompleted();
    }
}
