using System.Security;

namespace CaptionOverlay.App.Infrastructure;

/// <summary>Per-user "Start at login" through a LaunchAgent (~/Library/LaunchAgents), no admin rights needed.</summary>
public static class StartupRegistration
{
    private const string Label = "com.captionoverlay.app";
    public const string AutostartArgument = "--autostart";

    public static string CurrentExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "CaptionOverlay");

    private static string PlistPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", Label + ".plist");

    public static bool IsRegistered => File.Exists(PlistPath);

    /// <summary>True if an entry exists but points at a different app (e.g. the user moved the app).</summary>
    public static bool IsStale => IsRegistered && !File.ReadAllText(PlistPath).Contains(SecurityElement.Escape(CurrentExePath), StringComparison.Ordinal);

    public static void Set(bool enabled)
    {
        if (!enabled)
        {
            if (File.Exists(PlistPath))
            {
                File.Delete(PlistPath);
            }
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
        File.WriteAllText(PlistPath, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key><string>{Label}</string>
              <key>ProgramArguments</key>
              <array>
                <string>{SecurityElement.Escape(CurrentExePath)}</string>
                <string>{AutostartArgument}</string>
              </array>
              <key>RunAtLoad</key><true/>
            </dict>
            </plist>
            """);
    }
}
