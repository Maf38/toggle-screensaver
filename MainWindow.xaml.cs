using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ToggleScreensaver;

public partial class MainWindow : Window
{
    private readonly App _app = (App)Application.Current;
    private bool _loading;

    public MainWindow()
    {
        InitializeComponent();
        if (AppEnvironment.IsDev) Title += " [DEV]";

        foreach (var box in new[] { StartHourBox, EndHourBox, ScreenOffHourBox })
            for (var h = 0; h < 24; h++) box.Items.Add(h.ToString("00"));
        foreach (var box in new[] { StartMinuteBox, EndMinuteBox, ScreenOffMinuteBox })
            for (var m = 0; m < 60; m += 5) box.Items.Add(m.ToString("00"));

        for (var s = AppSettings.CountdownMinSeconds; s <= AppSettings.CountdownMaxSeconds; s++)
            CountdownSecondsBox.Items.Add(s.ToString());

        LoadSettings();
        _app.Sleep.Changed += UpdateUI;
        _app.Screens.Changed += UpdateScreenStatus;
        Activated += (_, _) => RefreshScreens(); // un écran a pu être branché/débranché entre-temps
        RefreshScreens();
        UpdateScreenStatus();
        _app.Updates.Changed += UpdateUpdateSection;
        UpdateUI();
        UpdateUpdateSection();
    }

    private void UpdateUpdateSection()
    {
        var updates = _app.Updates;
        VersionLabel.Text = $"Version {updates.CurrentVersion}";
        UpdateStatusLabel.Text = updates.Status;
        UpdateStatusLabel.Visibility = updates.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CheckUpdateBtn.IsEnabled = updates.IsInstalled && updates.PendingVersion is null;
        ApplyUpdateBtn.Visibility = updates.PendingVersion is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e) =>
        await _app.Updates.CheckAsync(manual: true);

    private void ApplyUpdateBtn_Click(object sender, RoutedEventArgs e) => _app.Updates.ApplyAndRestart();

    private void ToggleBtn_Click(object sender, RoutedEventArgs e) => _app.Sleep.Toggle();

    private void AutoSleepCheck_Click(object sender, RoutedEventArgs e)
    {
        _app.Settings.ScheduleEnabled = AutoSleepCheck.IsChecked == true;
        SaveAndApply();
    }

    // ───────── Extinction des écrans ─────────

    /// <summary>Pas une bascule : un délai laisse relâcher la souris, sinon le relâchement rallumerait l'écran.</summary>
    private async void ScreenOffBtn_Click(object sender, RoutedEventArgs e)
    {
        ScreenOffBtn.IsEnabled = false;
        try { await _app.Screens.TurnOffAfterDelayAsync(_app.Settings); }
        finally { ScreenOffBtn.IsEnabled = true; }
    }

    private void ScreenOffAutoCheck_Click(object sender, RoutedEventArgs e)
    {
        _app.Settings.ScreenOffEnabled = ScreenOffAutoCheck.IsChecked == true;
        SaveAndApply();
    }

    /// <summary>Reconstruit la liste de cases depuis les écrans actuellement branchés.</summary>
    private void RefreshScreens()
    {
        var monitors = ScreenController.GetMonitors();
        var excluded = _app.Settings.ExcludedMonitorIds;

        ScreensPanel.Children.Clear();
        // Avec un seul écran, choisir n'a pas de sens : la liste reste masquée.
        ScreensPanel.Visibility = monitors.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var m in monitors)
        {
            var box = new System.Windows.Controls.CheckBox
            {
                Content = m.Label,
                Tag = m.Id,
                IsChecked = !excluded.Contains(m.Id),
            };
            box.Click += ScreenBox_Click;
            ScreensPanel.Children.Add(box);
        }
    }

    private void ScreenBox_Click(object sender, RoutedEventArgs e)
    {
        var box = (System.Windows.Controls.CheckBox)sender;
        var id = (string)box.Tag;
        if (box.IsChecked == true) _app.Settings.ExcludedMonitorIds.Remove(id);
        else _app.Settings.ExcludedMonitorIds.Add(id);
        _app.Settings.Save();
    }

    private void UpdateScreenStatus()
    {
        var status = _app.Screens.Status;
        ScreenStatusLabel.Text = status;
        ScreenStatusLabel.Visibility = status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateUI()
    {
        var blocked = _app.Sleep.IsBlocked;
        var settings = _app.Settings;

        if (blocked)
        {
            ToggleBtn.Content    = "Réactiver la veille";
            ToggleBtn.Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)); // rouge
            StatusLabel.Text     = "😵 Veille désactivée";
            SleepImage.Opacity   = 0.3; // marmotte "réveillée" / grisée
        }
        else
        {
            ToggleBtn.Content    = "Désactiver la veille";
            ToggleBtn.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5)); // bleu
            StatusLabel.Text     = "💤 Veille activée (normal)";
            SleepImage.Opacity   = 1.0; // marmotte qui dort tranquille
        }

        // Lune quand la veille est activée, soleil quand elle est désactivée
        Icon = IconFactory.GetWindowIcon(blocked);

        // Case de l'onglet Principal et celle des Paramètres : même réglage
        AutoSleepCheck.Content = $"Veille automatique de {settings.ScheduleStart:HH'h'mm} à {settings.ScheduleEnd:HH'h'mm}";
        AutoSleepCheck.IsChecked = settings.ScheduleEnabled;
        ScheduleCheck.IsChecked = settings.ScheduleEnabled;

        ScreenOffAutoCheck.Content = $"Éteindre les écrans à {settings.ScreenOffTime:HH'h'mm}";
        ScreenOffAutoCheck.IsChecked = settings.ScreenOffEnabled;
        ScreenOffCheck.IsChecked = settings.ScreenOffEnabled;

        HotkeyWarning.Visibility = _app.HotkeyFailed ? Visibility.Visible : Visibility.Collapsed;
        ScreenOffHotkeyWarning.Visibility = _app.ScreenOffHotkeyFailed ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────── Paramètres ─────────

    private void LoadSettings()
    {
        _loading = true;
        var s = _app.Settings;
        StartWithWindowsCheck.IsChecked = s.StartWithWindows;
        BlockOnStartCheck.IsChecked = s.BlockSleepOnStart;
        ShowInTrayCheck.IsChecked = s.ShowInTray;
        ScheduleCheck.IsChecked = s.ScheduleEnabled;
        SelectTime(StartHourBox, StartMinuteBox, s.ScheduleStart);
        SelectTime(EndHourBox, EndMinuteBox, s.ScheduleEnd);
        ScreenOffCheck.IsChecked = s.ScreenOffEnabled;
        SelectTime(ScreenOffHourBox, ScreenOffMinuteBox, s.ScreenOffTime);
        ForceSleepCheck.IsChecked = s.ForceSleepAfterScreenOff;
        CountdownCheck.IsChecked = s.CountdownEnabled;
        CountdownSecondsBox.SelectedIndex =
            Math.Clamp(s.CountdownSeconds, AppSettings.CountdownMinSeconds, AppSettings.CountdownMaxSeconds) - AppSettings.CountdownMinSeconds;
        CountdownColorSwatch.Background = new SolidColorBrush(CountdownWindow.ParseColor(s.CountdownColor));
        HotkeyCheck.IsChecked = s.HotkeyEnabled;
        HotkeyBox.Text = HotkeyManager.Format(s.HotkeyModifiers, s.HotkeyKey);
        ScreenOffHotkeyCheck.IsChecked = s.ScreenOffHotkeyEnabled;
        ScreenOffHotkeyBox.Text = HotkeyManager.Format(s.ScreenOffHotkeyModifiers, s.ScreenOffHotkeyKey);
        _loading = false;
    }

    private static void SelectTime(System.Windows.Controls.ComboBox hour, System.Windows.Controls.ComboBox minute, TimeOnly t)
    {
        hour.SelectedIndex = t.Hour;
        minute.SelectedIndex = t.Minute / 5; // les minutes se règlent par pas de 5
    }

    private static TimeOnly ReadTime(System.Windows.Controls.ComboBox hour, System.Windows.Controls.ComboBox minute, TimeOnly fallback) =>
        hour.SelectedIndex < 0 || minute.SelectedIndex < 0
            ? fallback
            : new TimeOnly(hour.SelectedIndex, minute.SelectedIndex * 5);

    /// <summary>Enregistre et applique immédiatement : pas de bouton « Enregistrer ».</summary>
    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var s = _app.Settings;
        s.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        s.BlockSleepOnStart = BlockOnStartCheck.IsChecked == true;
        s.ShowInTray = ShowInTrayCheck.IsChecked == true;
        s.ScheduleEnabled = ScheduleCheck.IsChecked == true;
        s.ScheduleStart = ReadTime(StartHourBox, StartMinuteBox, s.ScheduleStart);
        s.ScheduleEnd = ReadTime(EndHourBox, EndMinuteBox, s.ScheduleEnd);
        s.ScreenOffEnabled = ScreenOffCheck.IsChecked == true;
        s.ScreenOffTime = ReadTime(ScreenOffHourBox, ScreenOffMinuteBox, s.ScreenOffTime);
        s.ForceSleepAfterScreenOff = ForceSleepCheck.IsChecked == true;
        s.CountdownEnabled = CountdownCheck.IsChecked == true;
        if (CountdownSecondsBox.SelectedIndex >= 0)
            s.CountdownSeconds = CountdownSecondsBox.SelectedIndex + AppSettings.CountdownMinSeconds;
        s.HotkeyEnabled = HotkeyCheck.IsChecked == true;
        s.ScreenOffHotkeyEnabled = ScreenOffHotkeyCheck.IsChecked == true;

        SaveAndApply();
    }

    /// <summary>Sélecteur de couleur standard de Windows (WinForms, déjà référencé pour l'icône de notification).</summary>
    private void CountdownColorBtn_Click(object sender, RoutedEventArgs e)
    {
        var current = CountdownWindow.ParseColor(_app.Settings.CountdownColor);
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B),
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var picked = Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
        _app.Settings.CountdownColor = picked.ToString().Remove(1, 2); // #FFRRGGBB → #RRGGBB
        CountdownColorSwatch.Background = new SolidColorBrush(picked);
        SaveAndApply();
    }

    private void SaveAndApply()
    {
        _app.Settings.Save();
        _app.ApplySettings();
        UpdateUI();
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!TryCaptureHotkey(e, out var mods, out var vk)) return;

        _app.Settings.HotkeyModifiers = mods;
        _app.Settings.HotkeyKey = vk;
        HotkeyBox.Text = HotkeyManager.Format(mods, vk);
        SaveAndApply();
    }

    private void ScreenOffHotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!TryCaptureHotkey(e, out var mods, out var vk)) return;

        _app.Settings.ScreenOffHotkeyModifiers = mods;
        _app.Settings.ScreenOffHotkeyKey = vk;
        ScreenOffHotkeyBox.Text = HotkeyManager.Format(mods, vk);
        SaveAndApply();
    }

    /// <summary>Lit la combinaison tapée dans un champ de raccourci ; false tant qu'elle n'est pas valide.</summary>
    private static bool TryCaptureHotkey(KeyEventArgs e, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Laisse Tab naviguer ; ignore les touches de modification seules
        if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) return false;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
            or Key.ImeProcessed or Key.None)
            return false;

        var pressed = Keyboard.Modifiers;
        if (pressed.HasFlag(ModifierKeys.Control)) modifiers |= AppSettings.ModControl;
        if (pressed.HasFlag(ModifierKeys.Alt)) modifiers |= AppSettings.ModAlt;
        if (pressed.HasFlag(ModifierKeys.Shift)) modifiers |= AppSettings.ModShift;
        if (pressed.HasFlag(ModifierKeys.Windows)) modifiers |= AppSettings.ModWin;
        if (modifiers == 0) return false; // un raccourci global sans modificateur gênerait la frappe normale

        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return true;
    }

    // ───────── Fenêtre / zone de notification ─────────

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // En mode zone de notification, réduire = masquer (pas de bouton dans la barre des tâches)
        if (WindowState == WindowState.Minimized && _app.Settings.ShowInTray)
        {
            Hide();
            WindowState = WindowState.Normal;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_app.IsQuitting && _app.Settings.ShowInTray)
        {
            e.Cancel = true;
            Hide(); // l'application continue en arrière-plan
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _app.Quit();
    }
}
