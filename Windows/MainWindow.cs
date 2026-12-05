using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CueScreens;

/// Colors and small controls, from the Mac app's Signal design tokens (Sources/CueScreens/UI/Style.swift).
public static class Ui
{
    public static SolidColorBrush B(string hex) => RGBA.Hex(hex)!.Brush;
    public static readonly Brush Bg = B("#121212"), Surface = B("#1C1C1C"), Header = B("#262626"), Chrome = B("#232323"), Raised = B("#2E2E2E"),
        Line = B("#333333"), Ink = B("#E6E7E8"), Muted = B("#ABABAB"), Subtle = B("#8A8A8A"), Accent = B("#CAE7F9"), AccentSoft = B("#2B3A45"),
        OnAction = B("#121212"), Warning = B("#F2B84B"), Danger = B("#FF6B5E"), Program = B("#EF4136"), Preview = B("#4FD8C4");
    public static readonly FontFamily Font = new("Figtree, Segoe UI");

    public static TextBlock Text(string s, double size = 13, Brush? color = null, FontWeight? weight = null) => new()
    {
        Text = s, FontSize = size, Foreground = color ?? Ink, FontWeight = weight ?? FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    public static TextBlock Caps(string s, Brush? color = null) => Text(s.ToUpper(CultureInfo.CurrentCulture), 11, color ?? Subtle, FontWeights.Bold);

    public static Button Button(string s, Action click, string? tip = null, bool primary = false)
    {
        var b = new Button
        {
            Content = s, Padding = new(10, 4, 10, 4), Margin = new(0, 0, 4, 0), FontSize = 12, FontWeight = FontWeights.SemiBold, ToolTip = tip,
            Background = primary ? Accent : Raised, Foreground = primary ? OnAction : Ink, BorderBrush = Line, Focusable = false, VerticalAlignment = VerticalAlignment.Center,
        };
        b.Click += (_, _) => click();
        return b;
    }
    public static StackPanel Row(params UIElement[] items) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, items);
    public static StackPanel Column(params UIElement[] items) => Fill(new StackPanel(), items);
    static StackPanel Fill(StackPanel p, UIElement[] items) { foreach (var i in items) p.Children.Add(i); return p; }
    public static ScrollViewer Scroll(UIElement e) => new() { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    public static MenuItem Item(string s, Action click) { var m = new MenuItem { Header = s }; m.Click += (_, _) => click(); return m; }
    public static T Dock<T>(T e, Dock d) where T : UIElement { DockPanel.SetDock(e, d); return e; }
    public static T At<T>(T e, int column, int row = 0) where T : UIElement { Grid.SetColumn(e, column); Grid.SetRow(e, row); return e; }
}

/// The operator window: service and library on the left, monitors and slides in the middle, tools on the right, media below.
public class MainWindow : Window
{
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;

    bool editing, library;
    Guid? playlistID, presentationID;
    int? itemIndex;
    string search = "";
    double thumb = 220;

    readonly StackPanel left = new(), slides = new() { Margin = new(14) }, tools = new() { Margin = new(14) };
    readonly StackPanel strip = new() { Orientation = Orientation.Horizontal, Margin = new(8, 6, 8, 6) };
    readonly WrapPanel bin = new() { Margin = new(10, 4, 10, 8) };
    readonly DockPanel toolbar = new() { Background = Ui.Chrome, Height = 48 };
    readonly Border nextHost = new() { Background = Brushes.Black }, programHost = new() { Background = Brushes.Black, BorderThickness = new(1.5) };
    Button update = null!;
    readonly TextBlock programText = Ui.Text("", 12, Ui.Muted), nextText = Ui.Text("", 12, Ui.Muted), clock = Ui.Text("", 13, Ui.Muted), status = Ui.Text("", 12, Ui.Warning);
    readonly ScrollViewer slideScroll;
    readonly List<(Guid Presentation, int Index, int? Item, Border Frame)> thumbs = [];
    readonly List<Action> liveUpdates = [], tickUpdates = [];
    Guid? programScreen;
    (Guid?, int) scrolledTo;
    bool rebuildPending;
    readonly Grid columns;
    readonly List<GridSplitter> splitters = [];
    readonly GridLength[] widths = new GridLength[3];
    FrameworkElement monitorsPart = null!, dockPart = null!, stripPart = null!;
    SlideEditor? editor;

    public MainWindow()
    {
        Title = App.Title;
        Width = 1500; Height = 900; MinWidth = 1000; MinHeight = 600;
        Background = Ui.Bg; Foreground = Ui.Ink; FontFamily = Ui.Font; FontSize = 13;
        playlistID = Lib.CurrentPlaylist?.Id;
        Focus(playlistID, Lib.CurrentPlaylist?.Items.FindIndex(i => i.PresentationID != null && Lib.Presentation(i.PresentationID)?.Kind != "announcement"));

        slideScroll = Ui.Scroll(slides);
        var root = new Grid { Background = Ui.Bg };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new());
        root.Children.Add(toolbar);
        columns = Ui.At(new Grid(), 0, 1);
        columns.ColumnDefinitions.Add(new() { Width = new(260), MinWidth = 180 });
        columns.ColumnDefinitions.Add(new() { MinWidth = 420 });
        columns.ColumnDefinitions.Add(new() { Width = new(300), MinWidth = 220 });
        columns.Children.Add(new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new(0, 1, 1, 0), Child = Ui.Scroll(left) });
        columns.Children.Add(Ui.At(Middle(), 1));
        columns.Children.Add(Ui.At(new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new(1, 1, 0, 0), Child = Ui.Scroll(tools) }, 2));
        foreach (int c in new[] { 0, 1 })
        {
            splitters.Add(Ui.At(new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent, Focusable = false }, c));
            columns.Children.Add(splitters[c]);
        }
        root.Children.Add(columns);
        Content = root;

        Lib.Changed += Rebuild;
        Now.Changed += RefreshLive;
        Now.Tick += OnTick;
        Closed += (_, _) => { Lib.Changed -= Rebuild; Now.Changed -= RefreshLive; Now.Tick -= OnTick; };
        PreviewKeyDown += OnKey;
        Closing += (_, _) => editor?.Finish();
        BuildAll();
    }

    DockPanel Middle()
    {
        var monitors = new UniformGrid { Columns = 2, Height = 250, Background = Ui.Surface };
        UIElement Monitor(string title, Brush color, TextBlock detail, Border host)
        {
            var d = new DockPanel { Margin = new(8, 8, 8, 10) };
            detail.Margin = new(8, 0, 0, 0);
            d.Children.Add(Ui.Dock(Ui.Row(Ui.Caps(title, color), detail), Dock.Top));
            host.Margin = new(0, 6, 0, 0);
            host.Width = 1920 / 9.6; host.Height = 1080 / 9.6;
            d.Children.Add(new Viewbox { Child = host });
            return d;
        }
        monitors.Children.Add(Monitor("Program", Ui.Program, programText, programHost));
        monitors.Children.Add(Monitor("Next", Ui.Preview, nextText, nextHost));

        var size = new Slider { Minimum = 140, Maximum = 420, Value = thumb, Width = 140, Focusable = false, ToolTip = "Slide size", VerticalAlignment = VerticalAlignment.Center };
        size.ValueChanged += (_, e) => { thumb = e.NewValue; foreach (var t in thumbs) SizeThumb(t.Frame); };
        var foot = new DockPanel { Background = Ui.Surface, Height = 30, LastChildFill = true };
        foot.Children.Add(Ui.Dock(size, Dock.Right));
        update = Ui.Button("Update", () => _ = UpdateNow(), null, primary: true);
        foot.Children.Add(Ui.Dock(update, Dock.Right));
        update.Visibility = Visibility.Collapsed; update.Margin = new(0, 2, 10, 2);
        Updates.Shared.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            if (Updates.Shared.Found is not { } o) { update.Visibility = Visibility.Collapsed; return; }
            update.Content = $"Update to {o.Version}";
            update.ToolTip = $"{App.Title} {o.Version} is ready ({o.Size >> 20} MB). This copy is {Updates.Mine}.";
            update.Visibility = Visibility.Visible;
        });
        status.Margin = new(12, 0, 0, 0);
        foot.Children.Add(status);

        var binHead = new DockPanel { Background = Ui.Header, Height = 32 };
        binHead.Children.Add(Ui.Dock(Ui.Row(
            Ui.Button("Add media…", AddMedia, "Pictures, videos and music"), Ui.Button("Pause", () => Now.Perform("pauseMedia")),
            Ui.Button("Play", () => Now.Perform("resumeMedia")), Ui.Button("Stop music", () => Now.Perform("stopAudio")),
            Ui.Button("Music…", () => EditMusic(), "Music playlists, for before and after the service")), Dock.Right));
        var mediaTitle = Ui.Caps("Media");
        mediaTitle.Margin = new(14, 0, 0, 0);
        binHead.Children.Add(Ui.Dock(mediaTitle, Dock.Left));
        music.Margin = new(16, 0, 8, 0); music.VerticalAlignment = VerticalAlignment.Center;
        binHead.Children.Add(music);
        var dock = new DockPanel { Height = 150, Background = Ui.Surface };
        dock.Children.Add(Ui.Dock(binHead, Dock.Top));
        dock.Children.Add(Ui.Scroll(bin));

        var stripScroll = new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var m = new DockPanel();
        m.Children.Add(Ui.Dock(monitors, Dock.Top));
        (monitorsPart, dockPart, stripPart) = (monitors, dock, new Border { Background = Ui.Surface, Child = stripScroll });
        foreach (var e in new UIElement[] { dock, stripPart, foot }) m.Children.Add(Ui.Dock(e, Dock.Bottom));
        m.Children.Add(slideScroll);
        return m;
    }

    // Show mode, as the church sets it up. Edit leaves everything open.

    string Gate(string part) => editing ? "open" : ShowMode.State(part);
    T Gated<T>(string part, T e) where T : UIElement
    {
        e.Visibility = Gate(part) == "hidden" ? Visibility.Collapsed : Visibility.Visible;
        e.IsEnabled = Gate(part) == "open";
        return e;
    }
    bool Allows(string part)
    {
        if (Gate(part) == "open") return true;
        System.Media.SystemSounds.Beep.Play();
        status.Text = $"{ShowMode.Parts.First(p => p.Key == part).Title}: turned off in Show mode";
        return false;
    }

    void ShowColumn(int c, bool show, double min)
    {
        var d = columns.ColumnDefinitions[c];
        if (show == d.MinWidth > 0) return;
        if (!show) widths[c] = d.Width;
        d.MinWidth = show ? min : 0;
        d.Width = show ? widths[c] : new(0);
        splitters[c == 0 ? 0 : 1].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    void ApplyShowMode()
    {
        bool service = Gate("serviceTab") == "open", lib = Gate("libraryTab") == "open";
        if (library != lib && service != lib) library = lib;            // only one of them shows
        if (!service && !lib) library = false;
        ShowColumn(0, service || lib, 180);
        ShowColumn(2, new[] { "macros", "timers", "messages", "overlays", "stage" }.Any(p => Gate(p) != "hidden"), 220);
        Gated("monitors", monitorsPart); Gated("bottomDock", dockPart); Gated("bottomDock", stripPart);
    }

    ShowModeWindow? showModeWindow;
    /// Show mode while it is open, then back to Edit.
    void CustomizeShow()
    {
        CloseEditor();
        editing = false;
        showModeWindow = new() { Owner = this };
        showModeWindow.Closed += (_, _) => { showModeWindow = null; editing = true; BuildAll(); };
        showModeWindow.Show();
        BuildAll();
    }

    // Building. An edit rebuilds the lists; a live change only recolors them.

    void Rebuild()
    {
        if (rebuildPending) return;
        rebuildPending = true;
        Dispatcher.BeginInvoke(() => { rebuildPending = false; BuildAll(); }, DispatcherPriority.Loaded);
    }

    void BuildAll()
    {
        liveUpdates.Clear(); tickUpdates.Clear(); thumbs.Clear();
        if (Lib.Playlist(playlistID) == null) playlistID = Lib.CurrentPlaylist?.Id;
        if (editor != null && (!editing || !editor.Refresh())) CloseEditor();
        ApplyShowMode();
        BuildToolbar(); BuildLeft(); if (editor == null) BuildSlides(); BuildStrip();
        // Whoever is typing a message goes on typing: without the box, a space would be Next.
        var typing = Keyboard.FocusedElement as TextBox;
        BuildTools(); BuildBin();
        if (typing?.Tag is { } key)
        {
            tools.UpdateLayout();
            if (tools.Children.OfType<Panel>().SelectMany(p => p.Children.OfType<TextBox>()).FirstOrDefault(t => key.Equals(t.Tag)) is { } again) { again.Focus(); again.Select(typing.SelectionStart, typing.SelectionLength); }
        }
        var main = Lib.Show.Screens.FirstOrDefault(s => s.Role == "audience" && s.Enabled);
        if (main?.Id != programScreen || programHost.Child == null)
        {
            programScreen = main?.Id;
            programHost.Child = main == null ? null : new ScreenView(main.Id);
        }
        RefreshLive();
    }

    void BuildToolbar()
    {
        toolbar.Children.Clear();
        var name = Ui.Text("HCOG PRESENTER", 13, Ui.Ink, FontWeights.Bold);
        name.Margin = new(16, 0, 14, 0);
        var look = new ComboBox { ItemsSource = Lib.Show.Looks, DisplayMemberPath = "Name", SelectedItem = Lib.CurrentLook, Width = 140, Margin = new(8, 0, 0, 0), Focusable = false, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Look: what every screen shows right now" };
        look.SelectionChanged += (_, _) => { if (look.SelectedItem is Look l && l.Id != Lib.Show.LookID) Now.Perform(SwiftEnum.Of("setLook", l.Id)); };
        toolbar.Children.Add(Ui.Dock(Ui.Row(name, Tab("Show", !editing, () => editing = false), Tab("Edit", editing, () => { showModeWindow?.Close(); editing = true; }), Gated("lookMenu", look)), Dock.Left));

        var outputs = new CheckBox { Content = "Outputs", IsChecked = Now.ShowScreens, Foreground = Ui.Ink, Focusable = false, ToolTip = "Show or hide every output (Ctrl+1)", VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 8, 0) };
        outputs.Click += (_, _) => Now.SetShowScreens(outputs.IsChecked == true);
        liveUpdates.Add(() => outputs.IsChecked = Now.ShowScreens);
        clock.Margin = new(4, 0, 16, 0); clock.Width = 66;
        (clock.Parent as Panel)?.Children.Remove(clock);
        toolbar.Children.Add(Ui.Dock(Ui.Row(Gated("screensButton", Ui.Row(Ui.Button("Screens…", () => Dialogs.Screens(this), "Choose which display each screen uses, and what it shows"),
            Ui.Button("Themes…", () => Dialogs.Themes(this)), Ui.Button("Remote…", () => Dialogs.Remote(this), "Control the slides from a phone, another computer or other equipment"))), Gated("outputsSwitch", outputs), clock), Dock.Right));

        var clear = Ui.Row(Ui.Button("Clear all", () => Now.Perform("clearAll"), "Everything off every screen (F1)"));
        var layers = Gated("layerClears", Ui.Row());
        foreach (var (t, l) in new[] { ("Slide", "slide"), ("Media", "media"), ("Announce", "announcements") })
            layers.Children.Add(Ui.Button(t, () => Now.Perform(SwiftEnum.Of("clear", l)), $"Clear {t.ToLower()}"));
        if (Lib.Show.Logo != null) clear.Children.Add(Ui.Button("Logo", () => Now.Perform("clearToLogo"), "Clear to the logo"));
        clear.Children.Insert(1, layers);
        clear.Margin = new(12, 0, 0, 0);
        var middle = Ui.Row(Ui.Button("◀", () => Now.Perform("previous"), "Previous slide (left arrow)"),
            Ui.Button("NEXT  ▶", () => Now.Perform("next"), "Next slide (space)", true), Ui.Button("▶▶", () => Now.Perform("nextItem"), "Next playlist item (Ctrl+down)"), clear);
        middle.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.Children.Add(middle);
    }

    Button Tab(string title, bool on, Action pick)
    {
        var b = Ui.Button(title, () => { pick(); BuildAll(); });
        b.Background = on ? Ui.AccentSoft : Brushes.Transparent;
        b.Foreground = on ? Ui.Accent : Ui.Muted;
        b.BorderThickness = new(0);
        return b;
    }

    void BuildLeft()
    {
        left.Children.Clear();
        var tabs = Ui.Row(Gated("serviceTab", Tab("Service", !library, () => library = false)), Gated("libraryTab", Tab("Library", library, () => library = true)));
        tabs.Margin = new(10, 8, 10, 8);
        left.Children.Add(tabs);
        if (library) BuildLibrary(); else BuildService();
    }

    Border LeftRow(string text, bool selected, Action click, Action? twice = null, Brush? color = null, double indent = 14)
    {
        var b = new Border { Padding = new(indent, 6, 8, 6), Background = selected ? Ui.AccentSoft : Brushes.Transparent, Child = Ui.Text(text, 13, color ?? Ui.Ink), Cursor = Cursors.Hand };
        b.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && twice != null) twice(); else click(); };
        return b;
    }

    void BuildService()
    {
        var pick = new ComboBox { ItemsSource = Lib.Show.Playlists.AsEnumerable().Reverse().ToList(), DisplayMemberPath = "Name", SelectedItem = Lib.Playlist(playlistID), Margin = new(10, 0, 10, 8), Focusable = false };
        pick.SelectionChanged += (_, _) => { if (pick.SelectedItem is Playlist p && p.Id != playlistID) { Focus(p.Id, null); presentationID = null; BuildAll(); } };
        left.Children.Add(Gated("switchPlaylist", pick));
        if (editing)
        {
            var row = new WrapPanel { Margin = new(10, 0, 6, 8) };
            row.Children.Add(Ui.Button("New service", () =>
            {
                if (Dialogs.Ask(this, "New service", "Name", $"Sunday {DateTime.Today.AddDays((7 - (int)DateTime.Today.DayOfWeek) % 7):MMMM d}") is not { } n) return;
                var pl = new Playlist { Name = n, Date = DateTime.Today.AddDays((7 - (int)DateTime.Today.DayOfWeek) % 7).AddHours(10) };
                Lib.EditShow(s => s.Playlists.Add(pl));
                Focus(pl.Id, null);
            }));
            row.Children.Add(Ui.Button("Add header", () =>
            {
                if (Lib.Playlist(playlistID) is { } pl && Dialogs.Ask(this, "Add header", "Name", "Worship") is { } n)
                    Lib.EditShow(_ => pl.Items.Add(new() { Kind = SwiftEnum.Of("header", n) }));
            }));
            left.Children.Add(row);
        }
        if (Lib.Playlist(playlistID) is not { } list) return;
        for (int k = 0; k < list.Items.Count; k++)
        {
            int i = k;
            var it = list.Items[i];
            var row = it.Kind.Case switch
            {
                "header" => LeftRow(it.Kind.Str().ToUpper(CultureInfo.CurrentCulture), false, () => { }, null, Ui.Subtle, 10),
                "placeholder" => LeftRow(it.Kind.Str(), false, () => { }, null, Ui.Subtle),
                "media" => LeftRow("▶ " + it.Kind.As<MediaRef>()?.Name, false, () => Fire(list, i, 0)),
                _ => LeftRow(Lib.Presentation(it.PresentationID)?.Name ?? "Missing", i == itemIndex, () => Open(list, i), () => Fire(list, i, 0)),
            };
            if (it.PresentationID != null)
                liveUpdates.Add(() => ((TextBlock)row.Child).Foreground = Now.Slide?.PlaylistID == list.Id && Now.Slide.ItemIndex == i ? Ui.Program : Ui.Ink);
            if (editing)
            {
                void Move(int by) { if (i + by >= 0 && i + by < list.Items.Count) Lib.EditShow(_ => { list.Items.RemoveAt(i); list.Items.Insert(i + by, it); }); }
                row.ContextMenu = new() { Items = { Ui.Item("Move up", () => Move(-1)), Ui.Item("Move down", () => Move(1)), Ui.Item("Remove from service", () => Lib.EditShow(_ => list.Items.Remove(it))) } };
            }
            left.Children.Add(row);
        }
        if (editing) left.Children.Add(new TextBlock { Text = "Right-click an item to move or remove it. Add songs from the Library.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Subtle, FontSize = 11, Margin = new(14, 10, 10, 10) });
    }

    void BuildLibrary()
    {
        var box = new TextBox { Text = search, Margin = new(10, 0, 10, 8), ToolTip = "Search names and words" };
        var list = new StackPanel();
        box.TextChanged += (_, _) => { search = box.Text; FillLibrary(list); };
        left.Children.Add(box);
        var add = new WrapPanel { Margin = new(10, 0, 6, 8) };
        add.Children.Add(Ui.Button("New song", () => Dialogs.NewSong(this), "Paste lyrics (Ctrl+Shift+N)"));
        add.Children.Add(Ui.Button("Scripture", () => Dialogs.Scripture(this), "Look up a passage (Ctrl+Shift+B)"));
        add.Children.Add(Ui.Button("Import", () => Dialogs.Import(this), "Bring in presentations saved from ProPresenter"));
        left.Children.Add(Gated("editLibrary", add));
        left.Children.Add(list);
        FillLibrary(list);
    }

    void FillLibrary(StackPanel list)
    {
        list.Children.Clear();
        bool Match(Presentation p) => search.Trim() == "" || p.Name.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || p.Groups.SelectMany(g => g.Slides).Any(s => s.PlainText.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        foreach (var (kind, title) in new[] { ("song", "Songs"), ("message", "Messages"), ("announcement", "Announcements"), ("scripture", "Scripture"), ("other", "Other") })
        {
            var ps = Lib.Presentations.Where(p => p.Kind == kind && Match(p)).ToList();
            if (ps.Count == 0) continue;
            list.Children.Add(LeftRow(title.ToUpper(CultureInfo.CurrentCulture), false, () => { }, null, Ui.Subtle, 10));
            foreach (var p in ps)
            {
                var row = LeftRow(p.Name, p.Id == presentationID, () => OpenAlone(p));
                row.ContextMenu = new();
                row.ContextMenu.Items.Add(Gated("editPlaylist", Ui.Item("Add to service", () => AddToService(p))));
                row.ContextMenu.Items.Add(Gated("editLibrary", Ui.Item("Rename…", () => { if (Dialogs.Ask(this, "Rename", "Name", p.Name) is { } n) Lib.Edit(p, () => p.Name = n); })));
                row.ContextMenu.Items.Add(Gated("editLibrary", Ui.Item("Delete", () =>
                {
                    if (MessageBox.Show(this, $"Delete \"{p.Name}\"? It also comes out of every service. Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) == MessageBoxResult.OK) Lib.Delete(p);
                })));
                list.Children.Add(row);
            }
        }
    }

    void AddToService(Presentation p)
    {
        if (Lib.Playlist(playlistID) is { } pl) Lib.EditShow(_ => pl.Items.Add(new() { Kind = SwiftEnum.Of("presentation", p.Id) }));
    }

    // What is open

    void Focus(Guid? playlist, int? item)
    {
        playlistID = playlist;
        itemIndex = item is >= 0 ? item : null;
        presentationID = Lib.Playlist(playlist)?.Items.ElementAtOrDefault(itemIndex ?? -1)?.PresentationID ?? presentationID;
        Now.FocusPlaylist = playlistID; Now.FocusItem = itemIndex; Now.FocusPresentation = presentationID;
    }
    void Open(Playlist pl, int i)
    {
        CloseEditor();
        Focus(pl.Id, i);
        BuildAll();
        ScrollTo(thumbs.FirstOrDefault(t => t.Item == i).Frame);
    }
    void OpenAlone(Presentation p)
    {
        CloseEditor();
        presentationID = p.Id; itemIndex = null;
        Now.FocusPresentation = p.Id; Now.FocusItem = null; Now.FocusPlaylist = null;
        BuildAll();
    }
    public void OpenNew(Presentation p) { library = true; OpenAlone(p); }
    void Fire(Playlist pl, int item, int slide)
    {
        if (!Allows("fireSlides")) return;
        if (pl.Items[item].PresentationID != null) Focus(pl.Id, item);
        Now.Perform(new SwiftEnum("triggerPlaylistItem", new() { ["playlist"] = pl.Id.ToString(), ["item"] = item, ["slide"] = slide }));
    }
    public SlideEditor EditSlide(Presentation p, Slide s)
    {
        CloseEditor();
        editor = new(p.Id, s.Id, () => { CloseEditor(); BuildAll(); });
        Grid.SetColumn(editor, 1);
        Grid.SetColumnSpan(editor, 2);
        columns.Children.Add(editor);
        editor.ShowLive();
        editor.Canvas.Focus();
        return editor;
    }
    void CloseEditor()
    {
        if (editor is not { } e) return;
        editor = null;
        e.Finish();
        columns.Children.Remove(e);
    }
    void ScrollTo(FrameworkElement? e) { if (e != null) Dispatcher.BeginInvoke(() => e.BringIntoView(), DispatcherPriority.Background); }

    // Slides

    void BuildSlides()
    {
        slides.Children.Clear();
        // A service shows every item's slides in one scroll; the library, the one that's open.
        if (!library && Lib.Playlist(playlistID) is { } pl)
        {
            for (int i = 0; i < pl.Items.Count; i++)
                if (Lib.Presentation(pl.Items[i].PresentationID) is { } p) Section(p, pl, i);
        }
        else if (Lib.Presentation(presentationID) is { } p) Section(p, null, null);
        if (slides.Children.Count == 0)
            slides.Children.Add(new TextBlock { Text = "Choose a presentation from the library or a service.", Foreground = Ui.Muted, Margin = new(0, 80, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
    }

    void Section(Presentation p, Playlist? pl, int? item)
    {
        var head = Ui.Row(Ui.Text(p.Name, 16, Ui.Ink, FontWeights.SemiBold));
        head.Margin = new(0, 10, 0, 6);
        if (editing)
        {
            var theme = new ComboBox { Margin = new(14, 0, 0, 0), Width = 170, Focusable = false, ToolTip = "Theme" };
            theme.Items.Add("Theme for its type");
            foreach (var t in Lib.Show.Themes) theme.Items.Add(t.Name);
            theme.SelectedIndex = Lib.Show.Themes.FindIndex(t => t.Id == p.ThemeID) + 1;
            theme.SelectionChanged += (_, _) => Lib.Edit(p, () => p.ThemeID = theme.SelectedIndex <= 0 ? null : Lib.Show.Themes[theme.SelectedIndex - 1].Id);
            head.Children.Add(theme);
        }
        slides.Children.Add(head);
        var wrap = new WrapPanel();
        var look = Lib.ThemeFor(p);
        foreach (var ps in p.Ordered()) wrap.Children.Add(Thumb(p, ps, look, pl, item));
        slides.Children.Add(wrap);
    }

    void SizeThumb(Border b) { b.Width = thumb; ((FrameworkElement)((Panel)b.Child).Children[0]).Height = (thumb - 4) * 9 / 16; }

    Border Thumb(Presentation p, PlaySlide ps, Theme theme, Playlist? pl, int? item)
    {
        var s = ps.Slide;
        var label = Ui.Text($"{ps.Index + 1}   {ps.Group.Name}{(s.Label != "" && s.Label != ps.Group.Name ? "  ·  " + s.Label : "")}{(s.Actions.Count > 0 ? "   ⚡" : "")}", 11, Ui.OnAction, FontWeights.SemiBold);
        var bar = new Border { Background = ps.Group.Color.Brush, Padding = new(6, 2, 6, 2), Child = label };
        var picture = new Border { Background = Brushes.Black, Child = CanvasView.Of(s, theme, true, true) };
        var b = new Border
        {
            BorderThickness = new(2), BorderBrush = Ui.Line, Margin = new(0, 0, 10, 10), Child = Ui.Column(picture, bar), Cursor = Cursors.Hand, Opacity = s.Enabled ? 1 : 0.35,
            ToolTip = s.Notes == "" && s.Actions.Count == 0 ? null : string.Join(Environment.NewLine + Environment.NewLine, new[] { s.Notes, Steps.Summary(s.Actions) }.Where(t => !string.IsNullOrEmpty(t))),
        };
        SizeThumb(b);
        void Go()
        {
            if (pl != null) { Fire(pl, item!.Value, ps.Index); return; }
            if (Allows("fireSlides")) Now.Trigger(new(p.Id, ps.Index));
        }
        // Show fires on a click. Edit needs a double-click to open the slide, so editing never changes the screens.
        b.MouseLeftButtonDown += (_, e) => { if (!editing) Go(); else if (e.ClickCount == 2) EditSlide(p, s); };
        if (editing) b.ContextMenu = SlideMenu(p, ps, Go);
        thumbs.Add((p.Id, ps.Index, item, b));
        return b;
    }

    ContextMenu SlideMenu(Presentation p, PlaySlide ps, Action go)
    {
        var (s, g) = (ps.Slide, ps.Group);
        void Edit(Action a) => Lib.Edit(p, a);
        void Move(int by)
        {
            int i = g.Slides.IndexOf(s);
            if (i + by >= 0 && i + by < g.Slides.Count) Edit(() => { g.Slides.RemoveAt(i); g.Slides.Insert(i + by, s); });
        }
        var m = new ContextMenu();
        foreach (var (title, act) in new (string, Action)[]
        {
            ("Put on screen now", go), ("Edit slide", () => EditSlide(p, s)), ("Edit as text…", () => Dialogs.EditAsText(this, p)),
            ("Add a slide after", () => Edit(() => g.Slides.Insert(g.Slides.IndexOf(s) + 1, Slide.Of("New slide")))),
            ("Duplicate", () => Edit(() =>
            {
                var c = Json.Copy(s);
                c.Id = Guid.NewGuid();
                foreach (var e in c.Elements) e.Id = Guid.NewGuid();
                g.Slides.Insert(g.Slides.IndexOf(s) + 1, c);
            })),
            ("Move earlier", () => Move(-1)), ("Move later", () => Move(1)),
            (s.Enabled ? "Skip this slide" : "Stop skipping", () => Edit(() => s.Enabled = !s.Enabled)),
            ("Background picture or video…", () => { if (PickMedia() is { } r) Edit(() => s.Media = r); }),
            ("Remove background", () => Edit(() => s.Media = null)),
            ("Delete", () => Edit(() => g.Slides.Remove(s))),
        }) m.Items.Add(Ui.Item(title, act));
        return m;
    }

    MediaRef? PickMedia()
    {
        var d = new OpenFileDialog { Filter = MediaRef.FileFilter };
        return d.ShowDialog(this) == true ? MediaRef.From(d.FileName) : null;
    }

    // Service strip and media

    void BuildStrip()
    {
        strip.Children.Clear();
        if (Lib.Playlist(playlistID) is not { } pl) return;
        for (int k = 0; k < pl.Items.Count; k++)
        {
            int i = k;
            var it = pl.Items[i];
            if (it.Kind.Case == "header") { var h = Ui.Caps(it.Kind.Str()); h.Margin = new(8, 0, 8, 0); strip.Children.Add(h); continue; }
            if (Lib.Presentation(it.PresentationID) is not { } p) continue;
            var t = Ui.Text(p.Name, 12);
            var b = new Border { Child = t, Padding = new(10, 5, 10, 5), Margin = new(0, 0, 6, 0), CornerRadius = new(4), BorderThickness = new(1), Cursor = Cursors.Hand, ToolTip = "Click to open. Double-click to start it." };
            b.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Fire(pl, i, 0); else Open(pl, i); };
            int count = p.Ordered().Count;
            liveUpdates.Add(() =>
            {
                bool live = Now.Slide?.PlaylistID == pl.Id && Now.Slide.ItemIndex == i;
                b.Background = live ? Ui.B("#EF41362E") : Ui.Raised;
                b.BorderBrush = live ? Ui.Program : i == itemIndex ? Ui.Accent : Brushes.Transparent;
                t.Text = live ? $"{p.Name}  {Now.Slide!.Index + 1}/{count}" : p.Name;
            });
            strip.Children.Add(b);
        }
    }

    /// Downloads the new version, then the installer replaces this copy while it is closed and opens the new one.
    async Task UpdateNow()
    {
        if (Updates.Shared.Found is not { } o || !update.IsEnabled) return;
        var notes = o.Notes.Trim() != "" ? $"\n\nWhat's new:\n{o.Notes.Trim()}" : "";
        if (MessageBox.Show(this, $"{App.Title} {o.Version} is ready. This copy is {Updates.Mine}.{notes}\n\nUpdate now? {App.Title} closes, updates and opens again. Songs, services and settings stay as they are.",
            App.Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (Live.Shared.Slide != null && Outputs.AnyOpen && MessageBox.Show(this, "A slide is on screen. Update anyway and take the screens down?", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        update.IsEnabled = false;
        try
        {
            var setup = await Updates.Download(o, Updates.Folder, new Progress<int>(p => update.Content = $"Downloading {p}%"));
            Updates.Install(setup);
            Outputs.Stop(); Outputs.CloseAll();
            Application.Current.Shutdown();
        }
        catch (Exception e) when (e is System.IO.IOException or System.Net.Http.HttpRequestException or TaskCanceledException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, e is System.Net.Http.HttpRequestException or TaskCanceledException ? "The update couldn't be downloaded. Check the internet and try again." : e.Message, App.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            update.Content = $"Update to {o.Version}";
            update.IsEnabled = true;
        }
    }

    void AddMedia()
    {
        var d = new OpenFileDialog { Filter = MediaRef.FileFilter, Multiselect = true };
        if (d.ShowDialog(this) != true) return;
        var refs = d.FileNames.Select(MediaRef.From).OfType<MediaRef>().ToList();
        if (refs.Count > 0) Lib.EditShow(s => s.Media.AddRange(refs));
    }

    void BuildBin()
    {
        bin.Children.Clear();
        foreach (var p in Lib.Show.AudioPlaylists)
        {
            var count = Ui.Text(p.Tracks.Count == 1 ? "1 song" : $"{p.Tracks.Count} songs", 11, Ui.Muted);
            var name = Ui.Text("♪ " + p.Name, 13, Ui.Ink, FontWeights.SemiBold);
            name.MaxWidth = 104;
            var words = Ui.Column(name, count);
            words.VerticalAlignment = VerticalAlignment.Center; words.Margin = new(8, 0, 8, 0);
            var b = new Border { Child = new Border { Background = Ui.Raised, Width = 120, Height = 67, Child = words }, Margin = new(0, 0, 8, 6), BorderThickness = new(2), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Click to play this playlist" };
            b.MouseLeftButtonDown += (_, _) => Now.Perform(SwiftEnum.Of("playAudioPlaylist", p.Id));
            b.ContextMenu = new() { Items = { Ui.Item("Next song", () => Now.Perform("nextTrack")), Ui.Item("Edit…", () => EditMusic(p.Id)) } };
            liveUpdates.Add(() => b.BorderBrush = Now.MusicPlaylist == p.Id ? Ui.Program : Brushes.Transparent);
            bin.Children.Add(b);
        }
        foreach (var m in Lib.Show.Media)
        {
            var pic = new MediaView(m, null) { Width = 120, Height = 67 };
            var t = Ui.Text((m.Kind == "audio" ? "♪ " : "") + m.Name, 11, Ui.Muted);
            t.MaxWidth = 120;
            var b = new Border { Child = Ui.Column(new Border { Background = Ui.Raised, Child = pic }, t), Margin = new(0, 0, 8, 6), BorderThickness = new(2), Cursor = Cursors.Hand, ToolTip = "Click to play" };
            b.MouseLeftButtonDown += (_, _) => Now.Perform(SwiftEnum.Of("playMedia", m));
            b.ContextMenu = new() { Items = {
                Ui.Item("Use as the logo", () => Lib.EditShow(s => s.Logo = Json.Copy(m))),
                Ui.Item("Remove from the media list", () => Lib.EditShow(s => s.Media.RemoveAll(x => x.Id == m.Id))) } };
            liveUpdates.Add(() => b.BorderBrush = m.ShowsSame(Now.Media?.Ref) || m.ShowsSame(Now.Audio?.Ref) ? Ui.Program : Brushes.Transparent);
            bin.Children.Add(b);
        }
        if (bin.Children.Count == 0) bin.Children.Add(Ui.Text("Add pictures, videos and music, then click one to play it.", 12, Ui.Subtle));
    }

    // Tools

    readonly TextBlock music = Ui.Text("", 12, Ui.Muted);
    MacroWindow? macroWindow;
    /// Stays open beside this window, so the service can go on meanwhile.
    void EditMacros(Guid? id = null)
    {
        if (macroWindow == null)
        {
            macroWindow = new MacroWindow(id) { Owner = this };
            macroWindow.Closed += (_, _) => macroWindow = null;
            macroWindow.Show();
        }
        else if (id is { } m) macroWindow.Choose(m);
        macroWindow.Activate();
    }

    MusicWindow? musicWindow;
    void EditMusic(Guid? id = null)
    {
        if (musicWindow == null)
        {
            musicWindow = new MusicWindow(id) { Owner = this };
            musicWindow.Closed += (_, _) => musicWindow = null;
            musicWindow.Show();
        }
        else if (id is { } p) musicWindow.Choose(p);
        musicWindow.Activate();
    }

    Window? lowerThirdWindow;
    void EditLowerThirds()
    {
        if (lowerThirdWindow == null)
        {
            lowerThirdWindow = LowerThirdEditor.Window(this);
            lowerThirdWindow.Closed += (_, _) => lowerThirdWindow = null;
            lowerThirdWindow.Show();
        }
        lowerThirdWindow.Activate();
    }

    Window? timerWindow;
    void EditTimers()
    {
        if (timerWindow == null)
        {
            timerWindow = TimerEditor.Window(this);
            timerWindow.Closed += (_, _) => timerWindow = null;
            timerWindow.Show();
        }
        timerWindow.Activate();
    }

    Window? messageWindow;
    void EditMessages()
    {
        if (messageWindow == null)
        {
            messageWindow = MessageEditor.Window(this);
            messageWindow.Closed += (_, _) => messageWindow = null;
            messageWindow.Show();
        }
        messageWindow.Activate();
    }

    /// What the operator has typed into the messages, kept when the panel is built again.
    readonly Dictionary<(Guid, string), string> typed = [];
    TextBox Typed((Guid, string) key, string start, string tip)
    {
        var t = new TextBox { Text = typed.GetValueOrDefault(key, start), ToolTip = tip, Margin = new(0, 2, 0, 4), Tag = key };
        t.TextChanged += (_, _) => { if (t.Text == start) typed.Remove(key); else typed[key] = t.Text; };
        return t;
    }

    Window? stageWindow;
    void EditStage()
    {
        if (stageWindow == null)
        {
            stageWindow = StageEditor.Window(this);
            stageWindow.Closed += (_, _) => stageWindow = null;
            stageWindow.Show();
        }
        stageWindow.Activate();
    }

    void BuildTools()
    {
        tools.Children.Clear();
        StackPanel part = null!;
        void Head(string s, string? gate = null)
        {
            part = new() { Margin = new(0, 0, 0, 18) };
            if (gate != null) Gated(gate, part);
            var h = Ui.Caps(part.IsEnabled || part.Visibility != Visibility.Visible ? s : s + " (locked)");
            h.Margin = new(0, 0, 0, 8);
            part.Children.Add(h);
            tools.Children.Add(part);
        }

        Head("Macros", "macros");
        var macros = new WrapPanel();
        foreach (var m in Lib.Show.Macros)
        {
            var b = Ui.Button(m.Name, () => Now.Perform(SwiftEnum.Of("macro", m.Id)));
            b.BorderBrush = m.Color.Brush; b.Margin = new(0, 0, 6, 6); b.ToolTip = Steps.Summary(m.Actions);
            b.ContextMenu = new() { Items = { Ui.Item("Edit…", () => EditMacros(m.Id)) } };
            if (m.Moment) liveUpdates.Add(() => { b.Background = Now.Moment == m.Id ? Ui.Accent : Ui.Raised; b.Foreground = Now.Moment == m.Id ? Ui.OnAction : Ui.Ink; });
            macros.Children.Add(b);
        }
        part.Children.Add(macros);
        if (editing) { var edit = Ui.Button("Edit macros…", () => EditMacros()); edit.HorizontalAlignment = HorizontalAlignment.Left; part.Children.Add(edit); }

        Head("Timers", "timers");
        foreach (var d in Lib.Show.Timers)
        {
            var value = Ui.Text("", 20, Ui.Ink, FontWeights.SemiBold);
            void Show() { double v = Now.TimerValue(d); value.Text = Live.Format(v); value.Foreground = v < 0 ? Ui.Danger : Ui.Ink; }
            tickUpdates.Add(Show); Show();
            value.Margin = new(0, 0, 10, 0);
            part.Children.Add(Ui.Text(d.Name, 12, Ui.Muted));
            var row = Ui.Row(value, Ui.Button("Start", () => Now.Perform(SwiftEnum.Of("startTimer", d.Id))), Ui.Button("Stop", () => Now.Perform(SwiftEnum.Of("stopTimer", d.Id))),
                Ui.Button("Reset", () => Now.Perform(SwiftEnum.Of("resetTimer", d.Id))));
            if (editing && d.Kind == "countdown")
                row.Children.Add(Ui.Button("Set", () =>
                {
                    if (Dialogs.Ask(this, d.Name, "Minutes", (d.Duration / 60).ToString("0.##")) is { } s && double.TryParse(s, out var min) && min is > 0 and < 1440) Lib.EditShow(_ => d.Duration = min * 60);
                }));
            row.Margin = new(0, 2, 0, 10);
            part.Children.Add(row);
        }

        if (editing) { var edit = Ui.Button("Edit timers…", EditTimers); edit.HorizontalAlignment = HorizontalAlignment.Left; part.Children.Add(edit); }

        Head("Messages", "messages");
        foreach (var m in Lib.Show.Messages)
        {
            part.Children.Add(Ui.Text(m.Name, 12, Ui.Muted));
            var boxes = m.Fields().Select(f => (f.Name, Box: Typed((m.Id, f.Name), f.Start, f.Name))).ToList();
            foreach (var (_, box) in boxes) part.Children.Add(box);
            var show = Ui.Button("Show", () => Now.Perform(new SwiftEnum("showMessage", new()
            {
                ["_0"] = m.Id.ToString(), ["_1"] = JsonSerializer.SerializeToNode(boxes.ToDictionary(b => b.Name, b => b.Box.Text)),
            })));
            liveUpdates.Add(() => show.BorderBrush = Now.Message?.Id == m.Id ? Ui.Program : Ui.Line);
            var row = Ui.Row(show, Ui.Button("Hide", () => Now.Perform("hideMessage")));
            row.Margin = new(0, 0, 0, 10);
            part.Children.Add(row);
        }

        if (editing) { var edit = Ui.Button("Edit messages…", EditMessages); edit.HorizontalAlignment = HorizontalAlignment.Left; part.Children.Add(edit); }

        Head("Overlays", "overlays");
        var overlays = new WrapPanel();
        foreach (var p in Lib.Show.Props)
        {
            var b = Ui.Button(p.Name, () => Now.Perform(SwiftEnum.Of("toggleProp", p.Id)));
            liveUpdates.Add(() => b.BorderBrush = Now.Props.Contains(p.Id) ? Ui.Program : Ui.Line);
            overlays.Children.Add(b);
        }
        part.Children.Add(overlays);
        if (editing) { var edit = Ui.Button("Edit lower thirds…", EditLowerThirds, "Bars that show the words over a stream"); edit.HorizontalAlignment = HorizontalAlignment.Left; part.Children.Add(edit); }

        Head("Stage message", "stage");
        var stageKey = (Guid.Empty, "stage");
        var text = Typed(stageKey, Now.StageMessage ?? "", "Words for the stage display");
        part.Children.Add(text);
        part.Children.Add(Ui.Row(Ui.Button("Show", () => { typed.Remove(stageKey); Now.Perform(SwiftEnum.Of("stageMessage", text.Text)); }), Ui.Button("Hide", () => { typed.Remove(stageKey); Now.Perform("hideStageMessage"); })));
        if (editing) { var edit = Ui.Button("Edit stage layouts…", EditStage); edit.HorizontalAlignment = HorizontalAlignment.Left; edit.Margin = new(0, 6, 0, 0); part.Children.Add(edit); }

        // Slides that change by themselves are explained wherever the operator is working.
        SlideFollow? leader = NetAccess.Shared.FollowAddress != "" ? ComputerFollow.Shared : Lib.Show.Control.ProPresenterFollow ? ProPresenterFollow.Shared : null;
        if (editing || leader != null)
        {
            Head("Follow");
            if (leader != null)
            {
                var status = Ui.Text("", 12, Ui.Muted);
                status.TextWrapping = TextWrapping.Wrap; status.Margin = new(0, 0, 0, 6);
                leader.Show(status);
                part.Children.Add(status);
            }
            var follow = Ui.Button("Follow…", () => Dialogs.Follow(this), "Show the same slide as ProPresenter or another computer");
            follow.HorizontalAlignment = HorizontalAlignment.Left;
            part.Children.Add(follow);
        }

        if (!editing) return;
        Head("Service planner");
        if (NetAccess.Shared.PlannerAddress != "")
        {
            var status = Ui.Text("", 12, Ui.Muted);
            status.TextWrapping = TextWrapping.Wrap; status.Margin = new(0, 0, 0, 6);
            Planner.Shared.Show(status);
            part.Children.Add(status);
        }
        var planner = Ui.Button("Connect…", () => { Dialogs.Planner(this); BuildAll(); }, "Bring in the services published in your church's web planner");
        planner.HorizontalAlignment = HorizontalAlignment.Left;
        part.Children.Add(planner);

        Head("Library");
        var backups = Ui.Button("Backups…", () => Dialogs.Backups(this), "Put the slides and settings back to an earlier day");
        backups.HorizontalAlignment = HorizontalAlignment.Left;
        part.Children.Add(backups);

        Head("Show mode");
        var custom = Ui.Button("Customize…", CustomizeShow, "Choose what the operator sees in Show mode");
        custom.HorizontalAlignment = HorizontalAlignment.Left;
        part.Children.Add(custom);
    }

    // Keeping up with what is live

    void RefreshLive()
    {
        foreach (var u in liveUpdates) u();
        editor?.ShowLive();
        var live = Now.Slide; var next = Now.NextCue; var ann = Now.Announcement;
        foreach (var (p, i, item, frame) in thumbs)
        {
            bool Is(Live.Cue? c) => c != null && c.PresentationID == p && c.Index == i && (item == null || c.ItemIndex == null || c.ItemIndex == item);
            frame.BorderBrush = Is(live) || Is(ann) ? Ui.Program : Is(next) ? Ui.Preview : Ui.Line;
            if (Is(live) && scrolledTo != (p, i)) { scrolledTo = (p, i); ScrollTo(frame); }
        }
        bool onAir = live != null || ann != null || Now.Media != null;
        programHost.BorderBrush = onAir ? Ui.Program : Ui.Line;
        string Detail(Live.Cue? c) => Now.PlaySlide(c) is { } s ? $"{Lib.Presentation(c!.PresentationID)!.Name}  ·  {s.Group.Name}  ·  {s.Index + 1}" : "";
        programText.Text = live != null ? Detail(live) : ann != null ? Detail(ann) : Now.Media != null ? "Media" : "Clear";
        var ps = Now.PlaySlide(next);
        nextText.Text = ps == null ? "Nothing next" : Detail(next);
        nextHost.Child = ps == null ? null : CanvasView.Of(ps.Slide, Lib.ThemeFor(Lib.Presentation(next!.PresentationID)!), true, true);

        var lost = Lib.Show.Screens.Where(s => s.Enabled && s.Output.Case == "display").ToList();
        if (lost.Count > 0) { var on = DisplayInfo.All().Select(d => d.Device).ToHashSet(); lost.RemoveAll(s => on.Contains(s.Output.Str())); }
        status.Text = Lib.Problems.LastOrDefault() ?? (lost.Count > 0 ? $"Not connected: {string.Join(", ", lost.Select(s => s.Name))}. See Screens."
            : Lib.Show.Screens.All(s => s.Output.Case == "none") ? "No screen has an output yet. Choose one under Screens." : Lib.ReadOnly ? "Open without saving" : "");
    }

    void OnTick()
    {
        clock.Text = Now.Now.ToString("h:mm:ss", CultureInfo.InvariantCulture);
        foreach (var u in tickUpdates) u();
        music.Text = MusicWindow.Playing() is { Length: > 0 } s ? "♪ " + s : "";
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (e.Key == Key.F1) { Now.Perform("clearAll"); e.Handled = true; return; }     // from anywhere, even a text box
        if (editor?.Key(e) == true) { e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBoxBase) return;
        Action? a = (e.Key, ctrl, shift) switch
        {
            (Key.Space or Key.Right or Key.PageDown, false, false) => () => Now.Perform("next"),
            (Key.Left or Key.PageUp, false, false) => () => Now.Perform("previous"),
            (Key.Down, true, false) => () => Now.Perform("nextItem"),
            (Key.Up, true, false) => () => Now.Perform("previousItem"),
            (Key.D1, true, false) => () => { if (Allows("outputsSwitch")) Now.SetShowScreens(!Now.ShowScreens); },
            (Key.Z, true, false) => Lib.Undo,
            (Key.Y, true, false) or (Key.Z, true, true) => Lib.Redo,
            (Key.N, true, true) => () => { if (Allows("libraryTab") && Allows("editLibrary")) Dialogs.NewSong(this); },
            (Key.B, true, true) => () => { if (Allows("libraryTab") && Allows("editLibrary")) Dialogs.Scripture(this); },
            _ => null,
        };
        if (a == null) return;
        e.Handled = true;
        a();
    }

    /// For the self-test: opens Edit mode or the library.
    public void ShowState(bool edit, bool lib) { editing = edit; library = lib; BuildAll(); }
}
