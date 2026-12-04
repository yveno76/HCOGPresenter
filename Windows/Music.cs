using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// The music playlists: each one on the left, and its tracks. Stays open beside the service; changes are saved as they
/// are made and count for a playlist that is playing.
public class MusicWindow : Window
{
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;

    public Guid? Chosen { get; private set; }
    readonly StackPanel list = new(), tracks = new();
    readonly ContentControl detail = new() { Focusable = false };
    readonly TextBlock playing = Ui.Text("", 12, Ui.Muted);
    /// What shows which playlist and track is playing.
    readonly List<Action> marks = [];
    Guid? built;
    TextBox? name;
    Action sync = () => { };

    AudioPlaylist? Current => Lib.Show.AudioPlaylists.FirstOrDefault(p => p.Id == Chosen);

    public MusicWindow(Guid? open = null)
    {
        Title = "Music"; Width = 820; Height = 560; MinWidth = 640; MinHeight = 360; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Ink; FontFamily = Ui.Font; FontSize = 13;
        Chosen = open ?? Now.MusicPlaylist ?? Lib.Show.AudioPlaylists.FirstOrDefault()?.Id;
        var add = Ui.Button("New playlist", New);
        add.Margin = new(10);
        var side = new DockPanel { Width = 220, Background = Ui.Surface };
        side.Children.Add(Ui.Dock(add, Dock.Bottom));
        side.Children.Add(Ui.Scroll(list));
        playing.VerticalAlignment = VerticalAlignment.Center; playing.Margin = new(14, 0, 0, 0);
        var foot = new DockPanel { Background = Ui.Surface, Height = 40 };
        foot.Children.Add(Ui.Dock(Ui.Row(Ui.Button("Pause", () => Now.Perform("pauseMedia")), Ui.Button("Play", () => Now.Perform("resumeMedia")),
            Ui.Button("Next song", () => Now.Perform("nextTrack")), Ui.Button("Fade out", () => Now.Perform("stopAudio"))), Dock.Right));
        foot.Children.Add(playing);
        var root = new DockPanel { Background = Ui.Bg };
        root.Children.Add(Ui.Dock(side, Dock.Left));
        root.Children.Add(Ui.Dock(foot, Dock.Bottom));
        root.Children.Add(Ui.Scroll(detail));
        Content = root;
        AllowDrop = true;
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Add(files); };
        Lib.Changed += Refresh; Now.Changed += Mark; Now.Tick += ShowPlaying;
        Closing += (_, _) => SaveName();
        Closed += (_, _) => { Lib.Changed -= Refresh; Now.Changed -= Mark; Now.Tick -= ShowPlaying; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F1) Now.Perform("clearAll");
            else if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox) return;
            else if (e.Key == Key.Z) Lib.Undo();
            else if (e.Key == Key.Y) Lib.Redo();
            else return;
            e.Handled = true;
        };
        Refresh();
        ShowPlaying();
    }

    /// "Song  1:02 / 3:40", or nothing.
    public static string Playing()
    {
        if (Now.Audio is not { } a) return "";
        var at = a.Length is { } l ? $"  {Live.Format(Math.Floor(a.Player!.Position.TotalSeconds))} / {Live.Format(Math.Floor(l))}" : "";
        return Path.GetFileNameWithoutExtension(a.Ref.Name) + at + (a.Paused ? "  (paused)" : "");
    }
    void ShowPlaying() => playing.Text = Playing() is { Length: > 0 } s ? "♪ " + s : "No music playing";
    void Mark() { foreach (var m in marks) m(); ShowPlaying(); }

    // Changes

    void Edit(Action<AudioPlaylist> a) { if (Current is { } p) Lib.EditShow(_ => a(p)); }
    public void Choose(Guid id) { SaveName(); Chosen = id; Refresh(); }

    public void New()
    {
        SaveName();
        var p = new AudioPlaylist { Name = "New playlist" };
        Chosen = p.Id;
        Lib.EditShow(s => s.AudioPlaylists.Add(p));
        UpdateLayout();                                 // it can't take the keyboard until it is on the window
        name?.Focus(); name?.SelectAll();
    }

    public void SaveName()
    {
        if (name?.Text.Trim() is { Length: > 0 } n && Current is { } p && built == p.Id && p.Name != n) Edit(x => x.Name = n);
    }

    public void Delete()
    {
        if (Current is not { } p) return;
        if (App.Interactive && MessageBox.Show(this, $"Delete \"{p.Name}\"? The music files stay on this PC. Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Chosen = null;
        Lib.EditShow(s => s.AudioPlaylists.Remove(p));
    }

    /// Anything that isn't music is left out.
    public void Add(IEnumerable<string> files)
    {
        var found = files.Select(MediaRef.From).Where(m => m?.Kind == "audio").Select(m => m!).ToList();
        if (found.Count == 0) return;
        if (Current == null) New();
        Edit(p => p.Tracks.AddRange(found));
    }

    void Pick()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Music|*.mp3;*.m4a;*.wav;*.aac;*.wma", Multiselect = true };
        if (d.ShowDialog(this) == true) Add(d.FileNames);
    }

    public void Move(int from, int by) => Edit(p =>
    {
        int to = from + by;
        if (to >= 0 && to < p.Tracks.Count) (p.Tracks[from], p.Tracks[to]) = (p.Tracks[to], p.Tracks[from]);
    });

    // What shows

    void Refresh()
    {
        if (Current == null) Chosen = Lib.Show.AudioPlaylists.FirstOrDefault()?.Id;
        marks.Clear();
        list.Children.Clear();
        foreach (var p in Lib.Show.AudioPlaylists)
        {
            var t = Ui.Text("", 13, p.Id == Chosen ? Ui.Accent : Ui.Ink);
            marks.Add(() => t.Text = (Now.MusicPlaylist == p.Id ? "♪ " : "") + p.Name);
            var row = new Border { Padding = new(12, 7, 8, 7), Cursor = Cursors.Hand, Background = p.Id == Chosen ? Ui.AccentSoft : Brushes.Transparent, Child = t };
            row.MouseLeftButtonDown += (_, _) => Choose(p.Id);
            list.Children.Add(row);
        }
        if (built != Chosen || Chosen == null) Build();
        sync();
        BuildTracks();
        Mark();
    }

    void Build()
    {
        built = Chosen;
        name = null; sync = () => { };
        (tracks.Parent as Panel)?.Children.Remove(tracks);
        if (Current is not { } pl) { detail.Content = new Border { Padding = new(22), Child = Ui.Text("No playlists yet. Make one for before or after the service, or drop music files here.", 13, Ui.Subtle) }; return; }
        var id = pl.Id;
        var box = name = new TextBox { Text = pl.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, ToolTip = "Its name" };
        box.LostKeyboardFocus += (_, _) => SaveName();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveName(); };
        var buttons = new WrapPanel { Margin = new(0, 10, 0, 10) };
        buttons.Children.Add(Ui.Button("Play", () => Now.Perform(SwiftEnum.Of("playAudioPlaylist", id)), "Plays this playlist from the start", true));
        buttons.Children.Add(Ui.Button("Add music…", Pick));
        buttons.Children.Add(Ui.Button("Delete playlist", Delete));
        CheckBox Switch(string title, string tip, Action<AudioPlaylist, bool> set)
        {
            var c = new CheckBox { Content = title, ToolTip = tip, Foreground = Ui.Ink, Margin = new(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            c.Click += (_, _) => Edit(p => set(p, c.IsChecked == true));
            return c;
        }
        var shuffle = Switch("Shuffle", "Plays the songs in a random order", (p, v) => p.Shuffle = v);
        var loop = Switch("Repeat", "Starts again after the last song", (p, v) => p.Loop = v);
        var cross = new ComboBox { Width = 130, ToolTip = "How long each song overlaps the next" };
        for (int s = 0; s <= 12; s++) cross.Items.Add(s == 0 ? "No crossfade" : $"{s} second{(s == 1 ? "" : "s")}");
        bool showing = false;
        cross.SelectionChanged += (_, _) => { if (!showing && cross.SelectedIndex >= 0) Edit(p => p.Crossfade = cross.SelectedIndex); };
        var word = Ui.Text("Crossfade", 13, Ui.Muted);
        word.Margin = new(0, 0, 8, 0); word.VerticalAlignment = VerticalAlignment.Center;
        sync = () =>
        {
            if (Current is not { } p) return;
            showing = true;
            if (!box.IsKeyboardFocused) box.Text = p.Name;
            shuffle.IsChecked = p.Shuffle; loop.IsChecked = p.Loop;
            cross.SelectedIndex = (int)Math.Clamp(Math.Round(p.Crossfade), 0, 12);
            showing = false;
        };
        tracks.Margin = new(0, 16, 0, 0);
        var page = Ui.Column(box, buttons, Ui.Row(shuffle, loop, word, cross), tracks);
        page.Margin = new(22, 18, 22, 22);
        detail.Content = page;
    }

    void BuildTracks()
    {
        tracks.Children.Clear();
        if (Current is not { } pl) return;
        if (pl.Tracks.Count == 0) tracks.Children.Add(Ui.Text("No songs yet. Drop music files here, or use Add music.", 12, Ui.Subtle));
        for (int n = 0; n < pl.Tracks.Count; n++)
        {
            int i = n;
            var t = pl.Tracks[i];
            bool here = File.Exists(t.Path);
            var title = Ui.Text(Path.GetFileNameWithoutExtension(t.Name) + (here ? "" : "  (not on this PC)"), 13, here ? Ui.Ink : Ui.Danger);
            title.VerticalAlignment = VerticalAlignment.Center; title.ToolTip = t.Path;
            var number = Ui.Text("", 12, Ui.Subtle);
            number.Width = 28; number.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel { Height = 34, Background = Brushes.Transparent };
            row.Children.Add(Ui.Dock(Ui.Row(Ui.Button("▶", () => Now.PlayMusic(pl.Id, t.Id), "Plays the playlist from this song"), Ui.Button("↑", () => Move(i, -1), "Move up"), Ui.Button("↓", () => Move(i, 1), "Move down"),
                Ui.Button("✕", () => Edit(p => p.Tracks.RemoveAt(i)), "Take out of the playlist")), Dock.Right));
            row.Children.Add(Ui.Dock(number, Dock.Left));
            row.Children.Add(title);
            marks.Add(() =>
            {
                bool on = Now.MusicPlaylist == pl.Id && Now.MusicTrack == t.Id;
                number.Text = on ? "♪" : (i + 1).ToString(CultureInfo.CurrentCulture);
                number.Foreground = on ? Ui.Program : Ui.Subtle;
                title.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            });
            tracks.Children.Add(row);
        }
    }
}
