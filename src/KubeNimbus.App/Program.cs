using Avalonia;
using KubeNimbus.Core;
using KubeNimbus.Core.Settings;
using Nimbus.Ui.Fonts;

namespace KubeNimbus.App;

internal static class Program
{
    // NativeAOT/trimming note: keep initialization inside BuildAvaloniaApp and
    // avoid any reflection-based startup so the published binary stays AOT-clean.
    [STAThread]
    public static int Main(string[] args)
    {
        // `--smoke-test` is CI's launch check: same startup, same window, but it exits
        // once the window has rendered instead of waiting to be closed. See SmokeTest
        // for why the check lives in the app rather than outside it. A launch without
        // the flag takes exactly the path it always did.
        StartupTrace.Mark("main");
        args = SmokeTest.Consume(args);
        ApplyIsolatedProfile();

        // Owner-only on Linux and macOS, for profiles an older build created under umask 022.
        AppDataDirectory.SecureExisting();

        var code = SmokeTest.IsRequested
            ? SmokeTest.Run(BuildAvaloniaApp(), args)
            : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

        // macOS: returning from Main runs C's exit(), which aborts in libAvaloniaNative's
        // static destructors and turns any exit code into a SIGABRT (134) and a crash report —
        // seen on this path when the platform failed to start ("not able to start the
        // RenderTimer") and the smoke test's 66 came out as 134. A shutdown that went through
        // the lifetime never gets here (Platform.MacShutdown ends it from the Exit event);
        // this is every other way out.
        return Platform.MacShutdown.Return(code);
    }

    /// <summary>
    /// The environment variable that runs the app on an isolated profile.
    /// </summary>
    internal const string ProfileVariable = "KUBENIMBUS_PROFILE_DIR";

    /// <summary>
    /// With <c>KUBENIMBUS_PROFILE_DIR</c> set, the app reads and writes its settings,
    /// workspace, terminal overlays and discovery cache in that directory, and searches <em>only</em> the files named in
    /// <c>$KUBECONFIG</c> — never <c>~/.kube/config</c>. It exists for agents driving a
    /// running build (<c>scripts/qa-app.ps1</c>, the <c>kn-qa</c> agent): without it a
    /// launched Debug build restores the developer's own tabs and lists their real
    /// contexts, and an automated check that presses Delete or Drain would be pressing it
    /// on whatever cluster the developer last had open. Nothing here can widen what the
    /// app reaches; it only narrows it.
    /// </summary>
    private static void ApplyIsolatedProfile()
    {
        var directory = Environment.GetEnvironmentVariable(ProfileVariable);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);

        // Every file under the app-data directories follows, not only the two stores:
        // the terminal overlays and hand-off scripts, and the discovery cache (#289).
        AppDataDirectory.ProfileOverride = directory;
        AppSettingsStore.DirectoryOverride = AppDataDirectory.ProfileOverride;
        WorkspaceStore.DirectoryOverride = AppDataDirectory.ProfileOverride;
        Kubeconfig.EnvironmentSearchOverride =
            (Environment.GetEnvironmentVariable("KUBECONFIG") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .WithNimbusFonts();
#if DEBUG
        // Avalonia's own warnings, in a Debug build only. A shipped build's trace output goes
        // nowhere anyone reads, and the sink still formats every entry: on Linux without a GPU
        // the OpenGL attempt Avalonia gives up on is logged with its exception, and formatting
        // that first stack trace makes NativeAOT sort the names of every method in the app
        // (docs/engineering/startup-performance.md).
        builder = builder.LogToTrace();

        // Not on F12, the library's default: inside the exec terminal that key is the
        // shell's, and developer tools see it first (#369). See Hotkeys.DeveloperTools.
        builder = builder.WithDeveloperTools(options => options.Gesture = Hotkeys.DeveloperTools);
#endif
        return builder;
    }
}
