using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BetaLauncher;

public partial class MainWindow : Window
{
    private static readonly string CurrentLauncherVersion = 
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    private const string LauncherVersionUrl = "https://raw.githubusercontent.com/Jannik2401/RFG-Launcher/main/version.json";
    private const string GitHubOwner = "Jannik2401";
    private const string GitHubRepo = "RFG-Launcher";
    private const string GameExeName = "kirmes.exe";
    private const string AccountServerUrl = "http://node1.waifly.com:25433";
    private const string GameLaunchToken = "--token=RFG_SECURE_LAUNCH_98765";
    private const string PresentMonVersion = "2.6.0";
    private const string PresentMonSha256 = "b2a706bc6ad475749e3b7e3409263aa1e6906d45bdcf993f6dbc0f660188f1af";
    private FpsOverlayWindow? _fpsOverlay;

    private static readonly string[] ProtectedAdminUsernames = { "admin" };

    private const string DiscordUrl = "https://discord.gg/qaxg7UdafU";
    private const string TwitchUrl = "https://www.twitch.tv/realistic_funfair_games";
    private const string InstagramUrl = "https://www.instagram.com/realistic_funfair_games/";
    private const string TikTokUrl = "https://www.tiktok.com/@realisticfunfairgames";

    private readonly string GameDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RealisticFunfairGames",
        "Game"
    );
    private readonly string PublicGameDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RealisticFunfairGames",
        "PublicGame"
    );

    private string VersionFile => Path.Combine(GameDirectory, "version.txt");
    private string DigestFile => Path.Combine(GameDirectory, "game.digest");
    private string PublicVersionFile => Path.Combine(PublicGameDirectory, "version.txt");
    private string StartupPageFile => Path.Combine(LauncherDataDirectory, "startup-page.txt");
    private string SessionFile => Path.Combine(GameDirectory, "session.json");
    private const string GameIdentityFile = "rfg_identity.json";

    private readonly HttpClient Http = new();
    private DispatcherTimer? PerformanceTimer;
    private DispatcherTimer? StatusCheckTimer;
    private DispatcherTimer? PublicAccessTimer;
    private Task<bool>? _publicAccessRefreshTask;
    private bool _isTogglingPublicAccess;

    private string? LoggedInUsername;
    private string? LoggedInPassword;
    private string? LoggedInRole;
    private string? LoggedInDisplayName;
    private bool HasBetaAccess;
    private bool _publicAccessPolicyKnown;
    private bool _publicAccessLocked;
    private bool _publicBetaAccessLocked;
    private bool _publicReleaseAvailable;
    private string _publicReleaseStatus = "PRÜFE...";
    private string _publicReleaseMessage = "Das öffentliche Spiel kann jeder herunterladen und spielen.";

    private bool _isPasswordVisible;
    private string _rawPassword = string.Empty;

    private bool _inlinePasswordVisible;
    private string _inlineRawPassword = string.Empty;
    private bool _isLoadingStartupPagePreference;
    private bool _startOnBetaPage;

    public MainWindow()
    {
        InitializeComponent();

        Http.DefaultRequestHeaders.UserAgent.ParseAdd("RFG-BetaLauncher/1.0");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        Http.Timeout = TimeSpan.FromMinutes(30);

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
        StateChanged += (_, _) => UpdateCaptionButtons();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(GameDirectory);
            Directory.CreateDirectory(PublicGameDirectory);

            LoadStartupPagePreference();
            ShowPage(HomePage);
            UpdateHomeInformation();
            StartPerformanceMonitor();

            LauncherVersionText.Text = $"Version: {CurrentLauncherVersion}";
            GameFolderText.Text = LauncherDataDirectory;
            UpdateCaptionButtons();
            StartPublicAccessMonitor();

            await SilentCheckLauncherUpdateAsync();
            await TryAutoLoginAsync();
            if (HasBetaAccess) await CheckForUpdatesAsync();
            await CheckPublicGameAsync();
            UpdateAccountUIVisibility();
            ShowConfiguredStartupPage();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Launcher-Fehler: " + ex.Message;
        }
        finally
        {
            // Everything is loaded - fly the interface in.
            PlayIntroAnimation();
        }
    }

    /// <summary>
    /// Entrance choreography. The backdrop already faded in via the
    /// Window.Loaded trigger; this runs once the async startup work
    /// (version check, game check, auto-login) has finished, so the logo
    /// drops in only when there is something meaningful to show.
    /// </summary>
    private void PlayIntroAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        // FillBehavior.HoldEnd is required: the XAML starts these elements at
        // Opacity="0", so letting the animation "stop" would hide them again.
        void FadeIn(UIElement el, double delay, double duration)
        {
            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromSeconds(duration),
                BeginTime = TimeSpan.FromSeconds(delay),
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd,
            });
        }

        void Slide(TranslateTransform t, DependencyProperty prop, double from, double delay, double duration)
        {
            t.BeginAnimation(prop, new DoubleAnimation
            {
                From = from,
                To = 0,
                Duration = TimeSpan.FromSeconds(duration),
                BeginTime = TimeSpan.FromSeconds(delay),
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd,
            });
        }

        // title bar drops in
        var titleSlide = new TranslateTransform();
        TitleBarRoot.RenderTransform = titleSlide;
        FadeIn(TitleBarRoot, 0.00, 0.45);
        Slide(titleSlide, TranslateTransform.YProperty, -10, 0.00, 0.45);

        // sidebar from the left
        var sideSlide = new TranslateTransform();
        SidebarRoot.RenderTransform = sideSlide;
        FadeIn(SidebarRoot, 0.08, 0.50);
        Slide(sideSlide, TranslateTransform.XProperty, -24, 0.08, 0.50);

        // the logo: falls in while scaling up
        FadeIn(HeroLogoImage, 0.16, 0.80);
        Slide(HeroLogoSlide, TranslateTransform.YProperty, 46, 0.16, 0.80);
        HeroLogoScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation
        {
            From = 0.86,
            To = 1,
            Duration = TimeSpan.FromSeconds(0.80),
            BeginTime = TimeSpan.FromSeconds(0.16),
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd,
        });
        HeroLogoScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation
        {
            From = 0.86,
            To = 1,
            Duration = TimeSpan.FromSeconds(0.80),
            BeginTime = TimeSpan.FromSeconds(0.16),
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd,
        });

        // then copy and tiles, staggered
        FadeIn(HeroTitleText, 0.42, 0.45);
        FadeIn(HeroSubtitleText, 0.50, 0.45);
        FadeIn(StatTileVersion, 0.58, 0.45);
        FadeIn(StatTileStatus, 0.66, 0.45);
        FadeIn(StatTilePublic, 0.74, 0.45);
        FadeIn(PublicDownloadButton, 0.82, 0.45);
        FadeIn(PublicStartButton, 0.86, 0.50);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        PerformanceTimer?.Stop();
        StatusCheckTimer?.Stop();
        PublicAccessTimer?.Stop();
        _fpsOverlay?.Close();
        Http.Dispose();
    }

    private void StartPublicAccessMonitor()
    {
        PublicAccessTimer?.Stop();
        PublicAccessTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        PublicAccessTimer.Tick += async (_, _) => await RefreshPublicAccessPolicyAsync();
        PublicAccessTimer.Start();
        _ = RefreshPublicAccessPolicyAsync();
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Link konnte nicht geöffnet werden:\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DiscordButton_Click(object sender, RoutedEventArgs e) => OpenUrl(DiscordUrl);
    private void TwitchButton_Click(object sender, RoutedEventArgs e) => OpenUrl(TwitchUrl);
    private void InstagramButton_Click(object sender, RoutedEventArgs e) => OpenUrl(InstagramUrl);
    private void TikTokButton_Click(object sender, RoutedEventArgs e) => OpenUrl(TikTokUrl);

    private void UpdateAccountUIVisibility()
    {
        bool isLoggedIn = !string.IsNullOrEmpty(LoggedInUsername);

        AccountMenuButton.Visibility = isLoggedIn ? Visibility.Collapsed : Visibility.Visible;
        UserProfileCornerBox.Visibility = isLoggedIn ? Visibility.Visible : Visibility.Collapsed;

        if (isLoggedIn)
        {
            string display = string.IsNullOrWhiteSpace(LoggedInDisplayName) ? LoggedInUsername! : LoggedInDisplayName!;

            CornerUsernameText.Text = display;
            CornerRoleText.Text = $"Rolle: {LoggedInRole?.ToUpper()}";

            string initial = string.IsNullOrEmpty(display) ? "?" : display[..1].ToUpperInvariant();
            CornerAvatarText.Text = initial;
            CornerAvatarBox.Background = (Brush)FindResource(LoggedInRole == "admin" ? "AdminGradient" : "AccentGradient");

            AccountLoginPanel.Visibility = Visibility.Collapsed;
            AccountProfilePanel.Visibility = Visibility.Visible;
            ProfileUsernameDisplay.Text = display;
            ProfileLoginNameText.Text = "@" + LoggedInUsername;
        }
        else
        {
            AccountLoginPanel.Visibility = Visibility.Visible;
            AccountProfilePanel.Visibility = Visibility.Collapsed;
        }
    }

    private string CurrentDisplayName =>
        string.IsNullOrWhiteSpace(LoggedInDisplayName) ? LoggedInUsername ?? string.Empty : LoggedInDisplayName!;

    private void PrefillDisplayNameBox()
    {
        if (!NewDisplayNameTextBox.IsKeyboardFocusWithin) NewDisplayNameTextBox.Text = CurrentDisplayName;
    }

    /// <summary>
    /// Uebergibt dem Spiel, wer der Spieler ist. Das Spiel kennt sonst nur den
    /// lokalen PlayerPrefs-Namen und kann Reports keinem Account zuordnen.
    /// </summary>
    private void WriteGameIdentity(string? gameDirectory = null)
    {
        if (string.IsNullOrEmpty(LoggedInUsername)) return;

        try
        {
            gameDirectory ??= GameDirectory;
            Directory.CreateDirectory(gameDirectory);
            string targetDir = FindGameExe(gameDirectory) is { } exe ? Path.GetDirectoryName(exe) ?? gameDirectory : gameDirectory;
            string path = Path.Combine(targetDir, GameIdentityFile);

            var identity = new GameIdentity
            {
                Username = LoggedInUsername,
                DisplayName = CurrentDisplayName,
                Role = LoggedInRole ?? "user",
                ServerUrl = AccountServerUrl,
                IssuedAt = DateTime.UtcNow.ToString("O")
            };

            File.WriteAllText(path, JsonSerializer.Serialize(identity, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* das Spiel laeuft auch ohne Identitaet, nur ohne gemeldeten Namen */ }
    }

    private void DeleteGameIdentity()
    {
        try
        {
            foreach (string root in new[] { GameDirectory, PublicGameDirectory })
            {
                foreach (string dir in new[] { root }.Concat(
                    FindGameExe(root) is { } exe && Path.GetDirectoryName(exe) is { } d ? new[] { d } : Array.Empty<string>()))
                {
                    string path = Path.Combine(dir, GameIdentityFile);
                    if (File.Exists(path)) File.Delete(path);
                }
            }
        }
        catch { }
    }

    private void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(SessionFile)) File.Delete(SessionFile);
        }
        catch { }

        DeleteGameIdentity();

        LoggedInUsername = null;
        LoggedInPassword = null;
        LoggedInRole = null;
        LoggedInDisplayName = null;
        HasBetaAccess = false;

        NavAdminButton.Visibility = Visibility.Collapsed;

        UpdateHomeInformation();
        UpdateAccountUIVisibility();
        ShowPage(HomePage);
    }

    private void AccountPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_isPasswordVisible) _rawPassword = AccountPasswordBox.Password;
    }

    private void AccountPasswordVisibleTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isPasswordVisible) _rawPassword = AccountPasswordVisibleTextBox.Text;
    }

    private void TogglePasswordVisibility_Click(object sender, RoutedEventArgs e)
    {
        _isPasswordVisible = !_isPasswordVisible;

        if (_isPasswordVisible)
        {
            AccountPasswordVisibleTextBox.Text = _rawPassword;
            AccountPasswordBox.Visibility = Visibility.Collapsed;
            AccountPasswordVisibleTextBox.Visibility = Visibility.Visible;
            TogglePasswordBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#38BDF8")!;
        }
        else
        {
            AccountPasswordBox.Password = _rawPassword;
            AccountPasswordVisibleTextBox.Visibility = Visibility.Collapsed;
            AccountPasswordBox.Visibility = Visibility.Visible;
            TogglePasswordBtn.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#A2B0C6")!;
        }
    }

    private void UserProfileCornerBox_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (string.IsNullOrEmpty(LoggedInUsername)) return;

        InlineTxtLoginUsername.Text = LoggedInUsername;
        InlineTxtDisplayName.Text = string.IsNullOrEmpty(CurrentDisplayName) ? LoggedInUsername : CurrentDisplayName;
        _inlineRawPassword = LoggedInPassword ?? string.Empty;
        InlinePwdBox.Password = _inlineRawPassword;
        _inlinePasswordVisible = false;
        InlinePwdBox.Visibility = Visibility.Visible;
        InlineTxtVisiblePassword.Visibility = Visibility.Collapsed;
        InlineBtnTogglePwd.Content = "Show";

        AccountSettingsPanel.Visibility = Visibility.Visible;
    }

    private void InlinePwdBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_inlinePasswordVisible) _inlineRawPassword = InlinePwdBox.Password;
    }

    private void InlineTxtVisiblePassword_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_inlinePasswordVisible) _inlineRawPassword = InlineTxtVisiblePassword.Text;
    }

    private void InlineBtnTogglePwd_Click(object sender, RoutedEventArgs e)
    {
        _inlinePasswordVisible = !_inlinePasswordVisible;
        if (_inlinePasswordVisible)
        {
            InlineTxtVisiblePassword.Text = _inlineRawPassword;
            InlinePwdBox.Visibility = Visibility.Collapsed;
            InlineTxtVisiblePassword.Visibility = Visibility.Visible;
            InlineBtnTogglePwd.Content = "Hide";
        }
        else
        {
            InlinePwdBox.Password = _inlineRawPassword;
            InlineTxtVisiblePassword.Visibility = Visibility.Collapsed;
            InlinePwdBox.Visibility = Visibility.Visible;
            InlineBtnTogglePwd.Content = "Show";
        }
    }

    private void InlineSaveButton_Click(object sender, RoutedEventArgs e)
    {
        string newName = InlineTxtDisplayName.Text.Trim();
        if (!string.IsNullOrEmpty(newName))
        {
            NewDisplayNameTextBox.Text = newName;
            SaveDisplayNameButton_Click(sender, e);
        }
        AccountSettingsPanel.Visibility = Visibility.Collapsed;
    }

    private void InlineCancelButton_Click(object sender, RoutedEventArgs e)
    {
        AccountSettingsPanel.Visibility = Visibility.Collapsed;
    }

    private void SetUpdateStatus(string text, string hexColor)
    {
        LauncherUpdateStatusText.Text = text;
        LauncherUpdateStatusText.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom(hexColor)!;
    }

    /// <summary>
    /// Loads version.json. Returns null when the check could not be completed
    /// at all - callers must NOT report "up to date" in that case, because a
    /// failed request says nothing about whether an update exists.
    /// </summary>
    private async Task<LauncherVersionInfo?> FetchLauncherVersionAsync()
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using HttpClient client = new();
                client.DefaultRequestHeaders.UserAgent.ParseAdd("RFG-BetaLauncher-Updater");
                client.Timeout = TimeSpan.FromSeconds(15);

                var info = await client.GetFromJsonAsync<LauncherVersionInfo>(LauncherVersionUrl);
                if (info != null && !string.IsNullOrWhiteSpace(info.Version))
                    return info;

                return null;
            }
            catch when (attempt < 2)
            {
                await Task.Delay(800);
            }
            catch (Exception ex)
            {
                LastUpdateCheckError = ex.Message;
                return null;
            }
        }

        return null;
    }

    private string? LastUpdateCheckError;

    private async Task SilentCheckLauncherUpdateAsync()
    {
        var info = await FetchLauncherVersionAsync();
        if (info == null)
        {
            SetUpdateStatus("Update-Status unbekannt.", "#6E7E97");
            return;
        }

        Version onlineVersion = ParseVersion(info.Version);
        Version installedVersion = ParseVersion(CurrentLauncherVersion);

        if (onlineVersion > installedVersion)
        {
            SetUpdateStatus($"Neues Update: v{onlineVersion}", "#38BDF8");
        }
        else
        {
            SetUpdateStatus($"Aktuell (v{installedVersion})", "#34D399");
        }
    }

    private async void CheckLauncherUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        CheckLauncherUpdateButton.IsEnabled = false;
        try
        {
            SetUpdateStatus("Suche nach Updates...", "#A2B0C6");

            var info = await FetchLauncherVersionAsync();
            if (info == null)
            {
                SetUpdateStatus("Update-Status unbekannt.", "#6E7E97");
                MessageBox.Show(
                    "Der Update-Status konnte nicht abgerufen werden.\n\n" +
                    "Installierte Version: v" + ParseVersion(CurrentLauncherVersion) + "\n" +
                    (string.IsNullOrWhiteSpace(LastUpdateCheckError) ? "" : "Fehler: " + LastUpdateCheckError + "\n") +
                    "\nBitte Internetverbindung prüfen und erneut versuchen.",
                    "Update-Prüfung fehlgeschlagen", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Version onlineVersion = ParseVersion(info.Version);
            Version installedVersion = ParseVersion(CurrentLauncherVersion);

            if (onlineVersion > installedVersion)
            {
                SetUpdateStatus($"Update gefunden: v{onlineVersion}", "#38BDF8");
                StartAutoUpdater(info.DownloadUrl);
            }
            else
            {
                SetUpdateStatus($"Aktuell (v{installedVersion})", "#34D399");
                MessageBox.Show(
                    "Du nutzt bereits die neueste Version.\n\n" +
                    "Installiert: v" + installedVersion + "\n" +
                    "Server:     v" + onlineVersion,
                    "Aktuell", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            SetUpdateStatus("Update-Status unbekannt.", "#6E7E97");
            MessageBox.Show("Fehler bei der Update-Prüfung: " + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            CheckLauncherUpdateButton.IsEnabled = true;
        }
    }

    private void StartAutoUpdater(string? downloadUrl)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(downloadUrl)) return;
            string currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? Path.Combine(AppContext.BaseDirectory, "BetaLauncher.exe");
            UpdateWindow updateWindow = new UpdateWindow(downloadUrl, currentExe);
            updateWindow.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Fehler beim Starten des Updaters: " + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowPage(UIElement page)
    {
        HomePage.Visibility = Visibility.Collapsed;
        UpdatesPage.Visibility = Visibility.Collapsed;
        AccountPage.Visibility = Visibility.Collapsed;
        ChangePasswordPage.Visibility = Visibility.Collapsed;
        AdminPage.Visibility = Visibility.Collapsed;
        PerformancePage.Visibility = Visibility.Collapsed;
        CreditsPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;

        page.Visibility = Visibility.Visible;
        AnimatePageIn(page);
        SyncActiveNav(page);
    }

    /// <summary>Short cross-fade for every page change.</summary>
    private void AnimatePageIn(UIElement page)
    {
        if (page is not FrameworkElement element) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform();
        element.RenderTransform = slide;

        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromSeconds(0.18),
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd,
        });

        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
        {
            From = 10,
            To = 0,
            Duration = TimeSpan.FromSeconds(0.18),
            EasingFunction = ease,
            FillBehavior = FillBehavior.HoldEnd,
        });
    }

    /// <summary>Highlights the sidebar entry that belongs to the visible page.</summary>
    private void SyncActiveNav(UIElement page)
    {
        var entries = new (UIElement Page, Button Button, FrameworkElement Indicator)[]
        {
            (HomePage, NavHomeButton, NavHomeIndicator),
            (UpdatesPage, NavUpdatesButton, NavUpdatesIndicator),
            (AccountPage, NavAccountButton, NavAccountIndicator),
            (ChangePasswordPage, NavAccountButton, NavAccountIndicator),
            (AdminPage, NavAdminButton, NavAdminIndicator),
            (PerformancePage, NavPerformanceButton, NavPerformanceIndicator),
            (CreditsPage, NavCreditsButton, NavCreditsIndicator),
            (SettingsPage, NavSettingsButton, NavSettingsIndicator),
        };

        foreach (var (entryPage, button, indicator) in entries)
        {
            bool isActive = ReferenceEquals(entryPage, page);
            indicator.Opacity = isActive ? 1d : 0d;
            button.Background = isActive ? (Brush)FindResource("NavActiveBg") : Brushes.Transparent;
            button.Foreground = isActive ? (Brush)FindResource("TextPrimary") : (Brush)FindResource("TextSecondary");
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void UpdateCaptionButtons()
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = isMaximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = isMaximized ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HomeButton_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(HomePage);
        _ = RefreshPublicAccessPolicyAsync();
    }
    private void UpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (!CanAccessBeta)
        {
            ShowPage(AccountPage);
            return;
        }
        ShowPage(UpdatesPage);
        _ = CheckForUpdatesAsync();
    }
    private void AccountButton_Click(object sender, RoutedEventArgs e) => ShowPage(AccountPage);
    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowPage(SettingsPage);

    private void LoadStartupPagePreference()
    {
        _isLoadingStartupPagePreference = true;
        try
        {
            _startOnBetaPage = File.Exists(StartupPageFile)
                && string.Equals(File.ReadAllText(StartupPageFile).Trim(), "beta", StringComparison.OrdinalIgnoreCase);
            StartupPageComboBox.SelectedIndex = _startOnBetaPage ? 1 : 0;
            StartupPageStatusText.Text = _startOnBetaPage
                ? "Die Beta-Seite wird beim Start geöffnet, wenn dein Account Beta-Zugriff hat."
                : "Die Home-Seite wird beim Start geöffnet.";
        }
        catch
        {
            _startOnBetaPage = false;
            StartupPageComboBox.SelectedIndex = 0;
            StartupPageStatusText.Text = "Die Home-Seite wird beim Start geöffnet.";
        }
        finally
        {
            _isLoadingStartupPagePreference = false;
        }
    }

    private void StartupPageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingStartupPagePreference || StartupPageComboBox.SelectedIndex < 0) return;

        _startOnBetaPage = StartupPageComboBox.SelectedIndex == 1;
        try
        {
            Directory.CreateDirectory(LauncherDataDirectory);
            File.WriteAllText(StartupPageFile, _startOnBetaPage ? "beta" : "home");
            StartupPageStatusText.Text = _startOnBetaPage
                ? "Gespeichert. Beta wird beim Start mit Beta-Zugriff geöffnet."
                : "Gespeichert. Home wird beim Start geöffnet.";
        }
        catch (Exception ex)
        {
            StartupPageStatusText.Text = "Einstellung konnte nicht gespeichert werden: " + ex.Message;
        }
    }

    private void ShowConfiguredStartupPage()
    {
        if (_startOnBetaPage && CanAccessBeta)
            ShowPage(UpdatesPage);
        else
            ShowPage(HomePage);
    }

    private void AdminButton_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(AdminPage);
        _ = LoadAdminUserListAsync();
        _ = LoadPublicAccessStateAsync();
    }
    private void PerformanceButton_Click(object sender, RoutedEventArgs e) => ShowPage(PerformancePage);
    private void CreditsButton_Click(object sender, RoutedEventArgs e) => ShowPage(CreditsPage);
    private void ExitButton_Click(object sender, RoutedEventArgs e) => Close();
    private void GoToChangePassword_Click(object sender, RoutedEventArgs e) => ShowPage(ChangePasswordPage);

    private string LauncherDataDirectory => Path.GetDirectoryName(GameDirectory) ?? GameDirectory;

    private void OpenGameFolderButton_Click(object sender, RoutedEventArgs e) => OpenFolder(LauncherDataDirectory);

    private void OpenLogFolderButton_Click(object sender, RoutedEventArgs e) => OpenFolder(LauncherDataDirectory);

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("Ordner konnte nicht geöffnet werden:\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateHomeInformation()
    {
        string localVersion = File.Exists(PublicVersionFile) ? File.ReadAllText(PublicVersionFile).Trim() : string.Empty;
        HomeVersionText.Text = string.IsNullOrWhiteSpace(localVersion) ? "Keine Version installiert" : "Version " + localVersion;

        if (IsPublicGameInstalled())
        {
            HomeStatusText.Text = "INSTALLIERT";
            HomeStatusText.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#34D399")!;
        }
        else
        {
            HomeStatusText.Text = "NICHT INSTALLIERT";
            HomeStatusText.Foreground = (SolidColorBrush)new BrushConverter().ConvertFrom("#FB7185")!;
        }

        bool hasAccount = !string.IsNullOrWhiteSpace(LoggedInUsername);
        bool isAdmin = string.Equals(LoggedInRole, "admin", StringComparison.OrdinalIgnoreCase);
        bool publicGameAllowed = _publicAccessPolicyKnown
            && (!_publicAccessLocked || hasAccount)
            && (!_publicBetaAccessLocked || (hasAccount && (!HasBetaAccess || isAdmin)));
        PublicStartButton.IsEnabled = IsPublicGameInstalled() && publicGameAllowed;
        PublicDownloadButton.IsEnabled = _publicReleaseAvailable && publicGameAllowed;
        if (!_publicAccessPolicyKnown)
        {
            PublicReleaseStatusText.Text = "SERVER OFFLINE";
            PublicGameMessageText.Text = "Der Zugriffsstatus konnte nicht geladen werden. Bitte Serververbindung prüfen.";
        }
        else if ((_publicAccessLocked || _publicBetaAccessLocked) && !hasAccount)
        {
            PublicReleaseStatusText.Text = "KONTO ERFORDERLICH";
            PublicGameMessageText.Text = _publicBetaAccessLocked
                ? "Beta-Sperre aktiv: Bitte anmelden. Beta-Tester sind gesperrt; Admins behalten Zugriff."
                : "Der Zugang für Gäste ist gesperrt. Bitte anmelden, um öffentliche Versionen zu nutzen.";
        }
        else if (_publicBetaAccessLocked && HasBetaAccess && !isAdmin)
        {
            PublicReleaseStatusText.Text = "BETA-TESTER GESPERRT";
            PublicGameMessageText.Text = "Beta-Tester dürfen das öffentliche Game derzeit nicht nutzen."
                + (_publicAccessLocked ? " Der Gästezugang ist ebenfalls gesperrt." : string.Empty);
        }
        else if (_publicAccessLocked)
        {
            PublicReleaseStatusText.Text = isAdmin ? "ADMIN-ZUGRIFF" : "ACCOUNT ERKANNT";
            PublicGameMessageText.Text = isAdmin
                ? "Gäste sind gesperrt; Admins behalten Zugriff auf das öffentliche Game."
                : "Der Zugang für Gäste ist gesperrt. Dein Account kann das öffentliche Game nutzen.";
        }
        else if (_publicBetaAccessLocked)
        {
            PublicReleaseStatusText.Text = isAdmin ? "ADMIN-ZUGRIFF" : "ACCOUNT ERKANNT";
            PublicGameMessageText.Text = isAdmin
                ? "Beta-Tester sind gesperrt; Admins behalten Zugriff auf das öffentliche Game."
                : "Beta-Tester sind gesperrt. Dein Account kann das öffentliche Game nutzen.";
        }
        else
        {
            PublicReleaseStatusText.Text = _publicReleaseStatus;
            PublicGameMessageText.Text = _publicReleaseMessage;
        }
        BetaStartButton.IsEnabled = IsGameInstalled() && CanAccessBeta;
        UpdateBetaNavigationVisibility();
    }

    private bool CanAccessBeta => !string.IsNullOrWhiteSpace(LoggedInUsername) && HasBetaAccess;

    private void UpdateBetaNavigationVisibility()
    {
        NavUpdatesButton.Visibility = CanAccessBeta ? Visibility.Visible : Visibility.Collapsed;
        if (!CanAccessBeta && UpdatesPage.Visibility == Visibility.Visible) ShowPage(HomePage);
    }

    private void StartStatusCheck()
    {
        StatusCheckTimer?.Stop();
        StatusCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        StatusCheckTimer.Tick += async (s, e) =>
        {
            if (string.IsNullOrEmpty(LoggedInUsername)) return;

            try
            {
                using HttpClient client = new();
                var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/user-status", new { username = LoggedInUsername });
                var result = await response.Content.ReadFromJsonAsync<AccountResponse>();

                if (result != null && result.Success)
                {
                    bool statusChanged = HasBetaAccess != result.HasBetaAccess || LoggedInRole != result.Role || result.IsLocked;

                    HasBetaAccess = result.HasBetaAccess;
                    LoggedInRole = result.Role ?? "user";
                    if (!string.IsNullOrWhiteSpace(result.DisplayName)) LoggedInDisplayName = result.DisplayName;

                    // Wenn der Account gesperrt wurde oder der Beta-Zugriff entzogen wurde -> Nur das Spiel schließen (KEIN Logout!)
                    if (result.IsLocked || !HasBetaAccess)
                    {
                        TerminateBetaGame();
                    }

                    if (statusChanged)
                    {
                        NavAdminButton.Visibility = LoggedInRole == "admin" ? Visibility.Visible : Visibility.Collapsed;
                        UpdateHomeInformation();
                        UpdateAccountUIVisibility();
                    }
                }
                else if (result != null)
                {
                    HasBetaAccess = false;
                    TerminateBetaGame();
                    UpdateHomeInformation();
                    UpdateAccountUIVisibility();
                }
            }
            catch { }
        };
        StatusCheckTimer.Start();
    }

    private async Task<bool> ValidateBetaAccessAsync()
    {
        if (!CanAccessBeta) return false;

        using HttpClient client = new();
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            $"{AccountServerUrl}/api/user-status", new { username = LoggedInUsername });
        response.EnsureSuccessStatusCode();
        AccountResponse? result = await response.Content.ReadFromJsonAsync<AccountResponse>();

        if (result == null || !result.Success || result.IsLocked || !result.HasBetaAccess)
        {
            HasBetaAccess = false;
            TerminateBetaGame();
            UpdateHomeInformation();
            UpdateAccountUIVisibility();
            return false;
        }

        HasBetaAccess = true;
        LoggedInRole = result.Role ?? LoggedInRole;
        if (!string.IsNullOrWhiteSpace(result.DisplayName)) LoggedInDisplayName = result.DisplayName;
        UpdateHomeInformation();
        return true;
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!CanAccessBeta)
            {
                MessageBox.Show("Für die Beta benötigst du einen Account mit Beta-Zugriff.", "Beta-Zugriff erforderlich", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowPage(AccountPage);
                return;
            }

            if (!await ValidateBetaAccessAsync())
            {
                MessageBox.Show("Beta-Zugriff konnte nicht bestätigt werden. Bitte erneut anmelden oder die Serververbindung prüfen.",
                    "Zugriff verweigert", MessageBoxButton.OK, MessageBoxImage.Warning);
                ShowPage(HomePage);
                return;
            }

            WriteGameIdentity();
            string? gameExe = FindGameExe(GameDirectory);
            if (gameExe == null)
            {
                MessageBox.Show("Spiel-Executable nicht gefunden.", "Fehler", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await StartGameWithFpsOverlayAsync(gameExe, GameDirectory);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Beta-Zugriff konnte nicht geprüft oder das Spiel nicht gestartet werden: " + ex.Message,
                "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void PublicDownloadButton_Click(object sender, RoutedEventArgs e)
    {
        await DownloadPublicGameAsync();
    }

    private bool IsGameInstalled() => FindGameExe() != null;

    private bool IsPublicGameInstalled() => FindGameExe(PublicGameDirectory) != null;

    private string? FindGameExe(string? gameDirectory = null)
    {
        gameDirectory ??= GameDirectory;
        string directPath = Path.Combine(gameDirectory, GameExeName);
        if (File.Exists(directPath)) return directPath;
        if (!Directory.Exists(gameDirectory)) return null;
        try { return Directory.GetFiles(gameDirectory, GameExeName, SearchOption.AllDirectories).FirstOrDefault(); }
        catch { return null; }
    }

    private void TerminateBetaGame()
    {
        string betaRoot = Path.GetFullPath(GameDirectory) + Path.DirectorySeparatorChar;
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExeName)))
        {
            try
            {
                string? processPath = process.MainModule?.FileName;
                if (!string.IsNullOrEmpty(processPath) && processPath.StartsWith(betaRoot, StringComparison.OrdinalIgnoreCase))
                    process.Kill();
            }
            catch { }
        }
    }

    private async void PublicStartButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await ValidatePublicGameAccessAsync()) return;

            string? gameExe = FindGameExe(PublicGameDirectory);
            if (gameExe == null)
            {
                PublicGameMessageText.Text = "Bitte zuerst das öffentliche Game herunterladen.";
                return;
            }

            WriteGameIdentity(PublicGameDirectory);
            await StartGameWithFpsOverlayAsync(gameExe, PublicGameDirectory);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Fehler beim Starten des öffentlichen Spiels: " + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task StartGameWithFpsOverlayAsync(string gameExe, string gameDirectory)
    {
        Process game = Process.Start(new ProcessStartInfo
        {
            FileName = gameExe,
            Arguments = GameLaunchToken,
            WorkingDirectory = Path.GetDirectoryName(gameExe) ?? gameDirectory,
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("Das Spiel konnte nicht gestartet werden.");

        try
        {
            string presentMonPath = await EnsurePresentMonAsync();
            Process? capture = Process.Start(new ProcessStartInfo
            {
                FileName = presentMonPath,
                ArgumentList = { "--process_id", game.Id.ToString(), "--output_stdout", "--no_console_stats" },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (capture == null) throw new InvalidOperationException("PresentMon konnte nicht gestartet werden.");

            _fpsOverlay?.Close();
            _fpsOverlay = new FpsOverlayWindow(game, capture);
            _fpsOverlay.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Das Spiel wurde gestartet, aber die FPS-Anzeige konnte nicht aktiviert werden. " + ex.Message,
                "FPS-Anzeige nicht verfügbar", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async Task<string> EnsurePresentMonAsync()
    {
        string toolsDirectory = Path.Combine(LauncherDataDirectory, "Tools");
        string executablePath = Path.Combine(toolsDirectory, $"PresentMon-{PresentMonVersion}-x64.exe");
        if (File.Exists(executablePath))
        {
            if (await HasValidPresentMonHashAsync(executablePath)) return executablePath;
            File.Delete(executablePath);
        }

        Directory.CreateDirectory(toolsDirectory);
        string temporaryPath = executablePath + ".download";
        string downloadUrl = $"https://github.com/GameTechDev/PresentMon/releases/download/v{PresentMonVersion}/PresentMon-{PresentMonVersion}-x64.exe";
        using HttpResponseMessage response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using (FileStream output = File.Create(temporaryPath))
            await response.Content.CopyToAsync(output);
        if (!await HasValidPresentMonHashAsync(temporaryPath))
        {
            File.Delete(temporaryPath);
            throw new InvalidDataException("Die Prüfsumme des FPS-Messprogramms stimmt nicht.");
        }
        File.Move(temporaryPath, executablePath, true);
        return executablePath;
    }

    private static async Task<bool> HasValidPresentMonHashAsync(string path)
    {
        byte[] fileHash = SHA256.HashData(await File.ReadAllBytesAsync(path));
        return Convert.ToHexString(fileHash).Equals(PresentMonSha256, StringComparison.OrdinalIgnoreCase);
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (!CanAccessBeta)
        {
            ShowPage(AccountPage);
            return;
        }
        await DownloadAndInstallLatestAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            StatusText.Text = "Suche nach Updates...";
            if (!await ValidateBetaAccessAsync())
            {
                StatusText.Text = "Beta-Zugriff nicht bestätigt.";
                return;
            }
            var release = await GetLatestBetaGameReleaseAsync();
            UpdateButton.IsEnabled = true;

            if (release == null) { StatusText.Text = "Kein Release gefunden."; return; }

            string remoteVersion = NormalizeVersion(release.TagName);
            string localVersion = NormalizeVersion(GetLocalVersion());

            StatusText.Text = !string.Equals(remoteVersion, localVersion, StringComparison.OrdinalIgnoreCase) || !IsGameInstalled()
                ? $"Update verfügbar: {remoteVersion}" : "Spiel ist aktuell.";

            VersionText.Text = "Installiert: " + (string.IsNullOrWhiteSpace(localVersion) ? "Keine" : localVersion);
            ReleaseNotesText.Text = release.Body ?? "Keine Notes.";
        }
        catch { StatusText.Text = "Fehler bei Update-Prüfung."; }
    }

    private async Task DownloadAndInstallLatestAsync()
    {
        try
        {
            UpdateButton.IsEnabled = false;
            if (!CanAccessBeta)
            {
                ShowPage(AccountPage);
                return;
            }
            if (!await ValidateBetaAccessAsync())
            {
                StatusText.Text = "Beta-Zugriff nicht bestätigt.";
                return;
            }
            var release = await GetLatestBetaGameReleaseAsync();
            if (release == null) return;

            await DownloadAndInstallReleaseAsync(release, GameDirectory, VersionFile, StatusText, Progress);
            
            UpdateHomeInformation();
            await CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Installation fehlgeschlagen.";
            MessageBox.Show("Fehler: " + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { UpdateButton.IsEnabled = true; }
    }

    private async Task CheckPublicGameAsync()
    {
        _publicReleaseStatus = "SUCHE...";
        _publicReleaseAvailable = false;
        PublicDownloadButton.IsEnabled = false;
        try
        {
            await RefreshPublicAccessPolicyAsync();
            GitHubRelease? release = await GetLatestPublicGameReleaseAsync();
            if (release == null)
            {
                _publicReleaseStatus = "NICHT GEFUNDEN";
                _publicReleaseMessage = "Der GitHub-Release „Öffentliches Game“ wurde nicht gefunden.";
                return;
            }

            GitHubAsset? asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, "game.zip", StringComparison.OrdinalIgnoreCase));
            if (asset == null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            {
                _publicReleaseStatus = "BUILD FEHLT";
                _publicReleaseMessage = "Bitte beim GitHub-Release „Öffentliches Game“ die fertige Spiel-Datei als game.zip hinzufügen.";
                return;
            }

            _publicReleaseStatus = "BEREIT";
            _publicReleaseMessage = $"Öffentliche Version {NormalizeVersion(release.TagName)} · für alle spielbar.";
            _publicReleaseAvailable = true;
        }
        catch
        {
            _publicReleaseStatus = "OFFLINE";
            _publicReleaseMessage = "Der öffentliche Release konnte nicht geladen werden. Bitte Internetverbindung prüfen.";
        }
        finally
        {
            UpdateHomeInformation();
        }
    }

    private async Task DownloadPublicGameAsync()
    {
        PublicDownloadButton.IsEnabled = false;
        try
        {
            if (!await ValidatePublicGameAccessAsync()) return;

            PublicGameMessageText.Text = "Öffentliches Game wird gesucht …";
            GitHubRelease? release = await GetLatestPublicGameReleaseAsync();
            if (release == null)
            {
                PublicGameMessageText.Text = "Der Release „Öffentliches Game“ wurde nicht gefunden.";
                return;
            }

            GitHubAsset? asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, "game.zip", StringComparison.OrdinalIgnoreCase));
            if (asset == null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            {
                PublicGameMessageText.Text = "Im Release fehlt game.zip. Bitte lade die fertige Spieldatei als Release-Asset hoch.";
                return;
            }

            await DownloadAndInstallReleaseAsync(release, PublicGameDirectory, PublicVersionFile, PublicGameMessageText, PublicProgress);
            UpdateHomeInformation();
        }
        catch (Exception ex)
        {
            PublicGameMessageText.Text = "Installation fehlgeschlagen: " + ex.Message;
        }
        finally
        {
            await CheckPublicGameAsync();
        }
    }

    private Task<bool> RefreshPublicAccessPolicyAsync()
    {
        if (_isTogglingPublicAccess) return Task.FromResult(_publicAccessPolicyKnown);
        if (_publicAccessRefreshTask is { IsCompleted: false }) return _publicAccessRefreshTask;
        return _publicAccessRefreshTask = RefreshPublicAccessPolicyCoreAsync();
    }

    private async Task<bool> RefreshPublicAccessPolicyCoreAsync()
    {
        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(10) };
            using HttpResponseMessage response = await client.GetAsync($"{AccountServerUrl}/api/game/public-access");
            response.EnsureSuccessStatusCode();
            PublicAccessResponse? policy = await response.Content.ReadFromJsonAsync<PublicAccessResponse>();
            if (policy == null || !policy.Success) throw new InvalidOperationException("Server hat keine Zugriffseinstellung geliefert.");

            bool stateChanged = !_publicAccessPolicyKnown
                || _publicAccessLocked != policy.Locked
                || _publicBetaAccessLocked != policy.BetaTestersBlocked;
            _publicAccessLocked = policy.Locked;
            _publicBetaAccessLocked = policy.BetaTestersBlocked;
            _publicAccessPolicyKnown = true;
            if (stateChanged) UpdateHomeInformation();
            return true;
        }
        catch
        {
            bool stateChanged = _publicAccessPolicyKnown;
            _publicAccessPolicyKnown = false;
            if (stateChanged) UpdateHomeInformation();
            return false;
        }
        finally
        {
            _publicAccessRefreshTask = null;
        }
    }

    private async Task<bool> ValidatePublicGameAccessAsync()
    {
        if (!await RefreshPublicAccessPolicyAsync())
        {
            PublicGameMessageText.Text = "Der Account-Server ist nicht erreichbar. Der öffentliche Zugriff kann gerade nicht geprüft werden.";
            return false;
        }

        bool accountRequired = _publicAccessLocked || _publicBetaAccessLocked;
        if (!accountRequired) return true;

        if (string.IsNullOrWhiteSpace(LoggedInUsername) || string.IsNullOrWhiteSpace(LoggedInPassword))
        {
            PublicGameMessageText.Text = _publicBetaAccessLocked
                ? "Bitte anmelden, um den Zugriff zu prüfen. Beta-Tester sind gesperrt; Admins behalten Zugriff."
                : "Gästezugriff ist gesperrt. Bitte mit einem Account anmelden.";
            ShowPage(AccountPage);
            return false;
        }

        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(10) };
            using HttpResponseMessage response = await client.PostAsJsonAsync(
                $"{AccountServerUrl}/api/login", new { username = LoggedInUsername, password = LoggedInPassword });
            AccountResponse? result = await response.Content.ReadFromJsonAsync<AccountResponse>();
            if (response.IsSuccessStatusCode && result?.Success == true)
            {
                bool isAdmin = string.Equals(result.Role, "admin", StringComparison.OrdinalIgnoreCase);
                if (_publicBetaAccessLocked && result.HasBetaAccess && !isAdmin)
                {
                    PublicGameMessageText.Text = "Beta-Tester dürfen das öffentliche Game derzeit nicht nutzen.";
                    return false;
                }
                return true;
            }

            PublicGameMessageText.Text = result?.Message ?? "Bitte mit einem gültigen Account anmelden.";
            return false;
        }
        catch
        {
            PublicGameMessageText.Text = "Dein Account konnte gerade nicht überprüft werden.";
            return false;
        }
    }

    private async Task LoadPublicAccessStateAsync()
    {
        AdminPublicAccessButton.IsEnabled = false;
        AdminPublicBetaAccessButton.IsEnabled = false;
        try
        {
            if (await RefreshPublicAccessPolicyAsync())
            {
                UpdateAdminPublicAccessControls();
            }
            else
            {
                AdminPublicAccessStatusText.Text = "Serverstatus konnte nicht geladen werden.";
                AdminPublicBetaAccessStatusText.Text = "Serverstatus konnte nicht geladen werden.";
            }
        }
        finally
        {
            AdminPublicAccessButton.IsEnabled = true;
            AdminPublicBetaAccessButton.IsEnabled = true;
        }
    }

    private void UpdateAdminPublicAccessControls()
    {
        AdminPublicAccessStatusText.Text = _publicAccessLocked
            ? "Gäste sind gesperrt; ein gültiger Account ist erforderlich."
            : "Öffentliche Versionen sind ohne Account spielbar.";
        AdminPublicAccessButton.Content = _publicAccessLocked
            ? "Gästezugriff freigeben"
            : "Gästezugriff sperren";

        AdminPublicBetaAccessStatusText.Text = _publicBetaAccessLocked
            ? "Beta-Tester gesperrt; normale Accounts und Admins dürfen spielen. Anmeldung erforderlich."
            : "Beta-Tester dürfen das öffentliche Game ebenfalls nutzen.";
        AdminPublicBetaAccessButton.Content = _publicBetaAccessLocked
            ? "Beta-Tester freigeben"
            : "Beta-Tester sperren";
    }

    private async void AdminTogglePublicAccess_Click(object sender, RoutedEventArgs e)
    {
        if (_publicAccessRefreshTask is { IsCompleted: false } refreshTask)
            await refreshTask;

        if (_isTogglingPublicAccess) return;
        _isTogglingPublicAccess = true;
        AdminPublicAccessButton.IsEnabled = false;
        AdminPublicBetaAccessButton.IsEnabled = false;
        try
        {
            using HttpClient client = CreateAdminClient();
            var response = await client.PostAsync($"{AccountServerUrl}/api/admin/toggle-public-access", content: null);
            PublicAccessResponse? result = await response.Content.ReadFromJsonAsync<PublicAccessResponse>();
            if (!response.IsSuccessStatusCode || result?.Success != true)
            {
                AdminActionStatus.Text = result?.Message ?? $"Server-Fehler: {(int)response.StatusCode} {response.ReasonPhrase}";
                return;
            }

            _publicAccessLocked = result.Locked;
            _publicBetaAccessLocked = result.BetaTestersBlocked;
            _publicAccessPolicyKnown = true;
            UpdateAdminPublicAccessControls();
            AdminActionStatus.Text = result.Message ?? "Zugriffseinstellung aktualisiert.";
            UpdateHomeInformation();
        }
        catch (Exception ex)
        {
            AdminActionStatus.Text = "Zugriffseinstellung fehlgeschlagen: " + ex.Message;
        }
        finally
        {
            _isTogglingPublicAccess = false;
            AdminPublicAccessButton.IsEnabled = true;
            AdminPublicBetaAccessButton.IsEnabled = true;
        }
    }

    private async void AdminToggleBetaPublicAccess_Click(object sender, RoutedEventArgs e)
    {
        if (_publicAccessRefreshTask is { IsCompleted: false } refreshTask)
            await refreshTask;

        if (_isTogglingPublicAccess) return;
        _isTogglingPublicAccess = true;
        AdminPublicAccessButton.IsEnabled = false;
        AdminPublicBetaAccessButton.IsEnabled = false;
        try
        {
            using HttpClient client = CreateAdminClient();
            using HttpResponseMessage response = await client.PostAsync(
                $"{AccountServerUrl}/api/admin/toggle-beta-public-access", content: null);
            PublicAccessResponse? result = await response.Content.ReadFromJsonAsync<PublicAccessResponse>();
            if (!response.IsSuccessStatusCode || result?.Success != true)
            {
                AdminActionStatus.Text = result?.Message ?? $"Server-Fehler: {(int)response.StatusCode} {response.ReasonPhrase}";
                return;
            }

            _publicAccessLocked = result.Locked;
            _publicBetaAccessLocked = result.BetaTestersBlocked;
            _publicAccessPolicyKnown = true;
            UpdateAdminPublicAccessControls();
            AdminActionStatus.Text = result.Message ?? "Beta-Zugriff aktualisiert.";
            UpdateHomeInformation();
        }
        catch (Exception ex)
        {
            AdminActionStatus.Text = "Beta-Zugriff fehlgeschlagen: " + ex.Message;
        }
        finally
        {
            _isTogglingPublicAccess = false;
            AdminPublicAccessButton.IsEnabled = true;
            AdminPublicBetaAccessButton.IsEnabled = true;
        }
    }

    private async Task<GitHubRelease[]?> GetGameReleasesAsync()
    {
        string url = $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases?per_page=50";
        using HttpResponseMessage response = await Http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<GitHubRelease[]>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    private async Task<GitHubRelease?> GetLatestBetaGameReleaseAsync()
    {
        var releases = await GetGameReleasesAsync();
        return releases?.Where(r => !r.Draft && !IsPublicGameRelease(r) && r.Assets.Any(a => string.Equals(a.Name, "game.zip", StringComparison.OrdinalIgnoreCase)))
                        .OrderByDescending(r => ParseVersion(r.TagName)).FirstOrDefault();
    }

    private async Task<GitHubRelease?> GetLatestPublicGameReleaseAsync()
    {
        var releases = await GetGameReleasesAsync();
        return releases?.Where(r => !r.Draft && IsPublicGameRelease(r))
                        .OrderByDescending(r => r.PublishedAt)
                        .FirstOrDefault();
    }

    private static bool IsPublicGameRelease(GitHubRelease release) =>
        (release.Name?.StartsWith("Öffentliches Game", StringComparison.OrdinalIgnoreCase) ?? false) ||
        string.Equals(release.TagName, "V1", StringComparison.OrdinalIgnoreCase);

    private async Task DownloadAndInstallReleaseAsync(GitHubRelease release, string installDirectory, string versionFile, TextBlock statusText, ProgressBar progress)
    {
        GitHubAsset? asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, "game.zip", StringComparison.OrdinalIgnoreCase));
        if (asset == null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            throw new InvalidOperationException("game.zip fehlt im GitHub-Release.");

        string tempZip = Path.Combine(Path.GetTempPath(), $"RFG_game_{Guid.NewGuid():N}.zip");
        try
        {
            progress.Value = 0;
            statusText.Text = "Lade Spiel herunter …";
            using (HttpClient client = new())
                await DownloadFileWithClientAsync(client, asset.BrowserDownloadUrl, tempZip, progress);

            statusText.Text = "Installiere Spiel …";
            InstallZip(tempZip, installDirectory);
            File.WriteAllText(versionFile, NormalizeVersion(release.TagName));
            statusText.Text = $"Version {NormalizeVersion(release.TagName)} erfolgreich installiert.";
        }
        finally
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
        }
    }

    private async Task DownloadFileWithClientAsync(HttpClient client, string? url, string destination, ProgressBar progress)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        using HttpResponseMessage response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        long? totalBytes = response.Content.Headers.ContentLength;
        await using Stream input = await response.Content.ReadAsStreamAsync();
        await using FileStream output = new(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        byte[] buffer = new byte[81920];
        long totalRead = 0;
        int bytesRead;
        while ((bytesRead = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            await output.WriteAsync(buffer, 0, bytesRead);
            totalRead += bytesRead;
            if (totalBytes.HasValue && totalBytes.Value > 0) progress.Value = Math.Min(100, totalRead * 100.0 / totalBytes.Value);
        }
    }

    private void InstallZip(string zipFile, string installDirectory)
    {
        Directory.CreateDirectory(installDirectory);
        using ZipArchive archive = ZipFile.OpenRead(zipFile);
        string destinationRoot = Path.GetFullPath(installDirectory) + Path.DirectorySeparatorChar;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string destinationPath = Path.GetFullPath(Path.Combine(installDirectory, entry.FullName));
            if (!destinationPath.StartsWith(destinationRoot, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(destinationPath); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            entry.ExtractToFile(destinationPath, true);
        }
    }

    private string GetLocalVersion() => File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : string.Empty;
    private string NormalizeVersion(string? v) => string.IsNullOrWhiteSpace(v) ? string.Empty : (v.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? v.Substring(1) : v).Trim();
    private Version ParseVersion(string? v) => Version.TryParse(NormalizeVersion(v), out Version? res) ? res : new Version(0, 0, 0);

    private async Task TryAutoLoginAsync()
    {
        try
        {
            if (!File.Exists(SessionFile)) return;

            string json = File.ReadAllText(SessionFile);
            var session = JsonSerializer.Deserialize<SavedSession>(json);

            if (session != null && !string.IsNullOrWhiteSpace(session.Username) && !string.IsNullOrWhiteSpace(session.Password))
            {
                using HttpClient client = new();
                var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/login", new { username = session.Username, password = session.Password, autoLogin = true });
                var result = await response.Content.ReadFromJsonAsync<AccountResponse>();

                if (result != null && result.Success)
                {
                    LoggedInUsername = result.Username ?? session.Username;
                    LoggedInPassword = session.Password;
                    LoggedInRole = result.Role ?? "user";
                    LoggedInDisplayName = result.DisplayName ?? LoggedInUsername;
                    HasBetaAccess = result.HasBetaAccess;

                    NavAdminButton.Visibility = LoggedInRole == "admin" ? Visibility.Visible : Visibility.Collapsed;
                    UpdateHomeInformation();
                    UpdateAccountUIVisibility();
                    PrefillDisplayNameBox();
                    WriteGameIdentity();
                    StartStatusCheck();
                }
                else
                {
                    File.Delete(SessionFile);
                }
            }
        }
        catch { }
    }

    private void SaveSession(string username, string password)
    {
        try
        {
            var session = new SavedSession { Username = username, Password = password };
            string json = JsonSerializer.Serialize(session);
            File.WriteAllText(SessionFile, json);
        }
        catch { }
    }

    private async void LoginAccountButton_Click(object sender, RoutedEventArgs e)
    {
        string username = AccountUsernameTextBox.Text.Trim();
        string password = _rawPassword;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            AccountStatusText.Text = "Bitte alle Felder ausfüllen.";
            return;
        }

        try
        {
            AccountLoginButton.IsEnabled = false;
            AccountStatusText.Text = "Anmeldung läuft...";

            using HttpClient client = new();
            var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/login", new { username, password });
            var result = await response.Content.ReadFromJsonAsync<AccountResponse>();

            if (result != null && result.Success)
            {
                LoggedInUsername = result.Username ?? username;
                LoggedInPassword = password;
                LoggedInRole = result.Role ?? "user";
                LoggedInDisplayName = result.DisplayName ?? LoggedInUsername;
                HasBetaAccess = result.HasBetaAccess;

                SaveSession(username, password);

                AccountStatusText.Text = string.Empty;
                AccountPasswordBox.Clear();
                AccountPasswordVisibleTextBox.Clear();
                _rawPassword = string.Empty;

                NavAdminButton.Visibility = LoggedInRole == "admin" ? Visibility.Visible : Visibility.Collapsed;
                UpdateHomeInformation();
                UpdateAccountUIVisibility();
                PrefillDisplayNameBox();
                WriteGameIdentity();
                StartStatusCheck();

                ShowPage(result.MustChangePassword ? ChangePasswordPage : HomePage);
            }
            else
            {
                AccountStatusText.Text = result?.Message ?? "Login fehlgeschlagen.";
            }
        }
        catch
        {
            AccountStatusText.Text = "Server nicht erreichbar.";
        }
        finally
        {
            AccountLoginButton.IsEnabled = true;
        }
    }

    private async void SaveDisplayNameButton_Click(object sender, RoutedEventArgs e)
    {
        string newDisplayName = NewDisplayNameTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(newDisplayName))
        {
            MessageBox.Show("Bitte einen gültigen Anzeigenamen eingeben.", "Fehler", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            using HttpClient client = new();
            if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
            if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);

            var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/update-display-name", new { username = LoggedInUsername, newDisplayName });
            string responseString = await response.Content.ReadAsStringAsync();

            if (responseString.TrimStart().StartsWith("<"))
            {
                MessageBox.Show("Der Server hat unerwartet HTML statt JSON zurückgegeben.", "Server-Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var result = JsonSerializer.Deserialize<AccountResponse>(responseString, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result != null && result.Success)
            {
                LoggedInDisplayName = result.DisplayName ?? newDisplayName;
                MessageBox.Show("Anzeigename erfolgreich geändert!", "Erfolg", MessageBoxButton.OK, MessageBoxImage.Information);
                UpdateAccountUIVisibility();
                WriteGameIdentity();
                NewDisplayNameTextBox.Text = LoggedInDisplayName;
            }
            else
            {
                MessageBox.Show(result?.Message ?? "Fehler beim Ändern des Anzeigenamens.", "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Server nicht erreichbar: " + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void SaveNewPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        string newPw = NewPasswordBox.Password;
        string confirmPw = ConfirmPasswordBox.Password;

        if (newPw.Length < 6) { ChangePasswordStatusText.Text = "Mindestens 6 Zeichen."; return; }
        if (newPw != confirmPw) { ChangePasswordStatusText.Text = "Passwörter stimmen nicht überein."; return; }

        try
        {
            using HttpClient client = new();
            var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/change-first-password", new { username = LoggedInUsername, currentPassword = LoggedInPassword, newPassword = newPw });
            var result = await response.Content.ReadFromJsonAsync<AccountResponse>();

            if (result != null && result.Success)
            {
                LoggedInPassword = newPw;
                SaveSession(LoggedInUsername ?? string.Empty, newPw);
                MessageBox.Show("Passwort erfolgreich geändert!", "Erfolg", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowPage(HomePage);
            }
            else { ChangePasswordStatusText.Text = result?.Message ?? "Fehler."; }
        }
        catch { ChangePasswordStatusText.Text = "Server nicht erreichbar."; }
    }

    private async Task LoadAdminUserListAsync()
    {
        try
        {
            using HttpClient client = new();
            if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
            if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
            
            var response = await client.GetAsync($"{AccountServerUrl}/api/admin/users");
            
            if (!response.IsSuccessStatusCode)
            {
                AdminActionStatus.Text = $"Server-Fehler: {(int)response.StatusCode} {response.ReasonPhrase}";
                return;
            }

            var result = await response.Content.ReadFromJsonAsync<AdminUserListResponse>();
            if (result != null && result.Success)
            {
                UsersItemsControl.ItemsSource = result.Users;
                AdminActionStatus.Text = $"Benutzer erfolgreich geladen ({result.Users.Count}).";
            }
            else
            {
                AdminActionStatus.Text = "Server meldet Erfolg = false.";
            }
        }
        catch (Exception ex) 
        {  
            AdminActionStatus.Text = "Fehler: " + ex.Message;
        }
    }

    private async void AdminCreateUser_Click(object sender, RoutedEventArgs e)
    {
        string username = AdminNewUsernameBox.Text.Trim();
        string tempPassword = AdminNewTempPassBox.Text.Trim();
        string role = (AdminRoleComboBox.SelectedItem as ComboBoxItem)?.Content.ToString()?.ToLower() ?? "user";

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(tempPassword)) return;

        try
        {
            using HttpClient client = new();
            if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
            if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
            var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/admin/create-user", new { username, tempPassword, role });
            var result = await response.Content.ReadFromJsonAsync<AccountResponse>();
            AdminActionStatus.Text = result?.Message ?? string.Empty;
            if (result != null && result.Success) { AdminNewUsernameBox.Clear(); AdminNewTempPassBox.Clear(); await LoadAdminUserListAsync(); }
        }
        catch { AdminActionStatus.Text = "Fehler."; }
    }

    private async void AdminToggleBeta_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is UserItem user)
        {
            try
            {
                using HttpClient client = new();
                if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
                if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
                
                var response = await client.PostAsJsonAsync($"{AccountServerUrl}/api/admin/toggle-beta", new { username = user.Username });
                var result = await response.Content.ReadFromJsonAsync<AccountResponse>();
                
                if (result != null && result.Success)
                {
                    AdminActionStatus.Text = $"Beta-Zugang für {user.Username} aktualisiert.";
                    await LoadAdminUserListAsync();
                }
                else
                {
                    AdminActionStatus.Text = result?.Message ?? "Fehler beim Aktualisieren des Beta-Zugangs.";
                }
            }
            catch (Exception ex) 
            {  
                AdminActionStatus.Text = "Fehler: " + ex.Message;
            }
        }
    }

    private async void AdminResetPw_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is UserItem user)
        {
            string newTempPw = "Temp1234!";
            try
            {
                using HttpClient client = new();
                if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
                if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
                await client.PostAsJsonAsync($"{AccountServerUrl}/api/admin/reset-password", new { username = user.Username, newTempPassword = newTempPw });
                MessageBox.Show($"Passwort für {user.Username} zurückgesetzt.\nTemp: {newTempPw}", "Erfolg", MessageBoxButton.OK, MessageBoxImage.Information);
                await LoadAdminUserListAsync();
            }
            catch { }
        }
    }

    private async void AdminToggleLock_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is UserItem user)
        {
            try
            {
                using HttpClient client = new();
                if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
                if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
                await client.PostAsJsonAsync($"{AccountServerUrl}/api/admin/toggle-lock", new { username = user.Username });
                await LoadAdminUserListAsync();
            }
            catch { }
        }
    }

    private async void AdminDeleteUser_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is UserItem user)
        {
            if (ProtectedAdminUsernames.Contains(user.Username, StringComparer.OrdinalIgnoreCase))
            {
                MessageBox.Show($"Der Haupt-Admin '{user.Username}' kann nicht gelöscht werden.", "Gesperrt", MessageBoxButton.OK, MessageBoxImage.Stop);
                return;
            }

            if (MessageBox.Show($"Benutzer '{user.Username}' löschen?", "Bestätigen", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try
                {
                    using HttpClient client = new();
                    if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
                    if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
                    await client.PostAsJsonAsync($"{AccountServerUrl}/api/admin/delete-user", new { username = user.Username });
                    await LoadAdminUserListAsync();
                }
                catch { }
            }
        }
    }

    private HttpClient CreateAdminClient()
    {
        HttpClient client = new();
        if (!string.IsNullOrEmpty(LoggedInUsername)) client.DefaultRequestHeaders.Add("X-Admin-User", LoggedInUsername);
        if (!string.IsNullOrEmpty(LoggedInPassword)) client.DefaultRequestHeaders.Add("X-Admin-Pass", LoggedInPassword);
        return client;
    }



    private PerformanceCounterWrapper? PerformanceCounter;

    private void StartPerformanceMonitor()
    {
        try
        {
            PerformanceCounter = new PerformanceCounterWrapper();
            PerformanceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            PerformanceTimer.Tick += (s, e) =>
            {
                if (PerformanceCounter == null) return;
                CpuText.Text = $"{PerformanceCounter.GetCpuUsage():0}%";
                RamText.Text = $"{PerformanceCounter.GetRamUsage():0}%";
            };
            PerformanceTimer.Start();
        }
        catch
        {
            CpuText.Text = "--";
            RamText.Text = "--";
        }
    }

    private sealed class LauncherVersionInfo
    {
        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("downloadUrl")]
        public string? DownloadUrl { get; set; }
    }

    private sealed class SavedSession
    {
        [JsonPropertyName("username")]
        public string? Username { get; set; }

        [JsonPropertyName("password")]
        public string? Password { get; set; }
    }

    private sealed class GitHubRelease
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("published_at")]
        public string? PublishedAt { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("assets")]
        public GitHubAsset[] Assets { get; set; } = Array.Empty<GitHubAsset>();
    }

    private sealed class GitHubAsset
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }
    }

    private sealed class AccountResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("username")]
        public string? Username { get; set; }

        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("role")]
        public string? Role { get; set; }

        [JsonPropertyName("hasBetaAccess")]
        public bool HasBetaAccess { get; set; }

        [JsonPropertyName("mustChangePassword")]
        public bool MustChangePassword { get; set; }

        [JsonPropertyName("isLocked")]
        public bool IsLocked { get; set; }
    }

    private sealed class PublicAccessResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("locked")]
        public bool Locked { get; set; }

        [JsonPropertyName("betaTestersBlocked")]
        public bool BetaTestersBlocked { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }
    }

    private sealed class AdminUserListResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("users")]
        public List<UserItem> Users { get; set; } = new();
    }



    public sealed class UserItem
    {
        [JsonPropertyName("username")]
        public string? Username { get; set; }

        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("role")]
        public string? Role { get; set; }

        [JsonPropertyName("hasBetaAccess")]
        public bool HasBetaAccess { get; set; }

        [JsonPropertyName("isLocked")]
        public bool IsLocked { get; set; }

        [JsonPropertyName("mustChangePassword")]
        public bool MustChangePassword { get; set; }

        public string Display => string.IsNullOrWhiteSpace(DisplayName) || DisplayName == Username
            ? (Username ?? "?")
            : DisplayName;

        public string BetaText => HasBetaAccess ? "Beta: Aktiv" : "Beta: Inaktiv";
        public string BetaColor => HasBetaAccess ? "#34D399" : "#FB7185";

        public string LockText => IsLocked ? "Gesperrt: Ja" : "Gesperrt: Nein";
        public string LockColor => IsLocked ? "#FB7185" : "#34D399";
    }

    /// <summary>Wird vom Launcher ins Spielverzeichnis geschrieben und vom Spiel gelesen.</summary>
    public sealed class GameIdentity
    {
        [JsonPropertyName("username")]
        public string Username { get; set; } = string.Empty;

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("role")]
        public string Role { get; set; } = "user";

        [JsonPropertyName("serverUrl")]
        public string ServerUrl { get; set; } = string.Empty;

        [JsonPropertyName("issuedAt")]
        public string IssuedAt { get; set; } = string.Empty;
    }


    public sealed class PerformanceCounterWrapper
    {
        private readonly PerformanceCounter? cpuCounter;
        private readonly Process currentProcess;

        public PerformanceCounterWrapper()
        {
            currentProcess = Process.GetCurrentProcess();
            try
            {
                cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                cpuCounter.NextValue();
            }
            catch
            {
                cpuCounter = null;
            }
        }

        public float GetCpuUsage()
        {
            try
            {
                return cpuCounter?.NextValue() ?? 0f;
            }
            catch
            {
                return 0f;
            }
        }

        public float GetRamUsage()
        {
            try
            {
                currentProcess.Refresh();
                long workingSet = currentProcess.WorkingSet64;
                long totalPhysicalMemory = GetTotalMemoryInBytes();
                if (totalPhysicalMemory <= 0) return 0f;
                return (float)((double)workingSet / totalPhysicalMemory * 100.0);
            }
            catch
            {
                return 0f;
            }
        }

        private static long GetTotalMemoryInBytes()
        {
            try
            {
                var gcMemoryInfo = GC.GetGCMemoryInfo();
                return gcMemoryInfo.TotalAvailableMemoryBytes;
            }
            catch
            {
                return 1024L * 1024L * 1024L * 8L;
            }
        }
    }
}
