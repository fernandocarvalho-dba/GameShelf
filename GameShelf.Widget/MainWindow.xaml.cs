using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace GameShelf;

public partial class MainWindow : Window
{
    private readonly Settings settings = Settings.Load();
    private List<GameEntry> all = new();
    private FileSystemWatcher? watcher;
    private readonly DispatcherTimer reloadTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private Forms.NotifyIcon? tray;
    private Forms.ToolStripMenuItem? lockItem;
    private bool lowering;

    public MainWindow()
    {
        InitializeComponent();

        Width = settings.Width;
        Height = settings.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (!double.IsNaN(settings.Left) && !double.IsNaN(settings.Top))
        {
            Left = settings.Left;
            Top = settings.Top;
        }
        else
        {
            Left = SystemParameters.WorkArea.Right - Width - 40;
            Top = SystemParameters.WorkArea.Bottom - Height - 40;
        }
        Topmost = settings.AlwaysOnTop;

        reloadTimer.Tick += (_, _) => { reloadTimer.Stop(); LoadLibrary(); };
        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => { BuildTray(); StartWatcher(); LoadLibrary(); ApplyLock(); };
        Closing += OnClosing;
        Activated += (_, _) => SendToBottom();
    }

    // ---------- library ----------

    private void LoadLibrary()
    {
        var lib = LibraryFile.TryLoad();
        var custom = CustomGames.Load();
        if (lib is null && custom.Count == 0)
        {
            all = new();
            shown = new();
            Shelf.ItemsSource = null;
            ShowDetails(null);
            ShowEmpty($"Biblioteca não encontrada.\n\nInstale o plugin \"Game Shelf Exporter\" no Playnite e reinicie-o.\n({LibraryFile.Path})\n\nOu arraste atalhos de jogos para cá.");
            return;
        }
        GameEntry.ClearCache();
        trayIcons.Clear();
        var libGames = lib?.Games ?? new();
        library = libGames;
        IconUpgrader.ApplyCached(libGames);
        all = LibraryLinker.Merge(libGames, custom);
        ApplyFilter();

        if (!upgradingIcons && libGames.Count > 0)
        {
            upgradingIcons = true;
            Task.Run(() => IconUpgrader.ExtractMissing(libGames)).ContinueWith(t =>
            {
                upgradingIcons = false;
                if (t.IsCompletedSuccessfully && t.Result) Dispatcher.BeginInvoke(LoadLibrary);
            });
        }
    }

    private bool upgradingIcons;

    // ---------- view mode ----------

    private Forms.ToolStripMenuItem? collectionItem, shortcutsItem;

    private void ModeBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SetViewMode(settings.ViewMode == "shortcuts" ? "collection" : "shortcuts");
    }

    private void SetViewMode(string mode)
    {
        settings.ViewMode = mode;
        settings.Save();
        UpdateModeUi();
        ApplyFilter();
    }

    private void UpdateModeUi()
    {
        var shortcuts = settings.ViewMode == "shortcuts";
        ModeTxt.Text = shortcuts ? "★ Meus atalhos" : "▦ Coleção";
        if (collectionItem != null) collectionItem.Checked = !shortcuts;
        if (shortcutsItem != null) shortcutsItem.Checked = shortcuts;
    }

    // ---------- drag & drop ----------

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var added = 0;
        foreach (var f in files)
        {
            var move = false;
            if (CustomGames.IsDesktopShortcut(f) && !CustomGames.Contains(f))
            {
                move = MessageBox.Show(
                    $"Adicionar \"{Path.GetFileNameWithoutExtension(f)}\" à prateleira.\n\nDeseja excluir o atalho da área de trabalho? (ele vai para a Lixeira)",
                    "Game Shelf", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            }
            if (CustomGames.Add(f, move)) added++;
        }
        if (added > 0) LoadLibrary();
        else MessageBox.Show("Arraste atalhos (.lnk, .url) ou executáveis (.exe) de jogos.\nItens repetidos são ignorados.", "Game Shelf");
        e.Handled = true;
    }

    private void Item_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is not GameEntry { Custom: true } g) return;
        var search = new System.Windows.Controls.MenuItem { Header = "Buscar jogo…" };
        search.Click += (_, _) => OpenSearch(g);
        var remove = new System.Windows.Controls.MenuItem { Header = "Remover da prateleira" };
        remove.Click += (_, _) => { CustomGames.Remove(g.Id); LoadLibrary(); };
        new System.Windows.Controls.ContextMenu { Items = { search, new System.Windows.Controls.Separator(), remove }, IsOpen = true };
    }

    private void OpenSearch(GameEntry g)
    {
        // the dialog must show the stored name, not the library name the merge copied onto it
        var stored = CustomGames.Load().FirstOrDefault(c => c.Id == g.Id) ?? g;
        var dlg = new SearchWindow(stored, library);
        if (dlg.ShowDialog() != true) return;
        LoadLibrary();
        if (shown.FirstOrDefault(i => i.Id == g.Id) is { } updated)
            ShowDetails(updated);
    }

    private List<GameEntry> library = new();

    // ---------- shelf rows ----------

    private const double ItemWidth = 84;
    private List<GameEntry> shown = new();
    private int perRow;

    /// <summary>Splits the games on the shelf into rows that fit the current width.</summary>
    private void RebuildRows(bool force)
    {
        var width = (Shelf.ActualWidth > 0 ? Shelf.ActualWidth : Width - 34) - 22; // scrollbar + borders
        var n = Math.Max(1, (int)(width / ItemWidth));
        if (!force && n == perRow) return;
        perRow = n;
        Shelf.ItemsSource = shown.Chunk(n).ToList();
    }

    private void Shelf_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) RebuildRows(force: false);
    }

    private void ApplyFilter()
    {
        IEnumerable<GameEntry> q = all;
        if (settings.ViewMode == "shortcuts") q = q.Where(g => g.Custom);
        else if (settings.InstalledOnly) q = q.Where(g => g.Installed);
        q = settings.SortBy switch
        {
            "recent" => q.OrderByDescending(g => g.LastActivity ?? DateTime.MinValue).ThenBy(g => g.Name),
            "playtime" => q.OrderByDescending(g => g.Playtime).ThenBy(g => g.Name),
            _ => q.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        var list = q.ToList();
        shown = list;
        RebuildRows(force: true);

        if (list.Count == 0)
        {
            ShowEmpty(settings.ViewMode == "shortcuts" ? "Nenhum atalho adicionado.\n\nArraste atalhos de jogos para cá."
                : settings.InstalledOnly ? "Nenhum jogo instalado encontrado." : "Biblioteca vazia.");
            ShowDetails(null);
        }
        else
        {
            EmptyTxt.Visibility = Visibility.Collapsed;
            ShowDetails(list[0]);
        }
    }

    private void ShowEmpty(string text)
    {
        EmptyTxt.Text = text;
        EmptyTxt.Visibility = Visibility.Visible;
    }

    private void ShowDetails(GameEntry? g)
    {
        if (g is null)
        {
            TitleTxt.Text = "Game Shelf";
            SubTxt.Text = "";
            CoverImg.Source = null;
            PlatformTxt.Text = GenreTxt.Text = DevTxt.Text = PlaytimeTxt.Text = LastTxt.Text = ScoreTxt.Text = "";
            DescTxt.Text = "";
            return;
        }
        TitleTxt.Text = g.Name;
        SubTxt.Text = string.Join("  •  ", new[] { g.Source, g.ReleaseYear?.ToString() }.Where(s => !string.IsNullOrEmpty(s)));
        CoverImg.Source = g.CoverImage;
        PlatformTxt.Text = Dash(g.PlatformText);
        GenreTxt.Text = Dash(g.GenreText);
        DevTxt.Text = Dash(g.DeveloperText);
        PlaytimeTxt.Text = g.PlaytimeText;
        LastTxt.Text = g.LastPlayedText;
        ScoreTxt.Text = g.ScoreText;
        DescTxt.Text = g.Description ?? "";
    }

    private static string Dash(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

    private void Item_MouseEnter(object sender, MouseEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is GameEntry g) ShowDetails(g);
    }

    private void Item_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // don't start window drag
        if (((FrameworkElement)sender).DataContext is GameEntry g) Launch(g);
    }

    private void MinBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Hide();
        if (!trayHintShown && tray != null)
        {
            trayHintShown = true;
            tray.ShowBalloonTip(2500, "Game Shelf", "Continua na bandeja. Clique com o botão direito para abrir um jogo.", Forms.ToolTipIcon.Info);
        }
    }

    private bool trayHintShown;

    private void Launch(GameEntry g)
    {
        try
        {
            var psi = g.Custom && g.Path != null
                ? new ProcessStartInfo(g.Path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(g.Path) ?? "" }
                : new ProcessStartInfo($"playnite://playnite/start/{g.Id}") { UseShellExecute = true };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Não foi possível iniciar o jogo:\n" + ex.Message, "Game Shelf");
        }
    }

    // ---------- watching the export ----------

    private void StartWatcher()
    {
        var dir = Path.GetDirectoryName(LibraryFile.Path)!;
        Directory.CreateDirectory(dir);
        watcher = new FileSystemWatcher(dir, "library.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };
        void Changed(object? _, FileSystemEventArgs __) =>
            Dispatcher.BeginInvoke(() => { reloadTimer.Stop(); reloadTimer.Start(); });
        watcher.Changed += Changed;
        watcher.Created += Changed;
        watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(() => { reloadTimer.Stop(); reloadTimer.Start(); });
    }

    // ---------- window behaviour ----------

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (settings.Locked || e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch { }
    }

    private static readonly IntPtr HWND_BOTTOM = new(1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
    private const uint SWP_NOZORDER = 0x4;
    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80;
    private const int WM_WINDOWPOSCHANGING = 0x46;

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

    private void OnSourceInitialized(object? s, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        // tool window: hidden from Alt+Tab
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        SendToBottom();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Keep the widget on the desktop layer: ignore z-order changes except our own.
        if (msg == WM_WINDOWPOSCHANGING && !settings.AlwaysOnTop && !lowering)
        {
            var flagsOffset = IntPtr.Size == 8 ? 32 : 24; // WINDOWPOS.flags
            var flags = Marshal.ReadInt32(lParam, flagsOffset);
            Marshal.WriteInt32(lParam, flagsOffset, flags | (int)SWP_NOZORDER);
        }
        return IntPtr.Zero;
    }

    private void SendToBottom()
    {
        if (settings.AlwaysOnTop) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        lowering = true;
        try { SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); }
        finally { lowering = false; }
    }

    private void ApplyLock()
    {
        ResizeMode = settings.Locked ? ResizeMode.NoResize : ResizeMode.CanResizeWithGrip;
        if (lockItem != null) lockItem.Checked = settings.Locked;
    }

    // ---------- tray ----------

    private void BuildTray()
    {
        var menu = new Forms.ContextMenuStrip { ImageScalingSize = new System.Drawing.Size(TrayIconSize, TrayIconSize) };
        menu.Opening += (_, _) => RebuildTrayGames(menu); // games first, then the options below
        menu.Items.Add("Mostrar / ocultar", null, (_, _) => ToggleVisible());
        menu.Items.Add("Recarregar biblioteca", null, (_, _) => LoadLibrary());
        menu.Items.Add(new Forms.ToolStripSeparator());

        collectionItem = new Forms.ToolStripMenuItem("Coleção do Playnite");
        collectionItem.Click += (_, _) => SetViewMode("collection");
        shortcutsItem = new Forms.ToolStripMenuItem("Somente meus atalhos");
        shortcutsItem.Click += (_, _) => SetViewMode("shortcuts");
        menu.Items.Add(collectionItem);
        menu.Items.Add(shortcutsItem);
        UpdateModeUi();
        menu.Items.Add(new Forms.ToolStripSeparator());

        var installedItem = new Forms.ToolStripMenuItem("Somente instalados") { Checked = settings.InstalledOnly, CheckOnClick = true };
        installedItem.Click += (_, _) => { settings.InstalledOnly = installedItem.Checked; settings.Save(); ApplyFilter(); };
        menu.Items.Add(installedItem);

        var sort = new Forms.ToolStripMenuItem("Ordenar por");
        void AddSort(string text, string key)
        {
            var it = new Forms.ToolStripMenuItem(text) { Checked = settings.SortBy == key };
            it.Click += (_, _) =>
            {
                settings.SortBy = key; settings.Save();
                foreach (Forms.ToolStripMenuItem o in sort.DropDownItems) o.Checked = o == it;
                ApplyFilter();
            };
            sort.DropDownItems.Add(it);
        }
        AddSort("Nome", "name");
        AddSort("Jogados recentemente", "recent");
        AddSort("Tempo de jogo", "playtime");
        menu.Items.Add(sort);

        menu.Items.Add(new Forms.ToolStripSeparator());
        var topmostItem = new Forms.ToolStripMenuItem("Sempre no topo") { Checked = settings.AlwaysOnTop, CheckOnClick = true };
        topmostItem.Click += (_, _) =>
        {
            settings.AlwaysOnTop = topmostItem.Checked; settings.Save();
            Topmost = settings.AlwaysOnTop;
            if (!settings.AlwaysOnTop) SendToBottom();
        };
        menu.Items.Add(topmostItem);

        lockItem = new Forms.ToolStripMenuItem("Travar posição e tamanho") { Checked = settings.Locked, CheckOnClick = true };
        lockItem.Click += (_, _) => { settings.Locked = lockItem.Checked; settings.Save(); ApplyLock(); };
        menu.Items.Add(lockItem);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => { tray!.Visible = false; Application.Current.Shutdown(); });

        tray = new Forms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "Game Shelf",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ToggleVisible(); };
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                // ask for the size the tray actually uses so it is picked from the icon's frames, not scaled
                return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            }
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }

    private const int TrayIconSize = 32;
    private const int FlatMenuLimit = 25; // beyond this the games are grouped by initial letter
    private readonly List<Forms.ToolStripItem> trayGameItems = new();
    private readonly Dictionary<string, System.Drawing.Image?> trayIcons = new();

    /// <summary>Puts the games currently on the shelf (same filter and order) at the top of the tray menu.</summary>
    private void RebuildTrayGames(Forms.ContextMenuStrip menu)
    {
        foreach (var it in trayGameItems) menu.Items.Remove(it);
        trayGameItems.Clear();

        var games = shown;
        var items = new List<Forms.ToolStripItem>();
        if (games.Count == 0)
        {
            items.Add(new Forms.ToolStripMenuItem("Nenhum jogo na prateleira") { Enabled = false });
        }
        else if (games.Count <= FlatMenuLimit)
        {
            items.AddRange(games.Select(GameMenuItem));
        }
        else
        {
            foreach (var grp in games.GroupBy(g => char.IsLetter(g.Name.FirstOrDefault()) ? char.ToUpperInvariant(g.Name[0]).ToString() : "#")
                         .OrderBy(g => g.Key == "#" ? "￿" : g.Key))
            {
                var letterGames = grp.ToList();
                var sub = new Forms.ToolStripMenuItem($"{grp.Key}   ({letterGames.Count})");
                ((Forms.ToolStripDropDownMenu)sub.DropDown).ImageScalingSize = new System.Drawing.Size(TrayIconSize, TrayIconSize);
                sub.DropDownItems.Add(new Forms.ToolStripMenuItem("…")); // placeholder so the arrow shows
                var built = false;
                sub.DropDownOpening += (_, _) =>
                {
                    // creating thousands of icons up front would stall the menu: build a letter only when opened
                    if (built) return;
                    built = true;
                    sub.DropDownItems.Clear();
                    sub.DropDownItems.AddRange(letterGames.Select(GameMenuItem).ToArray());
                };
                items.Add(sub);
            }
        }
        items.Add(new Forms.ToolStripSeparator());

        for (var i = 0; i < items.Count; i++) menu.Items.Insert(i, items[i]);
        trayGameItems.AddRange(items);
    }

    private Forms.ToolStripMenuItem GameMenuItem(GameEntry g) =>
        new(g.Name.Replace("&", "&&"), TrayIcon(g), (_, _) => Launch(g))
        {
            ImageScaling = Forms.ToolStripItemImageScaling.None
        };

    /// <summary>The game's icon as a 32x32 GDI+ image (aspect ratio kept), converted once and cached.</summary>
    private System.Drawing.Image? TrayIcon(GameEntry g)
    {
        if (trayIcons.TryGetValue(g.Id, out var cached)) return cached;
        System.Drawing.Image? result = null;
        try
        {
            if (g.IconImage is System.Windows.Media.Imaging.BitmapSource src)
            {
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
                using var ms = new MemoryStream();
                enc.Save(ms);
                ms.Position = 0;
                using var raw = new System.Drawing.Bitmap(ms);

                var scale = Math.Min((double)TrayIconSize / raw.Width, (double)TrayIconSize / raw.Height);
                var w = Math.Max(1, (int)Math.Round(raw.Width * scale));
                var h = Math.Max(1, (int)Math.Round(raw.Height * scale));
                var bmp = new System.Drawing.Bitmap(TrayIconSize, TrayIconSize);
                using var gfx = System.Drawing.Graphics.FromImage(bmp);
                gfx.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                gfx.DrawImage(raw, (TrayIconSize - w) / 2, (TrayIconSize - h) / 2, w, h);
                result = bmp;
            }
        }
        catch { /* no icon for this game: the item just shows its name */ }
        return trayIcons[g.Id] = result;
    }

    private void ToggleVisible()
    {
        if (IsVisible) Hide(); else { Show(); SendToBottom(); }
    }

    private void OnClosing(object? s, System.ComponentModel.CancelEventArgs e)
    {
        settings.Left = Left; settings.Top = Top;
        settings.Width = Width; settings.Height = Height;
        settings.Save();
        watcher?.Dispose();
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
    }
}
