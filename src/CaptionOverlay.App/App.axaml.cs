using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CaptionOverlay.App.Infrastructure;
using CaptionOverlay.Core;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

namespace CaptionOverlay.App;

public partial class App : Application
{
    private SingleInstance? _instance;
    private AppController? _controller;
    private SerilogLoggerFactory? _loggers;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override async void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return;
        }

        // System display language until the settings are loaded (AppController applies the saved choice).
        Loc.AddResources(Localization.UiStrings.ResourceManager);
        Loc.SetLanguage(Loc.SystemLanguage);

        _instance = SingleInstance.TryAcquire(() => Dispatcher.UIThread.Post(() => _controller?.ShowSettings()));
        if (_instance is null)
        {
            desktop.Shutdown(0); // the running instance shows its settings window
            return;
        }

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.FromLogContext()
            .WriteTo.File(
                System.IO.Path.Combine(AppPaths.LogsDir, "captionoverlay-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                formatProvider: CultureInfo.InvariantCulture,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
        _loggers = new SerilogLoggerFactory(Log.Logger);
        var logger = _loggers.CreateLogger<App>();
        logger.LogInformation("CaptionOverlay {Version} starting from {Path}", UpdateChecker.CurrentVersionText, AppContext.BaseDirectory);

        AppDomain.CurrentDomain.UnhandledException += (_, args) => logger.LogCritical(args.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            logger.LogError(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
        desktop.ShutdownRequested += (_, _) => _controller?.SaveNow();
        desktop.Exit += (_, _) =>
        {
            _controller?.SaveNow();
            Log.Information("CaptionOverlay exiting");
            _instance?.Dispose();
            _loggers?.Dispose();
            Log.CloseAndFlush();
        };

        try
        {
            _controller = new AppController(_loggers);
            SetUpMacIntegration();
            await _controller.InitializeAsync(autostart: desktop.Args?.Contains(StartupRegistration.AutostartArgument) == true);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Startup failed");
            Console.Error.WriteLine(Loc.Format("App_StartupFailed", ex.Message));
            desktop.Shutdown(1);
        }
    }

    /// <summary>Dock click and the app menu, so the app stays reachable if the menu bar icon is hidden (e.g. behind the notch).</summary>
    private void SetUpMacIntegration()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
        {
            activatable.Activated += (_, e) =>
            {
                if (e.Kind == ActivationKind.Reopen)
                {
                    Dispatcher.UIThread.Post(() => _controller?.ShowSettings());
                }
            };
        }

        var settings = new NativeMenuItem(Loc.Get("Tray_Settings")) { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) };
        settings.Click += (_, _) => _controller?.ShowSettings();
        var toggle = new NativeMenuItem(Loc.Get("Tray_StartListening"));
        toggle.Click += async (_, _) =>
        {
            if (_controller is { } c)
            {
                await c.ToggleListeningAsync();
            }
        };
        var root = new NativeMenuItem("CaptionOverlay") { Menu = new NativeMenu { settings, toggle } };
        NativeMenu.SetMenu(this, new NativeMenu { root });
    }
}
