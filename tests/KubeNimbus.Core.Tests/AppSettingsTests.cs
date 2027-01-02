using KubeNimbus.Core.Settings;

namespace KubeNimbus.Core.Tests;

/// <summary>
/// <see cref="AppSettings.Normalized"/> is what stands between a hand-editable JSON file
/// and the running app, so what it accepts and what it rejects is a contract rather than
/// an implementation detail.
/// </summary>
public class AppSettingsTests
{
    // ------------------------------------------------------------------------ theme

    [Test]
    [Arguments("light")]
    [Arguments("dark")]
    [Arguments("system")]
    public async Task A_valid_theme_survives(string theme)
    {
        await Assert.That(new AppSettings { Theme = theme }.Normalized().Theme).IsEqualTo(theme);
    }

    /// <summary>
    /// The ThemeVariant spellings, which the command bar's toggle wrote into this file
    /// for a while: it persisted "Dark"/"Light" where everything reading the value
    /// expected "dark"/"light", so the theme was normalized straight back to "system" —
    /// i.e. to following the OS. On a machine whose OS is dark that is a toggle which
    /// enters dark and cannot leave, which is exactly how it was reported. Reading the
    /// casing costs nothing and means those files recover rather than losing the choice.
    /// </summary>
    [Test]
    [Arguments("Dark", "dark")]
    [Arguments("Light", "light")]
    [Arguments("SYSTEM", "system")]
    public async Task A_miscased_theme_is_read_rather_than_discarded(string written, string expected)
    {
        await Assert.That(new AppSettings { Theme = written }.Normalized().Theme).IsEqualTo(expected);
    }

    [Test]
    public async Task A_theme_that_is_not_a_theme_falls_back_to_the_system_one()
    {
        await Assert.That(new AppSettings { Theme = "chartreuse" }.Normalized().Theme).IsEqualTo("system");
    }

    [Test]
    [Arguments("Mac", "mac")]
    [Arguments("WINDOWS", "windows")]
    [Arguments("nonsense", "auto")]
    public async Task The_hotkey_scheme_is_canonicalized_the_same_way(string written, string expected)
    {
        await Assert.That(new AppSettings { HotkeyScheme = written }.Normalized().HotkeyScheme)
            .IsEqualTo(expected);
    }

    // ------------------------------------------------------------------------ fonts

    /// <summary>
    /// "auto" is the default and means the platform's own face (DESIGN.md rule 22), the same
    /// as pgNimbus; kubeNimbus was drawn in Inter until the setting existed, so that default
    /// is a choice this pins rather than an accident it inherits.
    /// </summary>
    [Test]
    public async Task The_interface_font_defaults_to_auto_and_the_code_font_to_the_bundled_one()
    {
        var settings = new AppSettings().Normalized();
        await Assert.That(settings.InterfaceFont).IsEqualTo("auto");
        await Assert.That(settings.CodeFont).IsNull();
    }

    [Test]
    [Arguments("Inter", "inter")]
    [Arguments("SYSTEM", "system")]
    [Arguments("Comic Sans", "auto")]
    public async Task The_interface_font_is_canonicalized_like_the_theme(string written, string expected)
    {
        await Assert.That(new AppSettings { InterfaceFont = written }.Normalized().InterfaceFont).IsEqualTo(expected);
    }

    /// <summary>
    /// A blank name is the bundled face, so the page selects one row for both; a name is kept
    /// even when nothing by that name is installed, because the face falls back to the
    /// bundled one at draw time and the page still shows what was chosen.
    /// </summary>
    [Test]
    [Arguments("", null)]
    [Arguments("   ", null)]
    [Arguments(" Fira Code ", "Fira Code")]
    [Arguments("Not Installed Mono", "Not Installed Mono")]
    public async Task A_blank_code_font_is_the_bundled_one_and_a_name_is_kept(string written, string? expected)
    {
        await Assert.That(new AppSettings { CodeFont = written }.Normalized().CodeFont).IsEqualTo(expected);
    }

    // ------------------------------------------------------------ preferred terminal

    /// <summary>
    /// FEAT-19. Blank is automatic; a value is trimmed and kept; one with a control character
    /// in it, or longer than any path, is not a program anyone typed and is dropped before it
    /// can reach a process start.
    /// </summary>
    [Test]
    [Arguments(null, null)]
    [Arguments("   ", null)]
    [Arguments(" kitty ", "kitty")]
    [Arguments("/opt/term/bin/term", "/opt/term/bin/term")]
    [Arguments("kitty\n--hold", null)]
    [Arguments("ki\u0000tty", null)]
    public async Task The_preferred_terminal_is_trimmed_and_a_control_character_drops_it(string? written, string? expected)
    {
        await Assert.That(new AppSettings { PreferredTerminal = written }.Normalized().PreferredTerminal).IsEqualTo(expected);
    }

    [Test]
    public async Task A_preferred_terminal_longer_than_any_path_is_dropped()
    {
        var settings = new AppSettings { PreferredTerminal = new string('a', AppSettings.MaxPreferredTerminalLength + 1) };
        await Assert.That(settings.Normalized().PreferredTerminal).IsNull();
        await Assert.That(new AppSettings().PreferredTerminal).IsNull();
    }

    // ---------------------------------------------------------------- sidebar width

    [Test]
    public async Task The_sidebar_opens_at_the_default_width()
    {
        await Assert.That(new AppSettings().SidebarWidth).IsEqualTo(AppSettings.DefaultSidebarWidth);
    }

    /// <summary>
    /// A width past either bound leaves either no filter box to type in or no resource
    /// list to read, and there is no visible way back from the second one.
    /// </summary>
    [Test]
    public async Task A_sidebar_width_outside_the_bounds_is_clamped()
    {
        await Assert.That(new AppSettings { SidebarWidth = 10 }.Normalized().SidebarWidth)
            .IsEqualTo(AppSettings.MinSidebarWidth);

        await Assert.That(new AppSettings { SidebarWidth = 9000 }.Normalized().SidebarWidth)
            .IsEqualTo(AppSettings.MaxSidebarWidth);
    }

    /// <summary>
    /// A width of zero is what a JSON file with no such property deserializes to, and
    /// NaN is what a hand-edited one can produce. Neither may become the width.
    /// </summary>
    [Test]
    [Arguments(0d)]
    [Arguments(double.NaN)]
    [Arguments(double.PositiveInfinity)]
    public async Task A_sidebar_width_that_is_not_a_width_does_not_survive(double written)
    {
        var normalized = new AppSettings { SidebarWidth = written }.Normalized().SidebarWidth;

        await Assert.That(normalized).IsGreaterThanOrEqualTo(AppSettings.MinSidebarWidth);
        await Assert.That(normalized).IsLessThanOrEqualTo(AppSettings.MaxSidebarWidth);
    }

    /// <summary>The application page's left column takes the same rules as the sidebar.</summary>
    [Test]
    [Arguments(10d, AppSettings.MinApplicationDetailsWidth)]
    [Arguments(9000d, AppSettings.MaxApplicationDetailsWidth)]
    [Arguments(600d, 600d)]
    [Arguments(double.NaN, AppSettings.DefaultApplicationDetailsWidth)]
    public async Task The_application_details_width_is_kept_within_its_bounds(double written, double expected)
    {
        await Assert.That(new AppSettings { ApplicationDetailsWidth = written }.Normalized().ApplicationDetailsWidth)
            .IsEqualTo(expected);
    }

    // -------------------------------------------------------------- advanced view

    /// <summary>
    /// On by default: it governs which sidebar sections are shown, and a fresh install
    /// should be missing nothing until somebody asks for a shorter list.
    /// </summary>
    [Test]
    public async Task The_advanced_view_is_on_by_default()
    {
        await Assert.That(new AppSettings().IsAdvancedView).IsTrue();
        await Assert.That(new AppSettings().Normalized().IsAdvancedView).IsTrue();
    }

    // ------------------------------------------------------------ open logs maximized

    /// <summary>
    /// Off by default — the split keeps the list in view, and the list is where the pod
    /// was chosen — and it survives the file, including a file written before the
    /// setting existed (which must read as off, not fail).
    /// </summary>
    [Test]
    public async Task Open_logs_maximized_is_off_by_default_and_round_trips()
    {
        await Assert.That(new AppSettings().OpenLogsMaximized).IsFalse();

        var path = Path.Combine(Path.GetTempPath(), "kubenimbus-settings-tests", Guid.NewGuid().ToString("n"), "settings.json");
        var store = new AppSettingsStore(path);
        store.Save(new AppSettings { OpenLogsMaximized = true });
        await Assert.That(store.Load().OpenLogsMaximized).IsTrue();

        await File.WriteAllTextAsync(path, """{ "Theme": "dark" }""");
        await Assert.That(store.Load().OpenLogsMaximized).IsFalse();
        await Assert.That(store.Load().Theme).IsEqualTo("dark");
    }

    /// <summary>
    /// On by default, and a file written before the setting existed reads as on: the update
    /// that introduced it changes how the list opens for everyone, which is the point.
    /// </summary>
    [Test]
    public async Task Open_applications_on_single_click_is_on_by_default_and_round_trips()
    {
        await Assert.That(new AppSettings().OpenApplicationsOnSingleClick).IsTrue();

        var path = Path.Combine(Path.GetTempPath(), "kubenimbus-settings-tests", Guid.NewGuid().ToString("n"), "settings.json");
        var store = new AppSettingsStore(path);
        store.Save(new AppSettings { OpenApplicationsOnSingleClick = false });
        await Assert.That(store.Load().OpenApplicationsOnSingleClick).IsFalse();

        await File.WriteAllTextAsync(path, """{ "Theme": "dark" }""");
        await Assert.That(store.Load().OpenApplicationsOnSingleClick).IsTrue();
    }
}
