using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CueScreens;

public static class Dialogs
{
    static Store Lib => Store.Shared;

    /// A window with fields and OK / Cancel. `ok` returns a problem to show, or null to close.
    static bool Form(Window owner, string title, double width, Panel body, string okTitle, Func<string?> ok)
    {
        var w = new Window
        {
            Title = title, Owner = owner, Width = width, SizeToContent = SizeToContent.Height, MaxHeight = 900, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        var problem = new TextBlock { Foreground = Ui.Danger, TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
        var yes = Ui.Button(okTitle, () => { if (ok() is { } p) problem.Text = p; else w.DialogResult = true; }, null, true);
        var no = Ui.Button("Cancel", () => w.DialogResult = false);
        no.IsCancel = true; yes.Focusable = no.Focusable = true;
        var buttons = Ui.Row(no, yes);
        buttons.HorizontalAlignment = HorizontalAlignment.Right; buttons.Margin = new(0, 14, 0, 0);
        var all = Ui.Column(body, problem, buttons);
        all.Margin = new(18);
        w.Content = Ui.Scroll(all);
        return w.ShowDialog() == true;
    }

    static T Add<T>(Panel p, string label, T e) where T : FrameworkElement
    {
        var t = Ui.Text(label, 12, Ui.Muted);
        t.Margin = new(0, 8, 0, 3);
        p.Children.Add(t); p.Children.Add(e);
        return e;
    }
    static TextBox Lines(string text, double height) => new()
    {
        Text = text, Height = height, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
    };
    static CheckBox Check(string title, bool on) => new() { Content = title, IsChecked = on, Foreground = Ui.Ink, Margin = new(0, 8, 14, 0) };
    static bool Num(TextBox t, out double v) => double.TryParse(t.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out v) && double.IsFinite(v);

    public static string? Ask(Window owner, string title, string label, string start)
    {
        var p = new StackPanel();
        var t = Add(p, label, new TextBox { Text = start });
        return Form(owner, title, 380, p, "OK", () => t.Text.Trim() == "" ? "Type something first." : null) ? t.Text.Trim() : null;
    }

    /// Several things at once; null when cancelled.
    public static string[]? Ask(Window owner, string title, (string Label, string Start)[] fields)
    {
        var p = new StackPanel();
        var boxes = fields.Select(f => Add(p, f.Label, new TextBox { Text = f.Start })).ToList();
        return Form(owner, title, 380, p, "OK", () => null) ? boxes.Select(b => b.Text).ToArray() : null;
    }

    public static SwiftEnum? PickSlide(Window owner, Guid presentation, int index)
    {
        var p = new StackPanel();
        var all = Lib.Presentations.Where(x => x.Ordered().Count > 0).ToList();
        var which = Add(p, "Presentation", new ComboBox { ItemsSource = all.Select(x => x.Name).ToList(), SelectedIndex = Math.Max(0, all.FindIndex(x => x.Id == presentation)) });
        var slide = Add(p, "Slide", new ComboBox());
        void Fill(int at)
        {
            slide.ItemsSource = all.ElementAtOrDefault(which.SelectedIndex)?.Ordered().Select(s => $"{s.Index + 1}   {s.Group.Name}   {s.Slide.PlainText.Split('\n')[0]}").ToList();
            slide.SelectedIndex = Math.Clamp(at, 0, Math.Max(0, slide.Items.Count - 1));
        }
        Fill(index);
        which.SelectionChanged += (_, _) => Fill(0);
        return all.Count > 0 && Form(owner, "A slide", 460, p, "OK", () => null) ? Commands.Slide(all[which.SelectedIndex], slide.SelectedIndex + 1) : null;
    }

    public static void NewSong(MainWindow owner)
    {
        var p = new StackPanel();
        var name = Add(p, "Title", new TextBox());
        var words = Add(p, "Lyrics. Put a section name like \"Verse 1\" on its own line; a blank line starts a new slide.", Lines("", 320));
        var per = Add(p, "Lines on each slide", new ComboBox { ItemsSource = new[] { "As pasted", "1", "2", "3", "4" }, SelectedIndex = 0 });
        Presentation? made = null;
        if (Form(owner, "New song", 560, p, "Add song", () =>
            {
                var groups = LyricParser.Parse(words.Text, per.SelectedIndex);
                if (name.Text.Trim() == "") return "Give the song a title.";
                if (groups.Count == 0) return "Paste the lyrics first.";
                made = new() { Name = name.Text.Trim(), Groups = groups };
                return null;
            })) { Lib.Add(made!); owner.OpenNew(made!); }
    }

    public static void Backups(Window owner) => BackupsWindow(owner).ShowDialog();

    public static Window BackupsWindow(Window? owner)
    {
        var w = new Window
        {
            Title = "Backups", Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        var about = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted, Margin = new(0, 0, 0, 12),
            Text = $"Your slides, services and settings are copied every day, and the last {CueScreens.Backups.Keep} copies are kept. Pictures, videos and music are not copied. The copies are on this PC, inside the library folder." };
        var said = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 10) };
        void Say(string s) { said.Text = s; Show(); }
        var list = new StackPanel();
        Button now = null!;
        now = Ui.Button("Back up now", () => Say(CueScreens.Backups.BackUp("by hand") == null ? CueScreens.Backups.Error! : "Backed up."), null, true);
        void Show()
        {
            now.IsEnabled = !Lib.ReadOnly;
            list.Children.Clear();
            var all = CueScreens.Backups.All();
            if (all.Count == 0) list.Children.Add(Ui.Text("None yet.", 13, Ui.Muted));
            foreach (var e in all)
            {
                var when = e.Date.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) + ", " + e.Date.ToShortTimeString();
                var restore = Ui.Button("Restore…", () =>
                {
                    if (App.Interactive && MessageBox.Show(w, $"Put everything back to how it was on {when}?\n\nSlides, services and settings made or changed since then go back too. A backup of now is made first."
                        + (Live.Shared.Slide != null ? "\n\nA slide is on screen, and it may change." : ""), App.Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                    Say(CueScreens.Backups.Restore(e));
                });
                restore.IsEnabled = !Lib.ReadOnly || Lib.Damaged;
                var note = Ui.Text($"{e.Presentations} presentation{(e.Presentations == 1 ? "" : "s")}" + (e.Note is "" or "daily" ? "" : ", " + e.Note), 12, Ui.Muted);
                var row = new DockPanel { Margin = new(0, 3, 6, 3) };
                row.Children.Add(Ui.Dock(restore, Dock.Right));
                row.Children.Add(Ui.Column(Ui.Text(when, 13), note));
                list.Children.Add(row);
            }
        }
        var open = Ui.Button("Open the folder", () =>
        {
            try { Directory.CreateDirectory(CueScreens.Backups.Folder); System.Diagnostics.Process.Start("explorer.exe", $"\"{CueScreens.Backups.Folder}\"").Dispose(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Say(e.Message); }
        });
        Show();
        said.Text = CueScreens.Backups.Error ?? "";
        var scroll = Ui.Scroll(list);
        scroll.MaxHeight = 420;
        var page = Ui.Column(about, Ui.Row(now, open), said, scroll);
        page.Margin = new(18);
        w.Content = page;
        w.PreviewKeyDown += (_, k) => { if (k.Key == System.Windows.Input.Key.Escape) w.Close(); };
        return w;
    }

    public static void Import(Window owner) => ImportWindow(owner).ShowDialog();

    /// Where to import from, then what came of it.
    public static Window ImportWindow(Window? owner, string? workspace = null)
    {
        workspace ??= ProPresenter.Workspace;
        var w = new Window
        {
            Title = "Import", Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Surface, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        TextBlock Wrapped(string s, Brush? color = null) { var t = Ui.Text(s, 13, color); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; t.Margin = new(0, 0, 0, 10); return t; }
        var results = new StackPanel { Margin = new(0, 14, 0, 0) };
        var buttons = new WrapPanel();
        bool busy = false;
        void Run(params string[] paths) => Bring(() => Importer.Run(paths));
        async void Bring(Func<Task<Importer.Result>> import)
        {
            busy = true; buttons.IsEnabled = false;
            results.Children.Clear();
            results.Children.Add(Wrapped("Reading the files…", Ui.Muted));
            Importer.Result? r = null; string? problem = null;
            try { r = await import(); }
            catch (Exception e) when (Importer.IsFileError(e)) { problem = e.Message; }
            results.Children.Clear();
            results.Children.Add(Wrapped(r?.Summary ?? $"Nothing was imported: {problem}", r == null ? Ui.Danger : null));
            var lines = r == null ? [] : r.Problems.Select(p => "Problem: " + p).Concat(r.Playlists.Select(p => "Service added: " + p)).Concat(r.Added.Select(p => "Added: " + p)).Concat(r.Skipped.Select(p => "Already here: " + p)).ToList();
            if (lines.Count > 0)
            {
                var list = Lines(string.Join("\n", lines), 240);
                list.IsReadOnly = true;
                results.Children.Add(list);
            }
            busy = false; buttons.IsEnabled = true;
        }
        if (workspace != null) buttons.Children.Add(Ui.Button("Import everything", () => Run(workspace), workspace, true));
        buttons.Children.Add(Ui.Button("Choose files", () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "ProPresenter presentations|*.pro;*.pro6", Multiselect = true };
            if (d.ShowDialog(w) == true) Run(d.FileNames);
        }));
        buttons.Children.Add(Ui.Button("Choose a folder", () =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog();
            if (d.ShowDialog(w) == true) Run(d.FolderName);
        }));
        if (NetAccess.Shared.PlannerAddress != "")
            buttons.Children.Add(Ui.Button("From the planner's copy", () => Bring(CueScreens.Planner.Shared.Restore), "The ProPresenter library your service planner keeps a copy of. Its pictures and videos aren't in the copy."));
        var close = Ui.Button("Close", w.Close);
        close.IsCancel = true; close.HorizontalAlignment = HorizontalAlignment.Right; close.Margin = new(0, 14, 0, 0);
        w.Closing += (_, e) => e.Cancel = busy;
        var all = Ui.Column(Wrapped("Bring in songs and services saved from ProPresenter 6 or 7. Your ProPresenter files are only read, never changed, and anything already in your library by the same name is left as it is."), buttons, results, close);
        all.Margin = new(18);
        w.Content = new Border { Background = Ui.Surface, Child = all };
        return w;
    }

    public static void Scripture(MainWindow owner)
    {
        var p = new StackPanel();
        var r = Add(p, "Reference (King James Version)", new TextBox { ToolTip = "John 3:16, 1 Cor 13:4-7, Psalm 23. Several with semicolons." });
        var numbers = Check("Verse numbers", false);
        p.Children.Add(numbers);
        Presentation? made = null;
        if (Form(owner, "Scripture", 420, p, "Add scripture", () =>
            {
                try { made = Bible.Kjv.ToPresentation(Bible.Kjv.Passages(r.Text), 220, numbers.IsChecked == true); return null; }
                catch (FormatException e) { return e.Message; }
            })) { Lib.Add(made!); owner.OpenNew(made!); }
    }

    public static void EditAsText(Window owner, Presentation p)
    {
        var body = new StackPanel();
        var before = LyricParser.Write(p);
        var words = Add(body, "Section names in brackets, like [Chorus], start a section. A blank line starts a new slide, and ~ is an empty one.", Lines(before, 420));
        var per = Add(body, "Lines on each slide", new ComboBox { ItemsSource = new[] { "As written", "1", "2", "3", "4", "5", "6" }, SelectedIndex = 0 });
        if (Form(owner, p.Name, 600, body, "Apply", () => words.Text.Trim() == "" ? "There are no words." : null)
            && (words.Text.ReplaceLineEndings("\n") != before || per.SelectedIndex > 0))
            Lib.Edit(p, () => LyricParser.Merge(p, words.Text, per.SelectedIndex));
    }

    static ComboBox StageChoice(Guid? now, string none) => new()
    {
        ItemsSource = Lib.Show.StageLayouts.Select(l => l.Name).Prepend(none).ToList(), SelectedIndex = Lib.Show.StageLayouts.FindIndex(l => l.Id == now) + 1,
    };
    static Guid? Chosen(ComboBox b) => b.SelectedIndex <= 0 ? null : Lib.Show.StageLayouts[b.SelectedIndex - 1].Id;

    /// `here` is for this look only; without one the screen shows its usual layout.
    public static void SetStageLayouts(Look look, ScreenConfig s, Guid? usual, Guid? here)
    {
        var mine = look.For(s.Id);
        if (s.StageLayoutID == usual && mine.StageLayoutID == here) return;
        s.StageLayoutID = usual;
        mine.StageLayoutID = here;
        look.Screens[s.Id] = mine;
        Live.Shared.StageLayouts.Remove(s.Id);                          // one put up during the service would hide the choice
    }

    /// Each screen's display, and what it shows in the current look.
    public static void Screens(Window owner)
    {
        var look = Lib.CurrentLook;
        var displays = DisplayInfo.All();
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = $"What each screen shows is for the \"{look.Name}\" look. Choose another look in the toolbar to change that one.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted });
        var apply = new List<Action>();
        var chosen = new List<(ScreenConfig Screen, Func<string?> Device)>();
        foreach (var s in Lib.Show.Screens)
        {
            var outs = new List<(string Title, SwiftEnum Value)> { ("No output", SwiftEnum.Of("none")), ("A window, for testing", SwiftEnum.Of("window")) };
            outs.AddRange(displays.Select(d => (d.Title, SwiftEnum.Of("display", d.Device))));
            if (outs.All(o => o.Value.ToString() != s.Output.ToString()))
                outs.Add((s.Output.Case == "display" ? $"{s.Output.Str()} (not connected)" : $"{s.Output.Case} (not available on Windows yet)", s.Output));
            var pick = Add(body, s.Name + (s.Role == "stage" ? "  (stage display)" : ""), new ComboBox { ItemsSource = outs.Select(o => o.Title).ToList(), SelectedIndex = outs.FindIndex(o => o.Value.ToString() == s.Output.ToString()) });
            chosen.Add((s, () => outs[pick.SelectedIndex].Value is { Case: "display" } v ? v.Str() : null));
            apply.Add(() => s.Output = outs[pick.SelectedIndex].Value);
            if (s.Role == "stage")
            {
                var (usual, here) = (StageChoice(s.StageLayoutID, "The first layout"), StageChoice(look.For(s.Id).StageLayoutID, "Its usual layout"));
                Add(body, "Usual layout", usual);
                Add(body, $"Layout in the \"{look.Name}\" look", here);
                apply.Add(() => SetStageLayouts(look, s, Chosen(usual), Chosen(here)));
                continue;
            }

            var mine = look.For(s.Id);
            var row = new WrapPanel();
            var boxes = ScreenLook.AllLayers.Select(l => (l, Box: Check(l switch { "media" => "Media", "slide" => "Slides", "announcements" => "Announcements", "props" => "Overlays", _ => "Messages" }, mine.Layers.Contains(l)))).ToList();
            foreach (var (_, b) in boxes) row.Children.Add(b);
            var theme = new ComboBox { Margin = new(0, 8, 0, 0), ToolTip = "Draw the words in this theme on this screen, as a lower third does" };
            theme.Items.Add("Each presentation's theme");
            foreach (var t in Lib.Show.Themes) theme.Items.Add(t.Name);
            var bars = Lib.Show.LowerThirds.ToList();
            foreach (var l in bars) theme.Items.Add("Lower third: " + l.Name);
            int bar = bars.FindIndex(l => l.Id == mine.LowerThirdID), themes = Lib.Show.Themes.Count;
            theme.SelectedIndex = bar >= 0 ? themes + 1 + bar : Lib.Show.Themes.FindIndex(t => t.Id == mine.ThemeID) + 1;
            row.Children.Add(theme);
            body.Children.Add(row);
            apply.Add(() =>
            {
                // Layers this version doesn't know stay as they were.
                mine.Layers = [.. boxes.Where(b => b.Box.IsChecked == true).Select(b => b.l), .. mine.Layers.Except(ScreenLook.AllLayers)];
                mine.LowerThirdID = bars.ElementAtOrDefault(theme.SelectedIndex - themes - 1)?.Id;
                if (mine.LowerThirdID == null) mine.ThemeID = theme.SelectedIndex <= 0 ? null : Lib.Show.Themes[theme.SelectedIndex - 1].Id;
                look.Screens[s.Id] = mine;
            });
        }
        if (Form(owner, "Screens", 560, body, "Save", () =>
            {
                var twice = chosen.Select(c => c.Device()).OfType<string>().GroupBy(d => d).FirstOrDefault(g => g.Count() > 1);
                if (twice != null) return "Two screens can't share one display.";
                var main = displays.FirstOrDefault(d => d.Main)?.Device;
                var over = chosen.FirstOrDefault(c => main != null && c.Device() == main && c.Screen.Output.Str() != main).Screen;
                return over != null && MessageBox.Show(owner, $"{over.Name} will cover your main display, where this window may be. Ctrl+1 hides the outputs.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK
                    ? "Choose another display." : null;
            })) Lib.EditShow(_ => { foreach (var a in apply) a(); });
    }

    public static void Remote(Window owner)
    {
        var (body, save) = RemoteForm();
        Form(owner, "Remote", 520, body, "Save", save);
    }

    public static SwiftEnum? Osc(Window owner, SwiftEnum a)
    {
        var (body, read) = OscForm(a);
        SwiftEnum? made = null;
        return Form(owner, "Send OSC", 440, body, "Save", () => { (made, var problem) = read(); return problem; }) ? made : null;
    }

    /// The fields, and what reads them: the step, or why it can't be one.
    public static (Panel Body, Func<(SwiftEnum?, string?)> Read) OscForm(SwiftEnum a)
    {
        var p = new StackPanel();
        var host = Add(p, "Equipment's address, such as 192.168.1.30 (127.0.0.1 is this PC)", new TextBox { Text = a.Str("host") });
        var port = Add(p, "Port it listens on", new TextBox { Text = a.Int("port").ToString(CultureInfo.InvariantCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left });
        var address = Add(p, "OSC address, from the equipment's manual", new TextBox { Text = a.Str("address") });
        var words = Add(p, "Numbers or words to send with it (can be blank)", new TextBox { Text = Steps.Words(a), ToolTip = "Put a space between them. Use quotes around words that belong together." });
        (SwiftEnum?, string?) Read()
        {
            var h = host.Text.Trim(); var to = address.Text.Trim();
            if (Uri.CheckHostName(h) == UriHostNameType.Unknown) return (null, "Write the equipment's address, such as 192.168.1.30.");
            if (!int.TryParse(port.Text, out int n) || n is < 1 or > 65535) return (null, "The port is a number from 1 to 65535.");
            if (to.Length < 2 || to[0] != '/' || to.Contains(' ')) return (null, "The OSC address starts with / and has no spaces.");
            return (Steps.Osc(h, n, to, words.Text), null);
        }
        var said = new TextBlock { Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
        var test = Ui.Button("Send it now", async () =>
        {
            var (step, problem) = Read();
            said.Text = problem ?? "Sending…";
            if (step != null) said.Text = (await Sender.Send(step)).Said;
        }, "Tries it on the equipment");
        test.HorizontalAlignment = HorizontalAlignment.Left; test.Margin = new(0, 12, 0, 0);
        p.Children.Add(test); p.Children.Add(said);
        return (p, Read);
    }

    public static SwiftEnum? SendText(Window owner, SwiftEnum a)
    {
        var (body, read) = TextForm(a);
        SwiftEnum? made = null;
        return Form(owner, "Send text", 440, body, "Save", () => { (made, var problem) = read(); return problem; }) ? made : null;
    }

    public static (Panel Body, Func<(SwiftEnum?, string?)> Read) TextForm(SwiftEnum a)
    {
        var p = new StackPanel();
        string[] kinds = ["sendTCP", "sendUDP", "sendRossTalk"];
        var kind = Add(p, "How the equipment listens", new ComboBox { ItemsSource = new[] { "Plain text (TCP)", "Plain text (UDP)", "RossTalk" }, SelectedIndex = Math.Max(0, Array.IndexOf(kinds, a.Case)) });
        var host = Add(p, "Equipment's address, such as 192.168.1.30 (127.0.0.1 is this PC)", new TextBox { Text = a.Str("host") });
        var port = Add(p, "Port it listens on", new TextBox { Text = a.Int("port").ToString(CultureInfo.InvariantCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left });
        kind.SelectionChanged += (_, _) => { if (kind.SelectedIndex == 2) port.Text = "7788"; };          // the port RossTalk always uses
        var text = Add(p, "Command, from the equipment's manual", Lines(Steps.SentText(a), 60));
        (SwiftEnum?, string?) Read()
        {
            var h = host.Text.Trim();
            if (Uri.CheckHostName(h) == UriHostNameType.Unknown) return (null, "Write the equipment's address, such as 192.168.1.30.");
            if (!int.TryParse(port.Text, out int n) || n is < 1 or > 65535) return (null, "The port is a number from 1 to 65535.");
            return text.Text.Trim() == "" ? (null, "Write the command to send.") : (Steps.Text(kinds[kind.SelectedIndex], h, n, text.Text), null);
        }
        var said = new TextBlock { Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
        var test = Ui.Button("Send it now", async () =>
        {
            var (step, problem) = Read();
            said.Text = problem ?? "Sending…";
            if (step != null) said.Text = (await Sender.Send(step)).Said;
        }, "Tries it on the equipment");
        test.HorizontalAlignment = HorizontalAlignment.Left; test.Margin = new(0, 12, 0, 0);
        p.Children.Add(test); p.Children.Add(said);
        return (p, Read);
    }

    public static SwiftEnum? Http(Window owner, SwiftEnum a)
    {
        var (body, read) = HttpForm(a);
        SwiftEnum? made = null;
        return Form(owner, "Send a web request", 480, body, "Save", () => { (made, var problem) = read(); return problem; }) ? made : null;
    }

    public static (Panel Body, Func<(SwiftEnum?, string?)> Read) HttpForm(SwiftEnum a)
    {
        var p = new StackPanel();
        var url = Add(p, "Web address, from the equipment or service", new TextBox { Text = a.Str("url") });
        string[] methods = [.. WebSender.Methods.Append(a.Str("method")).Where(m => m != "").Distinct()];
        var method = Add(p, "Kind of request", new ComboBox { ItemsSource = methods, SelectedItem = a.Str("method") == "" ? "GET" : a.Str("method"), Width = 110, HorizontalAlignment = HorizontalAlignment.Left });
        var more = new StackPanel();
        var text = Add(more, "What to send (can be blank)", Lines(a.Str("body"), 90));
        p.Children.Add(more);
        void Show() => more.Visibility = Equals(method.SelectedItem, "GET") ? Visibility.Collapsed : Visibility.Visible;
        method.SelectionChanged += (_, _) => Show();
        Show();
        (SwiftEnum?, string?) Read() => WebSender.Address(url.Text) == null ? (null, "Write the whole address, starting with http:// or https://.")
            : (Steps.Http((string)method.SelectedItem, url.Text.Trim(), text.Text), null);
        var said = new TextBlock { Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 0, 0) };
        var test = Ui.Button("Send it now", async () =>
        {
            var (step, problem) = Read();
            said.Text = problem ?? "Sending…";
            if (step != null) said.Text = (await WebSender.Send(step)).Said;
        }, "Tries it for real");
        test.HorizontalAlignment = HorizontalAlignment.Left; test.Margin = new(0, 12, 0, 0);
        p.Children.Add(test); p.Children.Add(said);
        return (p, Read);
    }

    public static void Follow(Window owner)
    {
        var (body, save) = FollowForm();
        Form(owner, "Follow", 480, body, "Save", save);
    }

    public static void Planner(Window owner)
    {
        var (body, save) = PlannerForm();
        Form(owner, "Service planner", 480, body, "Save", save);
    }

    public static (Panel Body, Func<string?> Save) PlannerForm()
    {
        var net = NetAccess.Shared;
        var p = new StackPanel();
        TextBlock Wrapped(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted, Margin = new(0, 8, 0, 0) };
        p.Children.Add(Wrapped("Services published in your church's web planner appear here by themselves, with the songs written there. Nothing in the planner is changed. Leave this blank to use the app on its own."));
        var address = Add(p, "The planner's address", new TextBox { Text = net.PlannerAddress });
        var key = Add(p, "Its sync key", new PasswordBox { Password = net.PlannerKey() });
        p.Children.Add(Wrapped("These are kept on this PC only, not in the library or its backups."));
        var now = Wrapped("");
        CueScreens.Planner.Shared.Show(now);
        p.Children.Add(now);
        return (p, () =>
        {
            string a = address.Text.Trim(), k = key.Password.Trim();
            if (a != "")
            {
                if (CueScreens.Planner.Address(a) == null) return "Write the planner's address, such as service.example.org.";
                if (k.Length < 24 || k.Any(ch => ch is <= ' ' or > '~')) return "The sync key is the one in the planner's config.php, with 24 or more characters.";
            }
            try { NetAccess.SavePlanner(a, a == "" ? "" : k); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return e.Message; }
            CueScreens.Planner.Shared.Apply();
            return null;
        });
    }

    public static (Panel Body, Func<string?> Save) FollowForm()
    {
        var c = Lib.Show.Control;
        var net = NetAccess.Shared;
        var p = new StackPanel();
        TextBlock Wrapped(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted, Margin = new(0, 8, 0, 0) };
        p.Children.Add(Wrapped("Something else runs the service, and this app shows the same song and slide on its own screens, such as a stream or a stage display. The song must be in this library too. Nothing on the other side is changed."));
        var what = Add(p, "Follow", new ComboBox { ItemsSource = new[] { "Nothing", "ProPresenter", "Another computer running this app" }, SelectedIndex = net.FollowAddress != "" ? 2 : c.ProPresenterFollow ? 1 : 0 });
        StackPanel pro = new(), other = new();
        p.Children.Add(pro); p.Children.Add(other);
        var address = Add(pro, "ProPresenter's address and port, such as 192.168.1.15:49464 (blank is this PC)", new TextBox { Text = c.ProPresenterFollowAddress });
        pro.Children.Add(Wrapped("In ProPresenter, turn on Enable Network in its Network settings. The port is there too."));
        var computer = Add(other, "The other computer's address, such as 192.168.1.5", new TextBox { Text = net.FollowAddress });
        var password = Add(other, "Its remote password", new PasswordBox { Password = net.FollowPassword() });
        other.Children.Add(Wrapped("On the other computer, open Remote, turn it on, let other computers connect and set a password. Its address is shown there."));
        var now = Wrapped("");
        void Show()
        {
            pro.Visibility = what.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            other.Visibility = what.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            now.Visibility = what.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            ((SlideFollow)(what.SelectedIndex == 2 ? ComputerFollow.Shared : ProPresenterFollow.Shared)).Show(now);
        }
        what.SelectionChanged += (_, _) => Show();
        Show();
        p.Children.Add(now);
        return (p, () =>
        {
            string a = address.Text.Trim(), b = computer.Text.Trim(), pw = password.Password.Trim();
            if (what.SelectedIndex == 1 && a != "" && ProPresenterFollow.Address(a) == null) return "Write the address and port like 192.168.1.15:49464.";
            if (what.SelectedIndex == 2)
            {
                if (b == "" || ComputerFollow.Address(b) is not { } at) return "Write the other computer's address, such as 192.168.1.5.";
                if (ComputerFollow.IsSelf(at)) return "That is this computer. Write the other one's address.";
                if (pw.Any(ch => ch is < ' ' or > '~')) return "The password has only plain letters, numbers and symbols.";
            }
            try { if (what.SelectedIndex == 2) NetAccess.SaveFollow(b, pw); else NetAccess.SaveFollow("", ""); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return e.Message; }
            Lib.EditShow(s => { s.Control.ProPresenterFollow = what.SelectedIndex == 1; s.Control.ProPresenterFollowAddress = a; }, false);
            ProPresenterFollow.Shared.Apply();
            ComputerFollow.Shared.Apply();
            return null;
        });
    }

    /// The fields, and what saves them.
    public static (Panel Body, Func<string?> Save) RemoteForm()
    {
        var c = Lib.Show.Control;
        var net = NetAccess.Shared;
        var p = new StackPanel();
        TextBlock Wrapped(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted, Margin = new(0, 4, 0, 0) };
        p.Children.Add(Wrapped("A web page that shows the live slide and runs the service: next, previous, clear, looks, macros and stage messages. Add /stage to the address for a page that only shows the words, for musicians and speakers."));
        var on = Check("Turn on the remote", c.HttpEnabled);
        var others = Check("Let phones and other computers connect", net.AllowOthers);
        p.Children.Add(on); p.Children.Add(others);
        var password = Add(p, "Password, needed from phones and other computers, for both pages", new PasswordBox { Password = net.Password() });
        var hosts = Add(p, "Only these addresses, such as 192.168.1.20 (blank is any on your network)", new TextBox { Text = string.Join(", ", net.AllowedHosts) });
        var port = Add(p, "Port", new TextBox { Text = c.HttpPort.ToString(CultureInfo.InvariantCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left });
        var where = Add(p, "Open this in a web browser", new TextBox { IsReadOnly = true, AcceptsReturn = true });
        var addresses = NetAccess.Addresses();
        void Show()
        {
            where.Text = string.Join("\n", (others.IsChecked == true ? addresses : []).Prepend("localhost").Select(a => $"http://{a}:{port.Text.Trim()}/" + (a == "localhost" ? "   (on this PC)" : "   (on a phone on the same network)")));
        }
        others.Click += (_, _) => Show();
        port.TextChanged += (_, _) => Show();
        Show();
        p.Children.Add(Wrapped("Windows may ask whether to allow HCOG Presenter on your network the first time. Use this on a network you trust: the password isn't encrypted on its way."));

        var head = Ui.Text("Lighting, sound and other equipment", 13);
        head.FontWeight = FontWeights.Bold; head.Margin = new(0, 20, 0, 0);
        p.Children.Add(head);
        p.Children.Add(Wrapped("OSC addresses are commands: /next, /look/Service, or /slide with a number. Plain text is the same in words, one on each line: next, look Service, slide 3."));
        var gearHosts = Add(p, "Equipment to listen to, such as 192.168.1.30 (blank is only this PC)", new TextBox { Text = string.Join(", ", net.Equipment) });
        (string Name, CheckBox On, TextBox Port) Way(string name, bool isOn, int at)
        {
            var box = Check(name, isOn);
            box.Width = 190; box.VerticalAlignment = VerticalAlignment.Center;
            var number = new TextBox { Text = at.ToString(CultureInfo.InvariantCulture), Width = 90, Margin = new(0, 8, 0, 0), ToolTip = "The port it sends to" };
            System.Windows.Automation.AutomationProperties.SetName(number, name + " port");
            p.Children.Add(Ui.Row(box, number));
            return (name, box, number);
        }
        var ways = new[] { Way("OSC (UDP), on port", c.OscEnabled, c.OscPort), Way("Plain text (TCP), on port", c.TcpEnabled, c.TcpPort), Way("Plain text (UDP), on port", c.UdpEnabled, c.UdpPort) };
        var heard = Wrapped("");
        heard.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Path = new(typeof(Equipment).GetProperty(nameof(Equipment.Heard))), StringFormat = "Last heard: {0}" });
        p.Children.Add(heard);
        return (p, () =>
        {
            var at = ways.Select(w => int.TryParse(w.Port.Text, out int x) && x is >= 1024 and <= 65535 ? x : 0).ToArray();
            if (at.Contains(0)) return "Each port is a number from 1024 to 65535.";
            if (at[0] == at[2]) return "OSC and plain text over UDP need different ports.";
            var gear = gearHosts.Text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
            if (gear.FirstOrDefault(h => !System.Net.IPAddress.TryParse(h, out _)) is { } wrong) return $"\"{wrong}\" isn't an address.";
            if (!int.TryParse(port.Text, out int n) || n is < 1024 or > 65535) return "The port is a number from 1024 to 65535.";
            var pw = password.Password.Trim();
            if (pw.Any(ch => ch is < ' ' or > '~')) return "Use plain letters, numbers and symbols in the password.";
            if (others.IsChecked == true && pw.Length < 6) return "Set a password of 6 or more characters before other devices can connect.";
            if (n == at[1]) return "The remote and plain text over TCP need different ports.";
            var list = hosts.Text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
            if (list.FirstOrDefault(h => !System.Net.IPAddress.TryParse(h, out _)) is { } bad) return $"\"{bad}\" isn't an address.";
            try { NetAccess.Save(others.IsChecked == true, list, pw); NetAccess.SaveEquipment(gear); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return e.Message; }
            Lib.EditShow(s =>
            {
                var k = s.Control;
                k.HttpEnabled = on.IsChecked == true; k.HttpPort = n;
                (k.OscEnabled, k.TcpEnabled, k.UdpEnabled) = (ways[0].On.IsChecked == true, ways[1].On.IsChecked == true, ways[2].On.IsChecked == true);
                (k.OscPort, k.TcpPort, k.UdpPort) = (at[0], at[1], at[2]);
            }, false);
            var problems = new[] { RemoteServer.Apply(), Equipment.Apply() }.OfType<string>().ToList();
            return problems.Count == 0 ? null : string.Join("\n", problems);
        });
    }

    public static void Themes(Window owner)
    {
        int at = 0;
        while (at >= 0) at = Theme(owner, at);
    }

    /// Returns the theme to open next, or -1 when done.
    static int Theme(Window owner, int index)
    {
        var t = Lib.Show.Themes[index];
        var st = t.Text;
        var body = new StackPanel();
        var pick = Add(body, "Theme", new ComboBox { ItemsSource = Lib.Show.Themes.Select(x => x.Name).ToList(), SelectedIndex = index });
        int next = -1;
        pick.SelectionChanged += (_, _) => { next = pick.SelectedIndex; Window.GetWindow(pick)!.DialogResult = false; };

        var name = Add(body, "Name", new TextBox { Text = t.Name });
        var font = Add(body, "Font", new ComboBox { IsEditable = true, ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Order().ToList(), Text = st.Font });
        var size = Add(body, "Size", new TextBox { Text = st.Size.ToString() });
        string[] weightNames = ["Light", "Regular", "Medium", "Semibold", "Bold", "Heavy", "Black"];
        var weight = Add(body, "Weight", new ComboBox { ItemsSource = weightNames, SelectedIndex = Math.Clamp((int)Math.Round(st.Weight / 100.0) - 3, 0, 6) });
        var color = Add(body, "Words (#RRGGBB)", new TextBox { Text = st.Color.HexString });
        var back = Add(body, "Background (#RRGGBB, empty for none)", new TextBox { Text = t.Background.A == 0 ? "" : t.Background.HexString });
        string[] hs = ["leading", "center", "trailing"], vs = ["top", "middle", "bottom"];
        var h = Add(body, "Side to side", new ComboBox { ItemsSource = new[] { "Left", "Center", "Right" }, SelectedIndex = Array.IndexOf(hs, st.HAlign) });
        var v = Add(body, "Up and down", new ComboBox { ItemsSource = new[] { "Top", "Middle", "Bottom" }, SelectedIndex = Array.IndexOf(vs, st.VAlign) });
        var box = Add(body, "Text box: left, top, width, height on a 1920 by 1080 screen", new TextBox { Text = string.Join("; ", t.TextBox.X, t.TextBox.Y, t.TextBox.W, t.TextBox.H) });
        var caps = Check("All caps", st.Uppercase);
        var shadow = Check("Shadow", st.Shadow);
        body.Children.Add(Ui.Row(caps, shadow));

        double newSize = 0;
        double[] b = [];
        bool saved = Form(owner, "Themes", 460, body, "Save", () =>
        {
            if (!Num(size, out newSize) || newSize is < 8 or > 600) return "The size must be from 8 to 600.";
            if (RGBA.Hex(color.Text) == null || back.Text.Trim() != "" && RGBA.Hex(back.Text) == null) return "Write colors like #FFFFFF.";
            b = box.Text.Split(';').Select(x => double.TryParse(x, out var d) && double.IsFinite(d) ? d : double.NaN).ToArray();
            return b.Length != 4 || b.Any(double.IsNaN) || b[2] < 40 || b[3] < 40 ? "The text box needs four numbers with semicolons between them." : null;
        });
        if (!saved) return next;
        Lib.EditShow(_ =>
        {
            t.Name = name.Text.Trim() == "" ? t.Name : name.Text.Trim();
            st.Font = font.Text; st.Size = newSize; st.Weight = (weight.SelectedIndex + 3) * 100;
            if (color.Text.Trim() != st.Color.HexString) st.Color = RGBA.Hex(color.Text)!;
            if (back.Text.Trim() == "") t.Background = RGBA.Clear;
            else if (t.Background.A == 0 || back.Text.Trim() != t.Background.HexString) t.Background = RGBA.Hex(back.Text)!;
            if (h.SelectedIndex >= 0) st.HAlign = hs[h.SelectedIndex];
            if (v.SelectedIndex >= 0) st.VAlign = vs[v.SelectedIndex];
            t.TextBox = new(b[0], b[1], b[2], b[3]);
            st.Uppercase = caps.IsChecked == true; st.Shadow = shadow.IsChecked == true;
        });
        return -1;
    }
}
