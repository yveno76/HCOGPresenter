using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CueScreens;

/// HCOGPresenter --selftest <empty folder>: checks the app on a throwaway library there, and writes report.txt and
/// pictures of the windows beside it. No display is ever taken over.
public static class SelfTest
{
    static readonly List<string> report = [];
    static int failed;
    static void Check(string what, bool ok) { report.Add((ok ? "ok    " : "FAIL  ") + what); if (!ok) failed++; }

    public static async Task<int> Run(string folder)
    {
        try { await All(folder); }
        catch (Exception e) { Check("no exception: " + e, false); }
        report.Add($"{report.Count(r => r.StartsWith("ok"))} passed, {failed} failed");
        File.WriteAllLines(Path.Combine(folder, "report.txt"), report);
        return failed == 0 ? 0 : 1;
    }

    static async Task All(string folder)
    {
        var root = Path.Combine(folder, "library");
        if (Directory.Exists(root)) throw new IOException("the self-test needs a folder without a library in it");
        Store.Open(root);
        Live.Start();
        var lib = Store.Shared; var live = Live.Shared;

        // The library, in the Mac app's format
        Check("starter library has 5 presentations", lib.Presentations.Count == 5);
        var show = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "show.json")))!;
        Check("looks are a list of key, value", show["looks"]![0]!["screens"] is JsonArray { Count: 2 });
        Check("actions are Swift enum objects", show["macros"]![0]!["actions"]![0]!["setLook"]!["_0"] != null);
        Check("ids are in capitals", (string)show["lookID"]! == ((string)show["lookID"]!).ToUpperInvariant());
        Check("field names match", show["screens"]![2]!["stageLayoutID"] != null && show["themes"]![0]!["text"]!["hAlign"] != null && show["stageLayouts"]![0]!["items"]![5]!["timerID"] != null);
        Check("dates have no fractions", !((string)show["timers"]![0]!["target"]!).Contains('.'));
        var mac = """{"id":"5E0F4C1A-0009-4000-8000-00000000000A","name":"From a Mac","timeline":[{"time":3.5}],"groups":[{"id":"5E0F4C1A-0009-4000-8000-00000000000B","name":"V","color":{"r":1,"g":0,"b":0,"a":1},"slides":[{"elements":[{"text":"Hi","style":{"size":50,"glow":{"radius":9}}}],"cuesBy":"you"}]}],"modified":"2026-01-02T03:04:05Z"}""";
        var back = Json.Write(Json.Read<Presentation>(mac));
        Check("Mac fields this version doesn't use are kept", back.Contains("\"timeline\"") && back.Contains("\"glow\"") && back.Contains("\"cuesBy\"") && back.Contains("2026-01-02T03:04:05Z"));

        // Words
        var g = LyricParser.Parse("Verse 1\na\nb\n\nc\n\nChorus:\nd");
        Check("lyrics make groups and slides", g.Count == 2 && g[0].Slides.Count == 2 && g[1].Name == "Chorus");
        string R(string s) => Bible.Kjv.Passages(s)[0].Reference;
        Check("Bible references", R("jn 3:16") == "John 3:16" && R("1 Cor 13:4-7") == "1 Corinthians 13:4–7" && R("Psalm 23") == "Psalm 23" && R("Jude 3") == "Jude 3" || R("Jude 3") == "Jude 1:3");
        Check("John 3:16 text", Bible.Kjv.Passages("John 3:16")[0].Verses[0].Text.StartsWith("For God so loved the world"));
        Check("a long passage makes several slides", Bible.Kjv.ToPresentation(Bible.Kjv.Passages("Psalm 23")).Groups[0].Slides.Count > 2);
        bool threw = false;
        try { Bible.Kjv.Passages("Hezekiah 3:1"); } catch (FormatException) { threw = true; }
        Check("an unknown book is refused", threw);

        // Running a service
        var pl = lib.Show.Playlists[0];
        var holy = lib.Presentations.First(p => p.Name.StartsWith("Holy"));
        int item = pl.Items.FindIndex(i => i.PresentationID == holy.Id);
        void Fire(int i, int s) => live.Perform(new SwiftEnum("triggerPlaylistItem", new() { ["playlist"] = pl.Id.ToString(), ["item"] = i, ["slide"] = s }));
        Fire(item, 0);
        Check("a slide goes live", live.CurrentSlide?.Slide.PlainText.StartsWith("Holy") == true);
        live.Perform("next");
        Check("next moves on", live.Slide!.Index == 1);
        Fire(item, holy.Ordered().Count - 1);
        live.Perform("next");
        Check("next crosses into the next item", lib.Presentation(live.Slide!.PresentationID)!.Name == "Amazing Grace");
        live.Perform("previous");
        Check("previous comes back to the last slide", live.Slide!.PresentationID == holy.Id && live.Slide.Index == holy.Ordered().Count - 1);
        Fire(item, 2);
        var words = live.CurrentSlide!.Slide.Id;
        lib.Edit(holy, () => holy.Groups[0].Slides.Insert(0, Slide.Of("new first slide")));
        Check("the live slide stays on its words through an edit", live.CurrentSlide!.Slide.Id == words && live.Slide!.Index == 3);
        lib.Undo();
        Check("undo takes the edit back", lib.Presentation(holy.Id)!.Groups[0].Slides.Count == 2 && live.CurrentSlide!.Slide.Id == words);
        live.Perform(SwiftEnum.Of("macro", lib.Show.Macros[0].Id));
        Check("a macro changes the look and clears the slide", lib.CurrentLook.Name == "Pre-service" && live.Slide == null);
        live.Perform(SwiftEnum.Of("setLook", lib.Show.Looks[0].Id));
        live.Perform(new SwiftEnum("showMessage", new() { ["_0"] = lib.Show.Messages[0].Id.ToString(), ["_1"] = new JsonObject { ["Child"] = "Sam" } }));
        Check("a message fills in its field", live.Message?.Text == "Parent of Sam, please come to the kids check in");
        live.Perform("clearAll");
        Check("clear all clears", live.Slide == null && live.Message == null && live.Media == null);
        Check("timer format", Live.Format(-65) == "-1:05" && Live.Format(3725) == "1:02:05");

        // Pictures of the real windows, drawn off screen
        Fire(item, 0);
        live.Perform(SwiftEnum.Of("playMedia", new MediaRef { Path = "#27415A", Kind = "color" }));
        live.Perform(SwiftEnum.Of("stageMessage", "Two minutes"));
        foreach (var (id, name) in new[] { (Defaults.Audience, "front"), (Defaults.Stream, "stream"), (Defaults.Stage, "stage") })
        {
            var view = new ScreenView(id) { Width = 1280, Height = 720 };
            view.Measure(new(1280, 720)); view.Arrange(new(0, 0, 1280, 720)); view.UpdateLayout();
            var bmp = Save(view, 1280, 720, Path.Combine(folder, name + ".png"));
            Check($"{name} screen draws something", Colors(bmp) > 20);
        }
        var w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        w.Show();
        foreach (var (edit, library, name) in new[] { (false, false, "window-show"), (true, true, "window-edit") })
        {
            w.ShowState(edit, library);
            await Task.Delay(1500);
            var c = (FrameworkElement)w.Content;
            Save(c, (int)c.ActualWidth, (int)c.ActualHeight, Path.Combine(folder, name + ".png"));
        }
        await Editor(folder, w, holy.Id);
        await Effects(folder, w, holy.Id);
        await LowerThirds(folder);
        await Macros(folder);
        await Stage(folder);
        await Timers(folder);
        await Messages(folder, w);
        await Music(folder);
        await Customize(folder, w);
        await Remote(folder);
        await Follow(folder);
        await FollowComputer(folder);
        await Osc(folder);
        await PlainText();
        await SendText(folder);
        await Web(folder);
        await Imports(folder);
        await PlannerWork(folder);
        await UpdatesWork(folder);
        var import = Dialogs.ImportWindow(null, Path.Combine(folder, "workspace"));
        import.WindowStartupLocation = WindowStartupLocation.Manual; import.Left = import.Top = -20000; import.ShowActivated = false;
        import.Show();
        Find<System.Windows.Controls.Button>(import).First(b => b.IsDefault || Equals(b.Content, "Import everything")).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(1500);
        var page = (FrameworkElement)import.Content;
        Save(page, (int)page.ActualWidth, (int)page.ActualHeight, Path.Combine(folder, "import.png"));
        Check("import: the window reports what came in", Find<System.Windows.Controls.TextBox>(import).Any(t => t.Text.Contains("Added: Older")));
        import.Close();
        lib.Undo();
        w.Close();

        await BackupsWork(folder);

        // Saved and read again
        lib.Close();
        Store.Open(root);
        Check("the library reads back the same", Store.Shared.Presentations.Count == 5 && Store.Shared.Problems.Count == 0 && Json.Write(Store.Shared.Show) == Json.Write(lib.Show));
        Store.Shared.Close();
        // A damaged library is never written over.
        var file = Path.Combine(root, "show.json");
        File.WriteAllText(file, "{ broken");
        Store.Open(root);
        Store.Shared.EditShow(s => s.Playlists.Clear());
        Store.Shared.Close();
        Check("a damaged show.json is left as it is", File.ReadAllText(file) == "{ broken");
        // Until a backup is restored
        Store.Open(root);
        int slides = Store.Shared.Presentations.Count;
        Backups.BackUpIfDue();
        var good = Backups.All().First(e => e.Note == "by hand");
        Check("backups: a damaged library can be restored", Store.Shared.Damaged && Backups.Restore(good).StartsWith("Restored") && !Store.Shared.ReadOnly && Store.Shared.Problems.Count == 0);
        Store.Shared.Close();
        Check("backups: the damaged file is kept in a backup", File.ReadAllText(Path.Combine(Backups.All()[0].Folder, "show.json")) == "{ broken");
        Store.Open(root);
        Check("backups: what was restored is saved", Store.Shared.Problems.Count == 0 && Store.Shared.Presentations.Count == slides && Store.Shared.Show.Playlists.Count > 0);
        Store.Shared.Close();
    }

    static async Task BackupsWork(string folder)
    {
        var lib = Store.Shared;
        string Now() => Json.Write(lib.Show) + string.Concat(lib.Presentations.Select(p => p.Id + p.Name + Json.Write(p.Groups)));
        if (Directory.Exists(Backups.Folder)) throw new IOException("backups were made before the test asked for one");
        Backups.BackUpIfDue(); Backups.BackUpIfDue();
        Check("backups: one a day", Backups.All() is [{ Note: "daily" }]);
        var made = Backups.BackUp("by hand")!;
        Check("backups: slides and settings, not media", File.Exists(Path.Combine(made, "show.json")) && Directory.GetFiles(Path.Combine(made, "Presentations")).Length == lib.Presentations.Count && !Directory.Exists(Path.Combine(made, "Media")));
        var before = Now();
        var song = lib.Presentations.First(p => lib.Show.Playlists.Any(l => l.Items.Any(i => i.PresentationID == p.Id)));
        var other = lib.Presentations.First(p => p.Id != song.Id);
        lib.Delete(song);
        lib.Edit(other, () => other.Name = "Changed since");
        var later = new Presentation { Name = "Made since" };
        lib.Add(later);
        lib.EditShow(s => { s.Playlists[0].Items.Add(new() { Kind = SwiftEnum.Of("presentation", later.Id) }); s.Playlists.Add(new() { Name = "Added since" }); });
        var since = Now();
        var entry = Backups.All().First(e => e.Folder == made);
        var said = Backups.Restore(entry);
        Check("backups: restoring puts everything back", said.StartsWith("Restored") && Now() == before);
        Check("backups: a backup of now comes first", Backups.All().Count == 3 && Backups.All().Any(e => e.Note.StartsWith("before restoring")));
        lib.Undo();
        Check("backups: undo takes a restore back, services and all", Now() == since);
        lib.Redo(); bool again = Now() == before;
        lib.Undo(); again &= Now() == since;
        lib.Redo();
        Check("backups: redo and undo go on working", again && Now() == before);

        // One bad file in a backup, or a whole bad backup
        var bad = Directory.GetFiles(Path.Combine(made, "Presentations"))[0]; var was = File.ReadAllText(bad);
        File.WriteAllText(bad, "{ broken");
        said = Backups.Restore(entry);
        Check("backups: a song that can't be read in the backup is left alone", said.Contains(Path.GetFileName(bad)) && Now() == before);
        File.WriteAllText(bad, was);
        var empty = Path.Combine(Backups.Folder, "2020-01-01 10.00.00");
        Directory.CreateDirectory(empty);
        File.Copy(Path.Combine(made, "show.json"), Path.Combine(empty, "show.json"));
        Check("backups: one without its slides changes nothing", Backups.Restore(Backups.All()[^1]).StartsWith("Nothing was changed") && Now() == before);
        Directory.Delete(empty, true);

        // No room, or no permission: a file where the folder should be
        Directory.Move(Backups.Folder, Backups.Folder + " away");
        File.WriteAllText(Backups.Folder, "");
        bool failed = Backups.BackUp("by hand") == null && Backups.Error != null && lib.Problems.Contains(Backups.Error);
        File.Delete(Backups.Folder); Directory.Move(Backups.Folder + " away", Backups.Folder);
        Check("backups: one that fails says so until one works", failed && Backups.BackUp("test") != null && lib.Problems.Count == 0);

        var w = Dialogs.BackupsWindow(null);
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = w.Top = -20000; w.ShowActivated = false;
        w.Show();
        await Task.Delay(200);
        var page = (FrameworkElement)w.Content;
        var time = Backups.All()[0].Date.ToShortTimeString();
        Check("backups: the window lists each with its time", Find<System.Windows.Controls.TextBlock>(w).Any(t => t.Text.EndsWith(time)) && Find<System.Windows.Controls.Button>(w).Count(b => Equals(b.Content, "Restore…")) == Backups.All().Count);
        Save(w, (int)w.ActualWidth, (int)w.ActualHeight, Path.Combine(folder, "backups.png"));
        w.Close();
    }

    static async Task Editor(string folder, MainWindow w, Guid id)
    {
        var lib = Store.Shared;
        Presentation P() => lib.Presentation(id)!;
        Slide Saved(int i = 0) => P().Groups[0].Slides[i];
        var ed = w.EditSlide(P(), Saved());
        async Task Settle() { await Task.Delay(300); w.UpdateLayout(); }
        await Settle();
        var c = ed.Canvas;
        void Mouse(Point from, Point to, bool shift = false) { c.Press(from); c.Drag(to, shift); c.Release(); }

        ed.Add(new() { Kind = "shape", Fill = RGBA.Refresh, Box = new(300, 200, 400, 200) });
        await Settle();
        Guid shape = c.Selected[0].Id;
        Box At() => Saved().Elements.First(e => e.Id == shape).Box;
        Check("editor: an added shape is saved", Saved().Elements.Count == 2);
        c.Snap = false;
        Mouse(new(500, 300), new(637, 411));
        Check("editor: dragging moves it", At() is { X: 437, Y: 311, W: 400, H: 200 });
        Mouse(new(837, 511), new(937, 561));
        Check("editor: a corner sizes it", At() is { X: 437, Y: 311, W: 500, H: 250 });
        Mouse(new(437, 311), new(537, 311), true);
        Check("editor: Shift keeps its shape, and the far corner stays", At() is { X: 537, Y: 361, W: 400, H: 200 });
        lib.Undo(); await Settle();
        Check("editor: undo takes back one drag", At() is { X: 437, Y: 311, W: 500, H: 250 });
        lib.Undo(); lib.Redo(); await Settle();
        Check("editor: redo puts it back", At() is { X: 437, W: 500 });
        c.Snap = true;
        Mouse(new(687, 436), new(957, 436));
        Check("editor: it snaps to the middle", At().X + At().W / 2 == 960);
        ed.Duplicate(); await Settle();
        Check("editor: duplicate", Saved().Elements.Count == 3 && c.Picked.Count == 1 && !c.Picked.Contains(shape));
        c.Pick(Saved().Elements.Where(e => e.Kind == "shape").Select(e => e.Id));
        Arranger.Align(c.Selected, c.BoxOf, "left");
        Check("editor: align lines them up", c.Selected.Select(e => e.Box.X).Distinct().Count() == 1);
        lib.Undo(); await Settle();

        // Typing, with some words formatted
        var text = Saved().Elements.First(e => e.Kind == "text");
        c.Pick([text.Id]);
        c.StartTyping();
        c.EndTyping();
        Check("editor: opening the words and leaving changes nothing", Saved().Elements.First(e => e.Kind == "text").Spans == null);
        c.StartTyping();
        var box = c.WordsBox!;
        box.Document = new(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("One two")))
        {
            FontFamily = box.Document.FontFamily, FontSize = box.Document.FontSize, FontWeight = box.Document.FontWeight, FontStyle = box.Document.FontStyle, Foreground = box.Document.Foreground,
        };
        box.Selection.Select(box.Document.ContentStart.GetPositionAtOffset(6)!, box.Document.ContentEnd);
        box.Selection.ApplyPropertyValue(System.Windows.Documents.TextElement.ForegroundProperty, RGBA.Hex("#F2B84B")!.Brush);
        System.Windows.Documents.EditingCommands.ToggleUnderline.Execute(null, box);
        c.EndTyping(); await Settle();
        text = Saved().Elements.First(e => e.Kind == "text");
        Check("editor: typed words are saved, with their formatting: " + string.Join("|", (text.Spans ?? []).Select(s => s.Text)), text.Text == "One two"
            && text.Spans is [{ Text: "One ", Color: null, Underline: null }, { Text: "two", Underline: true, Color.HexString: "#F2B84B" }]);
        var before = Json.Write(text.Spans);
        c.StartTyping();
        var read = RichWords.Read(c.WordsBox!);
        c.EndTyping();
        Check("editor: formatted words open as they were saved", read.Text == "One two" && Json.Write(read.Spans) == before);
        Check("formatting follows a plain edit", RichWords.Refit(text.Spans, "One more two") is [{ Text: "One more " }, { Text: "two", Underline: true }]);
        c.Pick([shape]);
        await Settle();
        var all = (FrameworkElement)w.Content;
        Save(all, (int)all.ActualWidth, (int)all.ActualHeight, Path.Combine(folder, "editor.png"));
        c.Pick([text.Id]); c.StartTyping(); c.Guides = true; await Settle();
        Save(all, (int)all.ActualWidth, (int)all.ActualHeight, Path.Combine(folder, "editor-words.png"));
        c.EndTyping();

        Find<StepList>(w).First().Add(SwiftEnum.Of("stageMessage", "From the slide"));
        Check("editor: a slide's steps are saved", Saved().Actions is [{ Case: "stageMessage" }]);
        Live.Shared.Trigger(new(id, 0));
        Check("editor: they run when it goes live", Live.Shared.StageMessage == "From the slide");
        Live.Shared.Perform("hideStageMessage");
        lib.Undo(); await Settle();
        Check("editor: undo takes the step off", Saved().Actions.Count == 0 && Find<StepList>(w).First().Children.Count == 2);

        // Slides
        int n = P().Groups[0].Slides.Count;
        Guid first = Saved().Id, second = Saved(1).Id;
        ed.MoveSlide(first, second, true);
        Check("editor: slides can be reordered", Saved().Id == second && Saved(1).Id == first);
        lib.Undo();
        ed.NewSlide(P().Groups[0].Id); await Settle();
        Check("editor: a new slide comes after this one", P().Groups[0].Slides.Count == n + 1 && Saved(1).PlainText == "");
        lib.Undo();
        Saved().Notes = "kept";
        int slideCount = P().Ordered().Count;
        LyricParser.Merge(P(), LyricParser.Write(P()).Replace("One two", "One two three"), 0);
        Check("edit as text changes only the words", P().Ordered().Count == slideCount && Saved() is { Notes: "kept", Elements.Count: > 1 } && Saved().PlainText == "One two three");
        w.ShowState(false, false);
    }

    /// How much light is on a slide, in each of `parts` equal columns or, going down, rows.
    static double[] Light(Action<System.Windows.Media.DrawingContext> draw, int parts = 1, bool down = false)
    {
        var v = new System.Windows.Media.DrawingVisual();
        using (var dc = v.RenderOpen()) { dc.PushTransform(new System.Windows.Media.ScaleTransform(0.25, 0.25)); draw(dc); dc.Pop(); }
        var b = new System.Windows.Media.Imaging.RenderTargetBitmap(480, 270, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        b.Render(v);
        var px = new byte[480 * 270 * 4];
        b.CopyPixels(px, 480 * 4, 0);
        var o = new double[parts];
        for (int i = 0; i < px.Length; i += 4) o[down ? i / 4 / 480 * parts / 270 : i / 4 % 480 * parts / 480] += px[i + 1] / 255.0;
        return o;
    }

    static async Task Effects(string folder, MainWindow w, Guid id)
    {
        var lib = Store.Shared; var live = Live.Shared;
        const string words = "Morning light on the hill\nEvening rest in the valley";
        var plain = new TextStyle { Font = "Segoe UI", Size = 90, Shadow = false };
        TextStyle Look(Action<TextStyle> a) { var s = plain.Clone(); a(s); return s; }
        var all = new Rect(120, 90, 1680, 900);
        double[] Lit(TextStyle st, int parts = 1, string text = words, bool down = false) => Light(dc => Draw.Words(dc, text, st, all), parts, down);
        double usual = Lit(plain)[0];
        Check("effects: glow adds light", Lit(Look(s => s.Glow = new()))[0] > usual * 1.3);
        Check("effects: a box behind each line", Lit(Look(s => s.LineBox = new() { Color = RGBA.White }))[0] > usual * 2);
        var faded = Lit(Look(s => s.Gradient = new() { Color = RGBA.Black, Angle = 0 }), 2);
        Check("effects: words fade to a second color", faded[0] > faded[1] * 1.8);
        Check("effects: pieces draw what the whole does", Math.Abs(Lit(Look(s => s.LineBox = new() { Color = RGBA.Clear }))[0] - usual) < usual * 0.06);
        var normal = Draw.Layout("Morning light", plain, 90, 1680, null);
        var spaced = Draw.Layout("Morning light", Look(s => s.Tracking = 20), 90, 1680, null);
        Check("effects: space between letters", Math.Abs(spaced.Width - normal.Width - 12 * 20) < 12);
        Check("effects: spaced words still wrap and fit", Draw.Layout(words, Look(s => s.Tracking = 40), 90, 900, null) is { Broken: var broken, Widest: <= 901 } && broken.Split('\n').Length > 3
            && Draw.Shrink("Unbreakablewordwithoutspaces", Look(s => s.Tracking = 40), all, null) < 1);
        var two = Lit(Look(s => s.Tracking = 20), 2, "ooo ooo");
        Check("effects: spaced words stay centered", Math.Abs(two[0] - two[1]) < two[0] * 0.03);
        Check("effects: lists", Draw.Ready("One\n\nTwo", Look(s => s.List = "number")).Text == "1.  One\n\n2.  Two" && Draw.Ready("One\ntwo", Look(s => { s.List = "letter"; s.Uppercase = true; })).Text == "a.  ONE\nb.  TWO");

        // Scrolling
        var ticker = Look(s => s.Scroll = new() { Speed = 1000, Gap = 3000 });
        var at = new DateTime(2026, 1, 1);
        double[] Ran(double secs) { var p = new Playback { Frozen = at.AddSeconds(secs) }; var o = Light(dc => Draw.Words(dc, words, ticker, all, null, null, p), 4); return [.. o, p.Moving ? 1 : 0]; }
        Check("effects: scrolling words move and keep moving", Enumerable.Range(0, 6).Select(i => string.Join(",", Ran(i * 0.7).Select(x => Math.Round(x)))).Distinct().Count() > 3 && Ran(0)[4] == 1 && Ran(1)[4] == 1);

        // Animation
        double Frame(TextAnimation a, double t, List<double>? clicks = null, double? gone = null, Action<Playback>? see = null, string text = words)
        {
            var p = new Playback { Start = at, Frozen = at.AddSeconds(t), Clicks = clicks?.Select(c => at.AddSeconds(c)).ToList(), End = gone is { } g ? at.AddSeconds(g) : null };
            double o = Light(dc => Draw.Words(dc, text, plain, all, null, a, p))[0];
            see?.Invoke(p);
            return o;
        }
        bool good = true;
        foreach (var (title, a) in TextAnimation.Presets.Where(p => p.Look.Start == "withSlide"))
        {
            bool ends = true;
            double none = Frame(a, 0), some = Frame(a, 0.45), done = Frame(a, 9, null, null, p => ends = p.Moving == (a.Motion != "none"));
            bool ok = none < usual * 0.1 && some > none && Math.Abs(done - usual) < usual * 0.12 && ends;
            if (!ok) report.Add($"      {title}: {none:0} {some:0} {done:0} of {usual:0}, ends {ends}");
            good &= ok;
        }
        Check("animation: every ready-made one arrives, then rests", good);
        Check("animation: words out of focus are as bright as in focus", Frame(TextAnimation.Presets.First(p => p.Look.Effect == "blur").Look, 0.9) > usual * 0.85);
        var each = TextAnimation.Presets.First(p => p.Look.Start == "onClick").Look;
        double one = Frame(each, 5, [1]), both = Frame(each, 5, [1, 2]);
        Check("animation: a line each Next", Frame(each, 5, []) < 1 && one > usual * 0.3 && one < usual * 0.7 && Math.Abs(both - usual) < usual * 0.06 && each.Steps(words) == 2 && each.Steps("One\n\nTwo\n") == 2);
        var leaves = Json.Copy(TextAnimation.Presets[0].Look); leaves.BuildOut = true;
        Check("animation: words leave the same way", Frame(leaves, 20, null, 20) > usual * 0.9 && Frame(leaves, 20.35, null, 20) < usual * 0.8 && Frame(leaves, 25, null, 20) < 1);
        Check("animation: orders", new TextAnimation { Order = "reverse" }.Rank(0, 5) == 4 && new TextAnimation { Order = "center" }.Rank(2, 5) == 0
            && Enumerable.Range(0, 9).Select(i => new TextAnimation { Order = "random" }.Rank(i, 9)).Order().SequenceEqual(Enumerable.Range(0, 9)));

        // In a window
        var host = new LayerHost();
        var shown1 = new Window { Content = host, Width = 400, Height = 250, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        shown1.Show();
        Playback Put(int n)
        {
            var p = new Playback { Start = DateTime.Now };
            var slide = Slide.Of(words); slide.Elements[0].Build = leaves.Own;
            host.Set(n, "", () => CanvasView.Of(slide, lib.DefaultTheme, false, false, p), new("cut", 0), false);
            return p;
        }
        var first = Put(1);
        await Task.Delay(300);
        bool moved = first.Moving;
        await Task.Delay(1500);
        moved &= !first.Moving;
        Put(2);
        await Task.Delay(150);
        bool together = host.Children.Count == 2;
        await Task.Delay(1500);
        Check("animation: words move on a screen, rest, and leave as the next come in", moved && together && host.Children.Count == 1);
        shown1.Close();

        // On a slide, in the Mac app's format
        Presentation P() => lib.Presentation(id)!;
        var kept = Json.Write(P());
        w.ShowState(true, false);
        var ed = w.EditSlide(P(), P().Groups[0].Slides[0]);
        async Task Settle() { await Task.Delay(300); w.UpdateLayout(); }
        await Settle();
        ed.Canvas.Pick([ed.Canvas.Slide.Elements.First(e => e.Kind == "text").Id]);
        ed.Animate(each.Own, false);
        await Settle();
        var saved = P().Groups[0].Slides[0].Elements.First(e => e.Kind == "text");
        Check("animation: saved as the Mac app does", Json.Write(saved).Contains("\"own\"") && Json.Write(saved).Contains("\"_0\"") && TextAnimation.For(saved, new()) is { Start: "onClick", Unit: "line" }
            && TextAnimation.For(Json.Read<SlideElement>("""{"style":{"animation":{"unit":"all"}}}"""), new()) is { Unit: "all", Duration: 0.6 });
        Save((FrameworkElement)w.Content, 1440, 900, Path.Combine(folder, "animation.png"));
        Find<System.Windows.Controls.ScrollViewer>(ed).First(v => v.ActualWidth is > 250 and < 310).ScrollToVerticalOffset(250);
        await Settle();
        Save((FrameworkElement)w.Content, 1440, 900, Path.Combine(folder, "effects-panel.png"));

        lib.Edit(P(), () => saved.Text = "First line\nSecond line");
        live.Trigger(new(id, 0));
        live.Perform("next");
        bool stays = live.Slide!.Index == 0 && live.SlideClicks.Count == 1;
        live.Perform("next");
        stays &= live.Slide!.Index == 0 && live.SlideClicks.Count == 2;
        lib.Edit(P(), () => saved.Text = "First line\nSecond words");
        stays &= live.SlideClicks.Count == 2;
        live.Perform("next");
        Check("animation: Next brings in each line, then moves on", stays && live.Slide!.Index == 1 && live.SlideClicks.Count == 0);
        ed.EverySlide();
        var theme = lib.ThemeFor(P());
        Check("animation: one for every slide", theme.Text.Animation is { Start: "onClick" } && lib.BaseTheme(P()).Text.Animation == null && P().Groups.SelectMany(g => g.Slides).All(s => s.Elements.All(e => TextAnimation.For(e, theme.Text)?.Start == "onClick")));
        var back = Json.Read<Presentation>(kept);
        lib.Edit(P(), () => { P().Groups = back.Groups; P().Build = null; });
        live.Perform("clearAll");
        w.ShowState(false, false);

        // A picture of each
        var looks = new (string, TextStyle)[] { ("Glow", Look(s => s.Glow = new() { Radius = 30 })), ("Fades to a color", Look(s => { s.Gradient = new() { Color = RGBA.Hex("#F2B84B")! }; s.Shadow = true; })), ("A box behind\neach line", Look(s => s.LineBox = new() { Color = RGBA.Hex("#27415A")! })),
            ("Spaced out", Look(s => { s.Tracking = 24; s.Outline = 4; s.OutlineColor = RGBA.Hex("#4FA3E0")!; })), ("One\nTwo", Look(s => s.List = "bullet")), ("Hard shadow", Look(s => { s.Shadow = true; s.ShadowStyle = new() { Blur = 0, X = 8, Y = 8, Color = RGBA.Hex("#E07B39")! }; })) };
        void Sheet(string file, Action<System.Windows.Media.DrawingContext, int, Rect> cell)
        {
            var v = new CanvasView(dc =>
            {
                dc.DrawRectangle(RGBA.Hex("#2E2E2E")!.Brush, null, new(0, 0, Draw.W, Draw.H));
                for (int i = 0; i < 6; i++) cell(dc, i, new(20 + i % 3 * 635, 20 + i / 3 * 530, 610, 500));
            });
            v.Measure(new(1280, 720)); v.Arrange(new(0, 0, 1280, 720));
            Save(v, 1280, 720, Path.Combine(folder, file));
        }
        Sheet("effects.png", (dc, i, r) => Draw.Words(dc, looks[i].Item1, looks[i].Item2, r));
        string[] shown = ["Words rise", "Letters pop", "Focus in", "Wipe on", "Lines slide in", "Zoom and focus"];
        Sheet("animations.png", (dc, i, r) => Draw.Words(dc, "Morning light on the hill\nEvening rest", Look(s => { s.Size = 72; s.Shadow = true; }), r, null, TextAnimation.Presets.First(p => p.Title == shown[i]).Look, new() { Start = at, Frozen = at.AddSeconds(0.4) }));
    }

    static async Task LowerThirds(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        const string words = "Morning light\nEvening rest in the valley";
        var d = LowerThird.Starters()[0];
        d.Accent = null; d.TextBuild = null;
        var saved = Json.Copy(d);
        Check("lower thirds: no accent stays that way, a missing one is the usual one", saved is { Accent: null, TextBuild: null } && Json.Read<LowerThird>("""{"name":"From a Mac"}""") is { Accent: not null, TextBuild.Effect: "rise", Line1.Size: 54 });
        Check("lower thirds: the first line and the rest", d.Lines("A\n\nB\nC") == ("A", "B\nC") && LowerThird.Starters()[1].Lines("A\nB") == ("A\nB", ""));
        var bar = d.BarFor(words);
        Check("lower thirds: the bar fits the words", bar.X == 96 && bar.Bottom == 990 && bar.Width > 400 && bar.Width < 900 && d.BarFor(words + " with a great deal more to say than would ever go on one line of it").Width == 1180);
        d.Position = "right";
        Check("lower thirds: from the right", Math.Abs(d.BarFor(words).Right - (1920 - 96)) < 0.01);

        var at = new DateTime(2026, 1, 1);
        foreach (var s in LowerThird.Starters())
        {
            double Seen(double t, double? gone = null)
            {
                var p = new Playback { Start = at, Frozen = at.AddSeconds(t), End = gone is { } g ? at.AddSeconds(g) : null };
                return Light(dc => { dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new(0, 0, 1920, 1080)); s.Draw(dc, words, p); })[0];
            }
            double empty = 480 * 270, there = empty - Seen(9);
            Check($"lower thirds: {s.Name} comes in and goes out", empty - Seen(0) < there * 0.02 && empty - Seen(0.25) > there * 0.1 && there > 1000 && empty - Seen(12, 11) < 1);
        }

        // The editor
        var w = LowerThirdEditor.Window(null);
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = w.Top = -20000; w.ShowActivated = false;
        w.Show();
        var e = (LowerThirdEditor)w.Content;
        e.New(LowerThird.Starters()[0]);
        async Task Settle() { await Task.Delay(300); w.UpdateLayout(); }
        await Settle();
        LowerThird D() => lib.Show.LowerThirds.First(l => l.Id == e.Chosen);
        var r = e.Canvas.Slide.Elements[0].Box;
        var mid = new Point(r.X + r.W / 2, r.Y + r.H / 2);
        e.Canvas.Snap = false;
        e.Canvas.Press(mid); e.Canvas.Drag(mid + new Vector(104, -110), false); e.Canvas.Release();
        Check("lower thirds: dragging moves the bar", D() is { Margin: 200, Bottom: 200, GrowsWithText: true, Height: 180 });
        lib.Undo(); await Settle();
        Check("lower thirds: undo puts it back", D() is { Margin: 96, Bottom: 90 });
        Save((FrameworkElement)w.Content, (int)w.ActualWidth, (int)w.ActualHeight, Path.Combine(folder, "lower-thirds.png"));

        // On the stream
        var look = lib.CurrentLook;
        var kept = Json.Write(look.Screens);
        var stream = lib.Show.Screens.First(s => s.Role != "stage" && look.For(s.Id).ThemeID != null).Id;
        e.Use(stream, true);
        Check("lower thirds: a look's screen takes one", lib.CurrentLook.For(stream) is { LowerThirdID: { } used, ThemeID: not null } && used == e.Chosen);
        var view = new ScreenView(stream);
        var shown = new Window { Content = view, Width = 660, Height = 400, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        shown.Show();
        double[] On()
        {
            view.UpdateLayout();
            return Light(dc => dc.DrawRectangle(new System.Windows.Media.VisualBrush(view), null, new(0, 0, 1920, 1080)), 3, true);
        }
        var song = lib.Presentations.First(p => p.Name.StartsWith("Amazing"));
        live.Trigger(new(song.Id, 0));
        await Task.Delay(2000);
        var lit = On();
        Save(view, (int)view.ActualWidth, (int)view.ActualHeight, Path.Combine(folder, "lower-third-stream.png"));
        Check($"lower thirds: the words show in the bar ({lit[0]:0} {lit[1]:0} {lit[2]:0})", lit[2] > 100 && lit[0] < 1 && lit[1] < 1);
        live.Trigger(new(song.Id, 1));
        await Task.Delay(1800);
        live.Perform(SwiftEnum.Of("clear", "slide"));
        await Task.Delay(1200);
        Check("lower thirds: it leaves with the words", On().Sum() < 1);
        shown.Close();
        e.Delete();
        Check("lower thirds: deleting one takes it off its looks", lib.Show.LowerThirds.Count == 0 && lib.CurrentLook.For(stream) is { LowerThirdID: null, ThemeID: not null });
        lib.EditShow(_ => lib.CurrentLook.Screens = Json.Read<Dictionary<Guid, ScreenLook>>(kept));
        live.Perform("clearAll");
        w.Close();
    }

    // Files like ProPresenter's, written here with made-up words

    static byte[] F(int field, params byte[][] parts)
    {
        var body = parts.SelectMany(p => p).ToArray();
        return [.. V((ulong)field << 3 | 2), .. V((ulong)body.Length), .. body];
    }
    static byte[] V(ulong v)
    {
        var o = new List<byte>();
        for (; v > 127; v >>= 7) o.Add((byte)(v | 128));
        return [.. o, (byte)v];
    }
    static byte[] F(int field, string s) => F(field, System.Text.Encoding.UTF8.GetBytes(s));
    static byte[] N(int field, int v) => [.. V((ulong)field << 3), .. V((ulong)v)];
    static byte[] D(int field, double v) => [.. V((ulong)field << 3 | 1), .. BitConverter.GetBytes(v)];

    static async Task UpdatesWork(string folder)
    {
        var feed = new Uri("https://service.example.org/downloads/");
        var setup = System.Text.Encoding.UTF8.GetBytes("a made-up installer for the checks");
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(setup)).ToLowerInvariant();
        string List(string version, string file, string s, long n) => $$"""{"apps":{"servicesync":{"version":"99.0.0"},"presenter":{"name":"HCOG Presenter","version":"{{version}}","file":"{{file}}","sha256":"{{s}}","size":{{n}},"notes":"Better" """ + "}}}";
        var mine = new Version(1, 2, 3);
        var o = Updates.Read(List("1.3.0", "HCOG-Presenter-Setup-1.3.0.exe", sha, setup.Length), feed, mine);
        Check("updates: a newer version is offered, from the same folder", o is { Notes: "Better" } && o.Version == new Version(1, 3, 0) && o.File.AbsoluteUri == "https://service.example.org/downloads/HCOG-Presenter-Setup-1.3.0.exe");
        Check("updates: the same or an older version isn't", Updates.Read(List("1.2.3", "a.exe", sha, 1), feed, mine) == null && Updates.Read(List("1.1.9", "a.exe", sha, 1), feed, mine) == null);
        Check("updates: a file somewhere else, or without its SHA-256, isn't", Updates.Read(List("2.0.0", "../x.exe", sha, 1), feed, mine) == null
            && Updates.Read(List("2.0.0", "https://elsewhere.example/x.exe", sha, 1), feed, mine) == null && Updates.Read(List("2.0.0", "a.zip", sha, 1), feed, mine) == null
            && Updates.Read(List("2.0.0", "a.exe", "", 1), feed, mine) == null && Updates.Read("not json", feed, mine) == null && Updates.Read("{}", feed, mine) == null);
        Check("updates: the planner's server, else the church's", Updates.Feed("service.example.org/plan").AbsoluteUri == "https://service.example.org/plan/downloads/"
            && Updates.Feed("").AbsoluteUri == Updates.DefaultFeed && Updates.Mine >= new Version(0, 2, 0) && !Updates.Installed);

        // A small server with the list and the installer, one of them damaged
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        var here = new Uri($"http://127.0.0.1:{port}/downloads/");
        string list = List("99.0.0", "Setup 99.exe", sha, setup.Length);
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var c = await server.AcceptTcpClientAsync();
                    var s = c.GetStream();
                    var buf = new byte[8192];
                    var ask = System.Text.Encoding.ASCII.GetString(buf, 0, await s.ReadAsync(buf));
                    var b = ask.StartsWith("GET /downloads/latest.json ") ? System.Text.Encoding.UTF8.GetBytes(list)
                        : ask.StartsWith("GET /downloads/Setup%2099.exe ") ? setup : ask.StartsWith("GET /downloads/Bad.exe ") ? [.. setup.Take(setup.Length - 1), (byte)'?'] : null;
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(b != null ? "200 OK" : "404 No")}\r\nContent-Length: {b?.Length ?? 0}\r\nConnection: close\r\n\r\n"));
                    if (b != null) await s.WriteAsync(b);
                }
            }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException or IOException) { }
        });
        try
        {
            bool told = false;
            Updates.Shared.Changed += () => told = true;
            var found = await Updates.Shared.Look(here);
            Check("updates: the list on the server is read", found?.Version == new Version(99, 0, 0) && Updates.Shared.Found == found && told);
            var into = Path.Combine(folder, "update");
            var got = await Updates.Download(found!, into);
            Check("updates: the installer is downloaded and checked", File.ReadAllBytes(got).SequenceEqual(setup) && Path.GetFileName(got) == "Setup 99.exe" && !File.Exists(got + ".part"));
            bool refused = false;
            try { await Updates.Download(found! with { File = new Uri(here, "Bad.exe") }, into); } catch (IOException) { refused = true; }
            Check("updates: a damaged download is refused", refused && !File.Exists(Path.Combine(into, "Bad.exe")));
            list = "{}";
            Check("updates: none when the list has none", await Updates.Shared.Look(here) == null && Updates.Shared.Found == null);
        }
        finally { server.Stop(); }
    }

    static async Task PlannerWork(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared; var planner = Planner.Shared;
        live.Perform("clearAll");
        var had = lib.Presentations.Select(p => p.Id).ToHashSet();
        Check("planner: off at first, and only encrypted", NetAccess.Shared.PlannerAddress == "" && planner.Status == "Off" && Planner.Address("http://service.example.org") == null
            && Planner.Address("service.example.org/plan/")?.AbsoluteUri == "https://service.example.org/plan/");
        const string key = "a-made-up-key-for-the-checks-1234";
        string Plans(int req, int rev, string first, string items) => $$"""{"ok":true,"site":"Test","plans":[{"id":"p1","date":"2030-01-06","title":"Sunday","start":"10:00","req":{{req}},"items":[{{items}}]}],"songs":[{"id":7,"rev":{{rev}},"name":"12 Hill Hymn (Test)","groups":[{"name":"Verse 1","slides":[["{{first}}","Second line"],["Third line"]]},{"name":"Refrain","slides":[["Sing on"]]}]}]}""";
        const string head = """{"t":"header","name":"Worship","who":"Ann","color":"#336699"}""", hymn = """{"t":"song","name":"12 Hill Hymn (Test)","songId":7}""", dox = """{"t":"song","name":"Doxology"}""",
            psalm = """{"t":"reading","name":"","ref":"Ps 23:1","tr":"KJV"}""", other = """{"t":"reading","name":"","ref":"Jean 3:16","tr":"LSG"}""", copied = """{"t":"song","name":"From the copy"}""";
        string now = Plans(1, 1, "First line", string.Join(",", head, hymn, dox, psalm, other, copied));
        // A song in the planner's copy of a ProPresenter library, and one whose name would put it somewhere else
        var old = File.ReadAllBytes(Path.Combine(folder, "workspace", "Libraries", "Songs", "Older.pro6"));
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(old)).ToLowerInvariant();
        var copies = $$"""{"ok":true,"files":[{"p":"Libraries/Test/From the copy.pro6","s":"{{sha}}","n":{{old.Length}},"m":0},{"p":"Libraries/../../planner-escaped.pro6","s":"{{sha}}","n":1,"m":0},{"p":"Themes/x/Theme","s":"{{sha}}","n":1,"m":0},{"p":"Media/Assets/x.png","s":"{{sha}}","n":1,"m":0},{"p":"Media/Assets/x.mp4","s":"{{sha}}","n":1,"m":0}]}""";
        bool onlyGet = true; int refused = 0;
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var c = await server.AcceptTcpClientAsync();
                    var s = c.GetStream();
                    var buf = new byte[8192];
                    var ask = System.Text.Encoding.ASCII.GetString(buf, 0, await s.ReadAsync(buf));
                    onlyGet &= ask.StartsWith("GET ");
                    bool ok = ask.Contains("Bearer " + key + "\r\n");
                    if (!ok) refused++;
                    var b = !ok ? "{}"u8.ToArray() : ask.Contains("backup_get") ? old : System.Text.Encoding.UTF8.GetBytes(ask.Contains("backup_list") ? copies : now);
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(ok ? "200 OK" : "403 No")}\r\nContent-Length: {b.Length}\r\nConnection: close\r\n\r\n"));
                    await s.WriteAsync(b);
                }
            }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException or IOException) { }
        });
        async Task<bool> Soon(Func<bool> yes) { for (int i = 0; i < 60 && !yes(); i++) await Task.Delay(50); return yes(); }
        async Task Again(string s) { now = s; planner.Apply(); await Soon(() => planner.Status.StartsWith("Connected")); }

        NetAccess.SavePlanner("http://127.0.0.1:" + port, "not-the-right-key-for-the-checks");
        planner.Apply();
        Check("planner: a wrong key is said", await Soon(() => planner.Status.Contains("refused")) && refused == 1);
        NetAccess.SavePlanner("http://127.0.0.1:" + port, key);
        Check("planner: the key isn't in the library or readable", !Json.Write(lib.Show).Contains(key) && !Json.Write(NetAccess.Shared).Contains(key));
        await Again(now);
        Playlist? Service() => lib.Show.Playlists.FirstOrDefault(p => p.Name == "2030-01-06 Sunday");
        Presentation? Hymn() => lib.Presentations.FirstOrDefault(p => p.Name == "12 Hill Hymn (Test)");
        Check("planner: a published service comes in, in order", Service() is { } sv && sv.Date == new DateTime(2030, 1, 6, 10, 0, 0)
            && sv.Items.Select(i => i.Kind.Case).SequenceEqual(["header", "presentation", "presentation", "presentation", "placeholder", "presentation"]) && sv.Items[0].Kind.Str() == "Worship · Ann");
        Check("planner: its songs, the library's own, and scripture", Hymn() is { } h && h.Groups.Select(g => g.Name).SequenceEqual(["Verse 1", "Refrain"]) && h.Groups[0].Slides.Count == 2 && Service()!.Items[1].PresentationID == h.Id
            && lib.Presentation(Service()!.Items[2].PresentationID)?.Name == "Doxology" && lib.Presentation(Service()!.Items[3].PresentationID)?.Name.Replace("Psalms", "Psalm").StartsWith("Psalm 23:1") == true);
        Presentation? FromCopy() => lib.Presentations.FirstOrDefault(p => p.Name == "From the copy");
        Check("planner: the old library's songs come over by themselves", FromCopy() is { } fc && Service()!.Items[5].PresentationID == fc.Id && planner.Status.Contains("1 song came")
            && new[] { "Libraries/Test/From the copy.pro6|", "Media/Assets/x.png|", "Themes/x/Theme|" }.All(p => NetAccess.Shared.PlannerCopied.Contains(p + sha)) && File.Exists(Path.Combine(ProPresenter.Kept, "Media", "Assets", "x.png")) && !File.Exists(Path.Combine(ProPresenter.Kept, "Media", "Assets", "x.mp4")));

        // Changed here, then published again
        Hymn()!.Groups[0].Slides[0].Notes = "Slowly";
        lib.EditShow(s => Service()!.Items.Insert(2, new() { Kind = SwiftEnum.Of("header", "Added here") }));
        int count = lib.Presentations.Count;
        await Again(Plans(1, 1, "First line", dox));
        Check("planner: nothing changes until it is published again", Service()!.Items.Count == 7);
        await Again(Plans(2, 2, "New first line", string.Join(",", hymn, dox, copied)));
        Check("planner: then it does, and what was added here stays", Service()!.Items.Select(i => i.Kind.Case == "presentation" ? lib.Presentation(i.PresentationID)!.Name : i.Kind.Str())
            .SequenceEqual(["12 Hill Hymn (Test)", "Added here", "Doxology", "From the copy"]) && lib.Presentations.Count == count);
        Check("planner: new words keep the slide's notes", Hymn()!.Groups[0].Slides[0] is { Notes: "Slowly", PlainText: "New first line\nSecond line" });
        live.Trigger(new(Hymn()!.Id, 0, Service()!.Id, 0));
        await Again(Plans(3, 3, "Later line", dox));
        Check("planner: nothing changes under a live slide", planner.Status.Contains("waits") && Service()!.Items.Count == 4 && Hymn()!.Groups[0].Slides[0].PlainText.StartsWith("New"));
        live.Perform("clearAll");
        await Again(Plans(4, 3, "Later line", string.Join(",", hymn, copied)));
        Check("planner: and does once it is off", Hymn()!.Groups[0].Slides[0].PlainText.StartsWith("Later") && Service()!.Items.Count == 3);

        // A song deleted here stays deleted, until the whole copy is brought in again
        lib.Delete(FromCopy()!);
        Planner.LookEvery = TimeSpan.Zero;
        await Again(Plans(4, 3, "Later line", string.Join(",", hymn, copied)));
        Planner.LookEvery = TimeSpan.FromMinutes(10);
        Check("planner: a song deleted here doesn't come back", FromCopy() == null);
        var r = await planner.Restore();
        await Again(now);
        Check("restore: old ProPresenter songs come from the planner's copy", r.Added.SequenceEqual(["From the copy"]) && Service()!.Items[^1].PresentationID == FromCopy()?.Id);
        Check("restore: nothing is written elsewhere or left behind", !File.Exists(Path.Combine(Path.GetTempPath(), "planner-escaped.pro6")) && !File.Exists(Path.Combine(Path.GetTempPath(), "..", "planner-escaped.pro6")) && Directory.GetDirectories(Path.GetTempPath(), "HCOG Presenter restore*").Length == 0);
        // An old copy inside another folder, as on a backup drive
        var again = await Importer.Run([folder]);
        Check("restore: services are found inside a backup folder", again.Playlists.Contains("Test service"));
        lib.Undo();
        Check("planner: is only read", onlyGet);
        var (form, _) = Dialogs.PlannerForm();
        var box = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = form, Width = 480 };
        System.Windows.Documents.TextElement.SetForeground(box, Ui.Ink);
        box.Measure(new(480, 900)); box.Arrange(new(box.DesiredSize)); box.UpdateLayout();
        Save(box, 480, (int)box.ActualHeight, Path.Combine(folder, "planner.png"));
        NetAccess.SavePlanner("", "");
        planner.Apply();
        server.Stop();
        Check("planner: turns off", planner.Status == "Off");
        foreach (var p in lib.Presentations.Where(p => !had.Contains(p.Id)).ToList()) lib.Delete(p);
        lib.EditShow(s => s.Playlists.Remove(Service()!));
    }

    static async Task Imports(string folder)
    {
        var lib = Store.Shared;
        const string rtf = @"{\rtf1\ansi\ansicpg1252{\fonttbl\f0\fnil\fcharset0 Georgia-Bold;}{\colortbl;\red255\green0\blue0;}{\*\expandedcolortbl;;}\pard\qc\f0\fs100 \cf1 ";
        byte[] Text(string words, double y, params byte[][] chords) => F(1, F(1,
            F(3, F(1, D(1, 0), D(2, y)), F(2, D(1, 960), D(2, 270))), F(13, F(3, [F(1, F(9, "Georgia")), .. chords]), F(5, rtf + words + "}"), N(6, 2))));
        byte[] Cue(string id, bool on, params byte[][] texts) => F(13, F(1, F(1, id)), N(12, on ? 1 : 0),
            F(10, N(9, 11), F(23, F(2, F(1, [.. texts, F(6, D(1, 960), D(2, 540))]), F(2, F(1, rtf + "Softly}"))))),
            F(10, N(9, 2), F(20, F(5, F(2, F(1, "file:///Users/someone/none.mp4"), F(4, F(2, "Media/hill.png")))))));
        byte[] Group(string id, string name, params string[] cues) => F(12, [F(1, F(1, F(1, id)), F(2, name)), .. cues.Select(c => F(2, F(1, c)))]);
        byte[] Song(string name) =>
        [
            .. F(2, F(1, "song")), .. F(3, name), .. F(14, F(1, "A. Writer"), N(6, 1234)),
            .. F(11, F(1, F(1, "order")), F(2, "Sunday"), F(3, F(1, "g2")), F(3, F(1, "g1")), F(3, F(1, "g2"))),
            .. Group("g1", "Verse 1", "c1", "c2"), .. Group("g2", "Chorus", "c2"),
            .. Cue("c1", true, Text(@"Test words caf\'e9\" + "\n" + @"and it\uc0\u8217 s fine", 0, F(13, F(1, N(1, 5)), F(7, "G")))),
            .. Cue("c2", false, Text("Above", 0), Text(@"\super 1\nosupersub Below", 270)),
            .. Cue("c3", true, Text("Left over", 0)),
        ];
        // Pictures and a colored bar behind the words, as a theme leaves them in a song
        byte[] Bounds(double x, double y, double w, double h) => F(3, F(1, D(1, x), D(2, y)), F(2, D(1, w), D(2, h)));
        byte[] Pic(string rel, double x, double y, double w, double h) => F(1, F(1, F(2, "Back"), Bounds(x, y, w, h), F(9, F(3, F(2, F(4, N(1, 10), F(2, rel)))), N(4, 1))));
        byte[] Bar(double x, double y, double w, double h) => F(1, F(1, F(2, "Bar"), Bounds(x, y, w, h), F(9, F(1, D(1, 0), D(2, 0), D(3, 1), D(4, 1)), N(4, 1))));
        byte[] Pictured() =>
        [
            .. F(2, F(1, "pic")), .. F(3, "Pictured"), .. Group("p1", "Verse 1", "q1"),
            .. F(13, F(1, F(1, "q1")), N(12, 1), F(10, N(9, 11), F(23, F(2, F(1, Pic("Media/hill.png", 0, 0, 960, 540), Pic("Media/away.png", 0, 400, 960, 140),
                Bar(0, 500, 960, 40), Text("Pictured words", 0), N(4, 1), F(5, D(1, 0.2), D(4, 1)), F(6, D(1, 960), D(2, 540))))))),
        ];
        var ws = Path.Combine(folder, "workspace");
        foreach (var d in new[] { @"Libraries\Songs", "Playlists", "Media", @"Themes\Test Look\Assets" }) Directory.CreateDirectory(Path.Combine(ws, d));
        Save(new DrawingVisual(), 4, 4, Path.Combine(ws, "Themes", "Test Look", "Assets", "back.png"));
        File.WriteAllBytes(Path.Combine(ws, "Themes", "Test Look", "Theme"), [
            .. F(3, F(1, F(1, F(1, F(2, "Back"), Bounds(0, 0, 1920, 1080), F(9, F(3, F(2, F(4, N(1, 12), F(2, "Assets/back.png")))), N(4, 1)))), Text("Theme words", 300), F(6, D(1, 1920), D(2, 1080))), F(2, "Lyrics")),
            .. F(3, F(1, F(6, D(1, 1920), D(2, 1080))), F(2, "Empty"))]);
        string At(string name) => Path.Combine(ws, "Libraries", "Songs", name);
        Save(new DrawingVisual(), 4, 4, Path.Combine(ws, "Media", "hill.png"));
        File.WriteAllBytes(At("Test Song (Live) [feat.pro"), Song("Test Song"));
        File.WriteAllBytes(At("Cut short.pro"), Song("Cut short")[..300]);
        File.WriteAllBytes(At("Pictured.pro"), Pictured());
        File.WriteAllText(At("Broken.pro"), "not a presentation");
        string B64(string s) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s));
        File.WriteAllText(At("Older.pro6"), $"""
            <RVPresentationDocument CCLIAuthor="B. Writer" selectedArrangementID="a"><array rvXMLIvarName="groups"><RVSlideGrouping name="Verse 1" uuid="g" color="0 0 1 1"><array>
            <RVDisplaySlide enabled="true" notes="Slow"><array><RVTextElement><NSString rvXMLIvarName="RTFData">{B64(rtf + "Older words}")}</NSString></RVTextElement></array></RVDisplaySlide></array></RVSlideGrouping></array>
            <array rvXMLIvarName="arrangements"><RVSongArrangement name="Twice" uuid="a"><array rvXMLIvarName="groupIDs"><NSString>g</NSString><NSString>g</NSString></array></RVSongArrangement></array></RVPresentationDocument>
            """);
        byte[] Item(string name, byte[] what) => F(1, F(2, name), what);
        File.WriteAllBytes(Path.Combine(ws, "Playlists", "Library"), F(3, F(12, F(1, F(2, "Test service"), F(13,
            Item("Start", F(3, F(1, D(1, 1), D(4, 1)))), Item("Test Song", F(4, F(1, F(4, F(2, "Libraries/Songs/Test Song (Live) [feat.pro"))))), Item("Missing", F(4, F(1, F(4, F(2, "Libraries/Songs/Gone.pro"))))))))));

        int had = lib.Presentations.Count;
        var r = await Importer.Run([ws]);
        Check("import: songs and services come in, and a broken file is reported", r.Added.Order().SequenceEqual(["Cut short", "Older", "Pictured", "Test Song (Live)"]) && r.Playlists is ["Test service"]
            && r.Problems.Count == 2 && r.Problems.Any(p => p.StartsWith("Broken")) && r.Problems.Any(p => p.Contains("Missing")));
        var song = lib.Presentations.First(p => p.Name == "Test Song (Live)");
        Check("import: groups, order and leftover slides", song.Groups.Select(g => g.Name).SequenceEqual(["Verse 1", "Chorus", "Other Slides"]) && song.Ordered().Count == 4
            && song.Groups.SelectMany(g => g.Slides).Select(s => s.Id).Distinct().Count() == 4 && song is { Kind: "song", Ccli: { Author: "A. Writer", SongNumber: "1234" } });
        var s1 = song.Groups[0].Slides[0]; var s2 = song.Groups[0].Slides[1];
        Check("import: words, notes, chords and media", s1.PlainText == "Test words café\nand it’s fine" && s1 is { Notes: "Softly", Enabled: true, Media.Name: "hill.png" } && s1.Chords == "Test [G]words café\nand it’s fine");
        Check("import: one block of words follows the theme", s1.Elements is [{ Style: null, Box.IsSafe: true }]);
        Check("import: several keep their places and look", !s2.Enabled && s2.Elements is [_, { Text: "1 Below", Box: { X: 0, Y: 540, W: 1920, H: 540 }, Style: { Font: "Georgia", Weight: 700, Size: 100, HAlign: "center", VAlign: "bottom", Color.HexString: "#FF0000" } }]);
        var pictured = lib.Presentations.First(p => p.Name == "Pictured").Groups[0].Slides[0];
        Check("import: a song's pictures and bars stay behind its words", pictured.Elements is [{ Kind: "image", Box: { X: 0, Y: 0, W: 1920, H: 1080 } } hill, { Kind: "image" } away, { Kind: "shape", Fill.HexString: "#0000FF" }, { Kind: "text", Text: "Pictured words", Style.Font: "Georgia" }]
            && hill.ImagePath == Path.GetFullPath(Path.Combine(ws, "Media", "hill.png")) && away.ImagePath == Path.Combine(ProPresenter.Kept, "Media", "away.png") && pictured.Background is { R: > 0.19 and < 0.21 });
        Check("import: ProPresenter themes", r.Themes is ["Test Look · Lyrics"] && lib.Show.Themes.First(t => t.Name == "Test Look · Lyrics") is { Media.Name: "back.png", Text.Font: "Georgia", TextBox: { Y: 300, W: 960 } });
        var older = lib.Presentations.First(p => p.Name == "Older");
        Check("import: ProPresenter 6", older.Ordered().Count == 2 && older.Groups[0] is { Color.HexString: "#0000FF", Slides: [{ PlainText: "Older words", Notes: "Slow" }] });
        var service = lib.Show.Playlists.First(p => p.Name == "Test service");
        Check("import: the service holds the song", service.Items.Select(i => i.Kind.Case).SequenceEqual(["header", "presentation"]) && service.Items[1].PresentationID == song.Id);
        var again = await Importer.Run([ws]);
        Check("import: a second time adds nothing", again.Added.Count == 0 && again.Playlists.Count == 0 && again.Themes.Count == 0 && lib.Presentations.Count == had + 4);
        lib.Undo();
        Check("import: one undo takes it all back", lib.Presentations.Count == had && lib.Show.Playlists.All(p => p.Name != "Test service") && lib.Show.Themes.All(t => t.Name != "Test Look · Lyrics"));
        lib.Redo();
        Check("import: redo brings it back", lib.Presentations.Count == had + 4 && lib.Show.Playlists.First(p => p.Name == "Test service").Items.Count == 2);
        lib.Undo();
        lib.SaveNow();
    }

    // The remote, on this PC only

    static async Task Remote(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        Check("remote: off in a new library, and closed to other computers", !lib.Show.Control.HttpEnabled && !NetAccess.Shared.AllowOthers && !RemoteServer.Running);
        var access = Path.Combine(folder, "access.json");
        NetAccess.Open(access);

        System.Net.IPAddress here = System.Net.IPAddress.Loopback, phone = System.Net.IPAddress.Parse("192.168.1.20"), mine = System.Net.IPAddress.Parse("192.168.1.5");
        int Ask(string path, System.Net.IPAddress peer, string method = "GET", params string[] headers)
        {
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["host"] = "192.168.1.5:57133" };
            foreach (var x in headers) h[x.Split('=', 2)[0]] = x.Split('=', 2)[1];
            return RemoteApi.Respond(new(method, path, [], h, "", peer)).Status;
        }
        Check("remote: other computers are refused until allowed", !NetAccess.Shared.Allows(phone, mine) && NetAccess.Shared.Allows(here, here) && NetAccess.Shared.Allows(mine, mine));
        Check("remote: no password set means none from another computer", Ask("/api/status", here) == 200 && Ask("/api/status", phone) == 401);
        NetAccess.Save(true, ["192.168.1.20"], "a good one");
        Check("remote: only listed addresses", NetAccess.Shared.Allows(phone, mine) && NetAccess.Shared.Allows(phone.MapToIPv6(), mine.MapToIPv6()) && !NetAccess.Shared.Allows(System.Net.IPAddress.Parse("192.168.1.21"), mine));
        NetAccess.Open(access);
        Check("remote: the password is kept encrypted, outside the library", NetAccess.Shared.Password() == "a good one" && !File.ReadAllText(access).Contains("a good one"));
        Check("remote: the password is asked for", Ask("/api/status", phone) == 401 && Ask("/api/status", phone, "GET", "x-password=a good one") == 200 && Ask("/api/status", here) == 401);
        Check("remote: other websites are refused", Ask("/api/status", phone, "GET", "x-password=a good one", "origin=http://elsewhere.example") == 403
            && Ask("/api/status", phone, "GET", "x-password=a good one", "origin=null") == 403 && Ask("/api/status", phone, "GET", "x-password=a good one", "host=elsewhere.example") == 403
            && Ask("/api/command", phone, "POST", "x-password=a good one", "sec-fetch-site=cross-site") == 403);
        for (int i = 0; i < 5; i++) Ask("/api/status", phone, "GET", "x-password=guess");
        Check("remote: guessing locks that address out, and no other", Ask("/api/status", phone, "GET", "x-password=a good one") == 429 && Ask("/api/status", here, "GET", "x-password=a good one") == 200);
        NetAccess.Save(false, [], "");

        // Over the network, as a browser does it
        var find = new System.Net.Sockets.TcpListener(here, 0);
        find.Start();
        int port = ((System.Net.IPEndPoint)find.LocalEndpoint).Port;
        find.Stop();
        lib.EditShow(c => { c.Control.HttpEnabled = true; c.Control.HttpPort = port; }, false);
        Check("remote: starts", RemoteServer.Apply() == null && RemoteServer.Running);
        using var web = new System.Net.Http.HttpClient { BaseAddress = new($"http://127.0.0.1:{port}") };
        async Task<JsonNode> Get(string path) => JsonNode.Parse(await web.GetStringAsync(path))!;
        async Task<bool> Say(string command) => (await web.PostAsync("/api/command", new System.Net.Http.StringContent(command))).IsSuccessStatusCode;
        Check("remote: the page opens", (await web.GetStringAsync("/")).Contains("HCOG Presenter Remote"));
        Check("remote: the stage page opens, and only its data needs the password", (await web.GetStringAsync("/stage")).Contains("HCOG Presenter Stage") && Ask("/stage/", phone) == 200 && Ask("/stage", here, "POST") == 405 && Ask("/api/status", phone) == 401);
        var song = lib.Presentations.First(p => p.Name == "Doxology");
        Check("remote: a slide is put up", (await web.GetAsync($"/api/trigger?presentation={song.Id}&slide=2")).IsSuccessStatusCode && live.Slide is { Index: 1 } && live.Slide.PresentationID == song.Id);
        Check("remote: the status follows it", await Get("/api/status") is var st && (string)st["presentation"]! == "Doxology" && (int)st["slideNumber"]! == 2 && (string)st["current"]! == live.CurrentSlide!.Slide.PlainText);
        Check("remote: the slides are listed", ((JsonArray)(await Get("/api/presentation"))["slides"]!).Count == song.Ordered().Count);
        Check("remote: next, stage and clear", await Say("next") && live.Slide!.Index == 2 && await Say("stage Two minutes left") && live.StageMessage == "Two minutes left" && await Say("hide stage") && live.StageMessage == null && await Say("clear all") && live.Slide == null);
        var look = lib.Show.Looks[^1]; var was = lib.CurrentLook;
        Check("remote: looks by id and by name", await Say("look " + look.Id) && lib.CurrentLook == look && await Say("look " + was.Name) && lib.CurrentLook == was);
        Check("remote: nonsense changes nothing", !await Say("make coffee") && !await Say("slide 999999999999") && !await Say("item 0") && live.Slide == null);
        Check("commands: names, numbers and sections", Commands.Parse("song amazing grace 2") is [{ Case: "triggerSlide" } t] && t.Int("index") == 1 && Commands.Parse("playlist Sunday item 4 slide 2") is [{ Case: "triggerPlaylistItem" } i2] && i2.Int("item") == 3
            && Commands.Parse("go to the chorus") is [{ Case: "triggerGroup" } g] && g.Str("name") == "chorus");
        lib.Undo(); lib.Redo();
        Check("remote: undo leaves it on", lib.Show.Control.HttpEnabled);
        lib.EditShow(c => { c.Control.HttpEnabled = false; c.Control.HttpPort = 57133; }, false);
        RemoteServer.Apply();
        bool gone = false;
        try { await web.GetStringAsync("/"); } catch (System.Net.Http.HttpRequestException) { gone = true; }
        Check("remote: stops when turned off", gone);

        var (form, _) = Dialogs.RemoteForm();
        var b = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = form, Width = 520 };
        System.Windows.Documents.TextElement.SetForeground(b, Ui.Ink);
        b.Measure(new(520, 900)); b.Arrange(new(b.DesiredSize)); b.UpdateLayout();
        Save(b, 520, (int)b.ActualHeight, Path.Combine(folder, "remote.png"));
    }

    static async Task SendText(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        async Task<string> Got(string answer = "")
        {
            using var c = await server.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(8));
            if (answer != "") await c.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(answer));
            return await new StreamReader(c.GetStream()).ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
        SwiftEnum T(string kind, string text, int? at = null) => Steps.Text(kind, "127.0.0.1", at ?? port, text);
        live.Run([T("sendTCP", "one"), T("sendTCP", "two"), T("sendRossTalk", "GPI 3")]);
        Check("send text: in order, a line each", await Got() == "one\r\n" && await Got() == "two\r\n" && await Got() == "GPI 3\r\n");
        var heard = Got("OK then\r\nmore");
        var sent = await Sender.Send(T("sendTCP", "hello")); await heard;
        Check("send text: says what came back", sent is (true, "Sent. It answered: OK then"));
        using (var desk = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0)))
        {
            live.Perform(T("sendUDP", "lights up", ((System.Net.IPEndPoint)desk.Client.LocalEndPoint!).Port));
            Check("send text: over UDP", System.Text.Encoding.UTF8.GetString((await desk.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5))).Buffer) == "lights up");
        }
        lib.EditShow(s => { s.Control.TcpEnabled = true; s.Control.TcpPort = port; }, false);
        Check("send text: never to itself", await Sender.Send(T("sendTCP", "macro x")) is (false, var why) && why.Contains("come back") && !server.Pending());
        lib.EditShow(s => { s.Control.TcpEnabled = false; s.Control.TcpPort = 57130; }, false);
        server.Stop();
        Check("send text: says when nothing is there", !(await Sender.Send(T("sendTCP", "x"))).Ok && !(await Sender.Send(Steps.Text("sendTCP", "", 0, "x"))).Ok);
        Check("send text: steps read well and are saved as the Mac app's", new[] { T("sendTCP", "a b"), T("sendUDP", "a b"), T("sendRossTalk", "GPI 1") }.All(a => Steps.HasDetails(a) && Steps.Tag(a) != "Mac only" && Steps.Say(a).StartsWith("Send \"")
            && Dialogs.TextForm(a).Read() is ({ } same, null) && Json.Write(same) == Json.Write(a)) && T("sendRossTalk", "GPI 1").Str("command") == "GPI 1" && Dialogs.TextForm(T("sendTCP", " ")).Read().Item2 != null);
        var ask = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = Dialogs.TextForm(Steps.Text("sendTCP", "192.168.1.30", 9000, "CUE 4 GO")).Body, Width = 440 };
        System.Windows.Documents.TextElement.SetForeground(ask, Ui.Ink);
        ask.Measure(new(440, 900)); ask.Arrange(new(ask.DesiredSize)); ask.UpdateLayout();
        Save(ask, 440, (int)ask.ActualHeight, Path.Combine(folder, "text-step.png"));
    }

    static async Task PlainText()
    {
        var lib = Store.Shared; var live = Live.Shared;
        live.Perform("clearAll");
        var song = lib.Presentations.First(p => p.Name == "Doxology");
        bool Up(int i) => live.Slide is { } s && s.PresentationID == song.Id && s.Index == i;
        Check("text: off in a new library", !lib.Show.Control.TcpEnabled && !lib.Show.Control.UdpEnabled && Json.Read<ControlSettings>("{}") is { TcpEnabled: false, UdpEnabled: false });
        int tcp, udp;
        using (var find = new System.Net.Sockets.UdpClient(0, System.Net.Sockets.AddressFamily.InterNetwork)) udp = ((System.Net.IPEndPoint)find.Client.LocalEndPoint!).Port;
        var find2 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        find2.Start(); tcp = ((System.Net.IPEndPoint)find2.LocalEndpoint).Port;
        lib.EditShow(s => { s.Control.TcpEnabled = s.Control.UdpEnabled = true; s.Control.TcpPort = tcp; s.Control.UdpPort = udp; }, false);
        Check("text: says when a port is taken", Equipment.Apply()?.Contains($"using port {tcp}") == true);
        find2.Stop();
        Check("text: starts", Equipment.Apply() == null);

        // Returns what came back, and whether the other end hung up
        async Task<(string Said, bool Closed)> Tell(System.Net.Sockets.NetworkStream s, string words, int answers)
        {
            await s.WriteAsync(System.Text.Encoding.UTF8.GetBytes(words));
            var all = ""; var buf = new byte[1024];
            try
            {
                while (all.Split('\n').Length <= answers)
                {
                    int n = await s.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(4));
                    if (n == 0) return (all, true);
                    all += System.Text.Encoding.UTF8.GetString(buf, 0, n);
                }
            }
            catch (IOException) { return (all, true); }
            catch (TimeoutException) { }
            return (all, false);
        }
        using var desk = new System.Net.Sockets.TcpClient("127.0.0.1", tcp);
        Check("text: a command on each line, answered", await Tell(desk.GetStream(), "song Doxology\r\nnext\r\n\r\nmake coffee\n", 3) is ("OK\r\nOK\r\nERR unknown command\r\n", false) && Up(1));
        Check("text: a line that comes in pieces", await Tell(desk.GetStream(), "prev", 0) is ("", false) && Up(1) && (await Tell(desk.GetStream(), "ious\n", 1)).Said == "OK\r\n" && Up(0));
        using (var page = new System.Net.Sockets.TcpClient("127.0.0.1", tcp))
            Check("text: a web page can't use it", await Tell(page.GetStream(), "POST / HTTP/1.1\r\nHost: x\r\n\r\nclear all\r\n", 1) is ("", true) && Up(0));
        using (var odd = new System.Net.Sockets.TcpClient("127.0.0.1", tcp))
            Check("text: nor anything that isn't text", await Tell(odd.GetStream(), "\0\nclear all\n", 1) is ("", true) && Up(0));
        using var send = new System.Net.Sockets.UdpClient("127.0.0.1", udp);
        send.Send(System.Text.Encoding.UTF8.GetBytes("next\nstage Over UDP\0"));
        for (int i = 0; i < 40 && live.StageMessage == null; i++) await Task.Delay(50);
        Check("text: several lines over UDP", Up(1) && live.StageMessage == "Over UDP");
        var kept = lib.Show.Extra;
        lib.Show.Extra = new(kept ?? []) { ["mappings"] = System.Text.Json.JsonDocument.Parse("""[{"trigger":{"text":{"_0":"Sermon time "}},"action":{"stageMessage":{"_0":"Mapped"}}}]""").RootElement };
        Check("text: the Mac's own triggers", (await Tell(desk.GetStream(), "sermon TIME\n", 1)).Said == "OK\r\n" && live.StageMessage == "Mapped");
        lib.Show.Extra = kept;
        Equipment.TakeText("clear all"u8.ToArray(), System.Net.IPAddress.Parse("192.168.1.31"));
        Check("text: equipment that isn't listed is refused", Up(1) && Equipment.Heard.StartsWith("Refused"));
        lib.EditShow(s => { s.Control.TcpEnabled = s.Control.UdpEnabled = false; s.Control.TcpPort = 57130; s.Control.UdpPort = 57131; }, false);
        Equipment.Apply();
        Check("text: turning it off hangs up", (await Tell(desk.GetStream(), "", 1)).Closed && Up(1));
        live.Perform("clearAll"); live.Perform("hideStageMessage");
    }

    static async Task Web(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        string answer = "200 OK";
        async Task<string> Heard()
        {
            using var c = await server.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(8));
            var s = c.GetStream();
            var all = ""; var buf = new byte[4096];
            while (!all.Contains("\r\n\r\n") || all.Contains("Content-Length: 12") && !all.EndsWith('}'))
            {
                int n = await s.ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(8));
                if (n == 0) break;
                all += System.Text.Encoding.UTF8.GetString(buf, 0, n);
            }
            await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {answer}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
            return all;
        }
        var step = Steps.Http("POST", $"http://127.0.0.1:{port}/lights?key=secret", "{\"scene\": 4}");
        Check("web: a step reads well, and keeps its key to itself", Steps.Say(step) == $"Web request (POST) to http://127.0.0.1:{port}/lights" && Steps.Tag(step) == "Web" && Steps.HasDetails(step) && Json.Write(Json.Read<SwiftEnum>(Json.Write(step))) == Json.Write(step));
        var heard = Heard();
        live.Run([step]);
        var got = await heard;
        Check("web: a macro sends it", got.StartsWith("POST /lights?key=secret ") && got.Contains("application/json") && got.EndsWith("{\"scene\": 4}"));
        answer = "500 Broken"; heard = Heard();
        var bad = await WebSender.Send(step); await heard;
        answer = $"302 Found\r\nLocation: http://127.0.0.1:{port}/elsewhere"; heard = Heard();
        var moved = await WebSender.Send(step); await heard;
        await Task.Delay(200);
        Check("web: says how it went, and isn't sent on elsewhere", bad is (false, "It answered 500 Broken.") && moved.Ok && moved.Said.EndsWith("/elsewhere") && !server.Pending());
        lib.EditShow(s => { s.Control.HttpEnabled = true; s.Control.HttpPort = port; }, false);
        var back = await WebSender.Send(step); var named = await WebSender.Send(Steps.Http("GET", $"http://{Environment.MachineName}:{port}/", ""));
        Check("web: never to itself", !back.Ok && !named.Ok && back.Said.Contains("come back") && named.Said.Contains("come back") && !server.Pending());
        lib.EditShow(s => { s.Control.HttpEnabled = false; s.Control.HttpPort = 57133; }, false);
        server.Stop();
        Check("web: only web addresses", !(await WebSender.Send(Steps.Http("GET", "file:///c:/x", ""))).Ok && Dialogs.HttpForm(Steps.Http("GET", "http://", "")).Read().Item2 != null && Dialogs.HttpForm(step).Read() is ({ } same, null) && Json.Write(same) == Json.Write(step));
        var ask = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = Dialogs.HttpForm(Steps.Http("POST", "http://192.168.1.40/scene", "{\"scene\": 4}")).Body, Width = 480 };
        System.Windows.Documents.TextElement.SetForeground(ask, Ui.Ink);
        ask.Measure(new(480, 900)); ask.Arrange(new(ask.DesiredSize)); ask.UpdateLayout();
        Save(ask, 480, (int)ask.ActualHeight, Path.Combine(folder, "web-step.png"));
    }

    static async Task Osc(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        live.Perform("clearAll");
        // A message as equipment sends it
        static byte[] Pad(string s) => [.. System.Text.Encoding.UTF8.GetBytes(s), .. new byte[4 - System.Text.Encoding.UTF8.GetByteCount(s) % 4]];
        static byte[] I(int n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];
        static byte[] Msg(string address, object? arg = null) => arg switch
        {
            int n => [.. Pad(address), .. Pad(",i"), .. I(n)],
            float f => [.. Pad(address), .. Pad(",f"), .. I(BitConverter.SingleToInt32Bits(f))],
            string s => [.. Pad(address), .. Pad(",s"), .. Pad(s)],
            _ => Pad(address),
        };
        static byte[] Bundle(params byte[][] all) => [.. Pad("#bundle"), .. new byte[8], .. all.SelectMany(m => (byte[])[.. I(m.Length), .. m])];
        Check("osc: off in a new library, and only this PC is heard", !lib.Show.Control.OscEnabled && NetAccess.Shared.Equipment.Count == 0);
        var both = OscMessage.Read(Bundle(Msg("/slide", 3), Bundle(Msg("/stage", "Two minutes"))));
        Check("osc: bundles and arguments", both.Count == 2 && both[0] is { Address: "/slide", Args: [3] } && both[1].Args is ["Two minutes"]);
        bool safe = true;
        var chance = new Random(1);
        foreach (var good in new[] { Msg("/slide", 3), Msg("/a", "words"), Bundle(Msg("/x", 1f), Msg("/y")), [.. Pad("/b"), .. Pad(",bhdTFNIcs"), .. I(int.MaxValue)] })
            for (int n = 0; n < 3000 && safe; n++)
            {
                var b = good[..chance.Next(good.Length + 1)];
                for (int k = chance.Next(4); k > 0 && b.Length > 0; k--) b[chance.Next(b.Length)] = (byte)chance.Next(256);
                try { foreach (var m in OscMessage.Read(b)) m.Commands(); } catch (Exception e) { safe = false; live.Log(e.ToString()); }
            }
        Check("osc: damaged messages are harmless", safe);

        var song = lib.Presentations.First(p => p.Name == "Doxology");
        var here = System.Net.IPAddress.Loopback; var desk = System.Net.IPAddress.Parse("192.168.1.30");
        void From(System.Net.IPAddress a, string address, object? arg = null) => Equipment.TakeOsc(Msg(address, arg), a);
        bool Up(int i) => live.Slide is { } s && s.PresentationID == song.Id && s.Index == i;
        From(desk, "/song/Doxology");
        Check("osc: equipment that isn't listed is refused", live.Slide == null && Equipment.Heard.StartsWith("Refused"));
        From(here, "/song/Doxology", 1f);
        Check("osc: a button's press isn't part of the name", Up(0));
        From(here, "/presenter/next", 1f); From(here, "/next", 0f);
        Check("osc: next once for a press and its release", Up(1));
        From(here, "/slide", 1);
        Check("osc: a slide by number", Up(0));
        From(here, "/stage", "Two minutes"); From(here, "/no/such/thing");
        Check("osc: words and nonsense", live.StageMessage == "Two minutes" && Up(0) && Equipment.Heard.EndsWith("not understood"));
        live.Perform("hideStageMessage");
        var kept = lib.Show.Extra;
        lib.Show.Extra = new(kept ?? []) { ["mappings"] = System.Text.Json.JsonDocument.Parse("""[{"trigger":{"osc":{"_0":"/go"}}},{"enabled":false,"trigger":{"osc":{"_0":"/go"}},"action":{"clearAll":{}}},{"trigger":{"osc":{"_0":"/go"}},"action":{"stageMessage":{"_0":"Mapped"}}}]""").RootElement };
        From(here, "/go");
        Check("osc: the Mac's own triggers come first", live.StageMessage == "Mapped" && Up(0));
        lib.Show.Extra = kept;
        live.Perform("hideStageMessage");

        // Sending, from a macro
        using (var desk2 = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(here, 0)))
        {
            int to = ((System.Net.IPEndPoint)desk2.Client.LocalEndPoint!).Port;
            var step = Steps.Osc("127.0.0.1", to, "/cue/go", "7 0.5 \"House lights\" -x");
            Check("osc: a step is saved as the Mac app's", Json.Write(step).Replace(" ", "").Replace("\n", "").Replace("\r", "").Contains("\"args\":[\"7\",\"0.5\",\"Houselights\",\"-x\"]") && Steps.Words(step) == "7 0.5 \"House lights\" -x" && Steps.Say(step) == $"Send /cue/go 7 0.5 \"House lights\" -x to 127.0.0.1:{to}" && Steps.HasDetails(step));
            live.Run([step, Steps.Osc("localhost", to, "/second", "")]);
            async Task<OscMessage?> Got() { try { return OscMessage.Read((await desk2.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5))).Buffer).FirstOrDefault(); } catch (TimeoutException) { return null; } }
            Check("osc: a macro sends it", await Got() is { Address: "/cue/go", Args: [7, 0.5f, "House lights", "-x"] });
            Check("osc: to a name too", await Got() is { Address: "/second", Args: [] });
            lib.EditShow(s => { s.Control.OscEnabled = true; s.Control.OscPort = to; }, false);
            live.Perform(step);
            Check("osc: never to itself", desk2.Available == 0 && live.Activity.Any(a => a.Contains("come back to this app")));
            lib.EditShow(s => { s.Control.OscEnabled = false; s.Control.OscPort = 57132; }, false);
            live.Perform(Steps.Osc("", 0, "/x", ""));
            Check("osc: the form checks what is typed", Dialogs.OscForm(step).Read() is ({ } same, null) && Json.Write(same) == Json.Write(step) && Dialogs.OscForm(Steps.Osc("", 8000, "/x", "")).Read().Item2 != null && Dialogs.OscForm(Steps.Osc("a", 8000, "x", "")).Read().Item2 != null);
            var ask = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = Dialogs.OscForm(Steps.Osc("192.168.1.30", 8000, "/cue/go", "7")).Body, Width = 440 };
            System.Windows.Documents.TextElement.SetForeground(ask, Ui.Ink);
            ask.Measure(new(440, 900)); ask.Arrange(new(ask.DesiredSize)); ask.UpdateLayout();
            Save(ask, 440, (int)ask.ActualHeight, Path.Combine(folder, "osc-step.png"));
        }

        // Over the network
        NetAccess.SaveEquipment(["192.168.1.30"]);
        NetAccess.Save(false, [], "");
        Check("osc: the list is kept on its own", NetAccess.Shared.AllowsEquipment(desk) && !NetAccess.Shared.AllowsEquipment(System.Net.IPAddress.Parse("192.168.1.31")) && !NetAccess.Shared.Allows(desk, here));
        NetAccess.SaveEquipment([]);
        using var send = new System.Net.Sockets.UdpClient("127.0.0.1", 57132);
        int port;
        using (var find = new System.Net.Sockets.UdpClient(0, System.Net.Sockets.AddressFamily.InterNetwork)) port = ((System.Net.IPEndPoint)find.Client.LocalEndPoint!).Port;
        lib.EditShow(s => { s.Control.OscEnabled = true; s.Control.OscPort = port; }, false);
        Check("osc: starts", Equipment.Apply() == null);
        send.Connect("127.0.0.1", port);
        send.Send(Msg("/next"));
        for (int i = 0; i < 40 && !Up(1); i++) await Task.Delay(50);
        Check("osc: heard over the network", Up(1));
        lib.EditShow(s => { s.Control.OscEnabled = false; s.Control.OscPort = 57132; }, false);
        Equipment.Apply();
        send.Connect("127.0.0.1", port);
        try { send.Send(Msg("/next")); } catch (System.Net.Sockets.SocketException) { }
        await Task.Delay(300);
        Check("osc: stops when turned off", Up(1));
        live.Perform("clearAll");

        var (form, _) = Dialogs.RemoteForm();
        var box = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = form, Width = 520 };
        System.Windows.Documents.TextElement.SetForeground(box, Ui.Ink);
        box.Measure(new(520, 1200)); box.Arrange(new(box.DesiredSize)); box.UpdateLayout();
        Save(box, 520, (int)box.ActualHeight, Path.Combine(folder, "osc.png"));
    }

    static async Task FollowComputer(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared; var follow = ComputerFollow.Shared;
        live.Perform("clearAll");
        Check("follow a computer: off at first", NetAccess.Shared.FollowAddress == "" && follow.Status == "Off");
        Check("follow a computer: addresses", ComputerFollow.Address("http://192.168.1.5:57133/") is { Host: "192.168.1.5", Port: 57133 } && ComputerFollow.Address("media-pc") is { Port: 57133 } && ComputerFollow.Address("a b") == null && ComputerFollow.IsSelf(new("http://127.0.0.1:57133")));

        // What this app's own remote answers, played back as if from another computer
        var here = System.Net.IPAddress.Loopback;
        string Answer(string path, string query = "") => System.Text.Encoding.UTF8.GetString(RemoteApi.Respond(new("GET", path, query == "" ? [] : new() { ["id"] = query }, [], "", here)).Body);
        var song = lib.Presentations.First(p => p.Name == "Doxology");
        var empty = Answer("/api/status");
        live.Trigger(new(song.Id, 1)); var second = Answer("/api/status");
        live.Trigger(new(song.Id, 2)); var third = Answer("/api/status");
        var slides = Answer("/api/presentation", song.Id.ToString());
        live.Perform("clearAll");
        string now = second, password = "right one"; int wrong = 0; bool onlyGet = true;
        var server = new System.Net.Sockets.TcpListener(here, 0);
        server.Start();
        int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var c = await server.AcceptTcpClientAsync();
                    var s = c.GetStream();
                    var buf = new byte[4096];
                    var ask = System.Text.Encoding.ASCII.GetString(buf, 0, await s.ReadAsync(buf));
                    onlyGet &= ask.StartsWith("GET ");
                    bool ok = ask.Contains("X-Password: " + password + "\r\n");
                    if (!ok) wrong++;
                    var b = System.Text.Encoding.UTF8.GetBytes(!ok ? "{}" : ask.StartsWith("GET /api/status") ? now : slides);
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {(ok ? "200 OK" : "401 No")}\r\nContent-Length: {b.Length}\r\nConnection: close\r\n\r\n"));
                    await s.WriteAsync(b);
                }
            }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException or IOException) { }
        });
        async Task<bool> Soon(Func<bool> yes) { for (int i = 0; i < 60 && !yes(); i++) await Task.Delay(50); return yes(); }
        bool Up(int i) => live.Slide is { } s && s.PresentationID == song.Id && s.Index == i;

        NetAccess.SaveFollow("127.0.0.1:" + port, "wrong one");
        follow.Apply();
        await Soon(() => follow.Status.Contains("password"));
        await Task.Delay(800);
        Check("follow a computer: a wrong password is tried once", wrong == 1 && live.Slide == null && follow.Status.Contains("didn't accept"));
        NetAccess.SaveFollow("127.0.0.1:" + port, "right one");
        NetAccess.Save(false, [], "");
        NetAccess.Open(Path.Combine(folder, "access.json"));
        Check("follow a computer: kept for this PC, the password encrypted", NetAccess.Shared.FollowPassword() == "right one" && !File.ReadAllText(Path.Combine(folder, "access.json")).Contains("right one"));
        follow.Apply();
        Check("follow a computer: the same slide goes up", await Soon(() => Up(1)));
        now = third;
        Check("follow a computer: it moves along", await Soon(() => Up(2)) && follow.Status.Contains("Doxology"));
        var (form, _) = Dialogs.FollowForm();
        var box = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = form, Width = 480 };
        System.Windows.Documents.TextElement.SetForeground(box, Ui.Ink);
        box.Measure(new(480, 900)); box.Arrange(new(box.DesiredSize)); box.UpdateLayout();
        Save(box, 480, (int)box.ActualHeight, Path.Combine(folder, "follow-computer.png"));
        now = empty;
        Check("follow a computer: clearing there clears here", await Soon(() => live.Slide == null));
        // Followers say so, and aren't followed
        now = Answer("/api/status");
        Check("follow a computer: never two that follow each other", now.Contains("\"following\":true") && await Soon(() => follow.Status.Contains("following another")));
        NetAccess.SaveFollow("", "");
        follow.Apply();
        now = second;
        await Task.Delay(600);
        Check("follow a computer: off stops it, and it only ever read", live.Slide == null && follow.Status == "Off" && onlyGet);
        server.Stop();
    }

    static async Task Follow(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared; var follow = ProPresenterFollow.Shared;
        live.Perform("clearAll");
        Check("follow: off in a new library", !lib.Show.Control.ProPresenterFollow && !Json.Read<ControlSettings>("{}").ProPresenterFollow && follow.Status == "Off");
        Check("follow: addresses", ProPresenterFollow.Address("192.168.1.15:49464") is { Port: 49464 } && ProPresenterFollow.Address("http://studio.local:80") != null && ProPresenterFollow.Address("192.168.1.15") == null && ProPresenterFollow.Address("nonsense here:1") == null);
        Check("follow: names and sections", ProPresenterMirror.LooseName("DOXOLOGY (Live) [feat. Us]") == "doxology" && ProPresenterMirror.Section("Pre-Chorus 2 x3") == ("prechorus", "2") && ProPresenterMirror.Section("Pre") == ("prechorus", ""));

        // A made-up song: two verses with a chorus after each
        var song = new Presentation { Name = "Hill Song", Groups = LyricParser.Parse("[Verse 1]\nMorning on the hill\n\n[Chorus]\nSing it out\n\n[Verse 2]\nEvening in the vale") };
        lib.Add(song);
        var v = song.Groups.ToDictionary(g => g.Name, g => g);
        var ours = new[] { "Verse 1", "Chorus", "Verse 2", "Chorus" }.Select((n, i) => new PlaySlide(i, i, 0, v[n], v[n].Slides[0])).ToList();
        int? At(string group, string text, int at) => ProPresenterMirror.Pick(new(group, 0, text), at, 4, ours);
        Check("follow: words first, then sections", At("Chorus", "SING it,\nout!", 1) == 1 && At("Chorus", "sing it out", 3) == 3 && At("Verse 2", "Other words", 2) == 2 && At("Verse 7", "Other words", 0) == 0 && At("Bridge", "Other words", 0) == null);

        // Something that answers as ProPresenter does, at a port it is found by
        const string arranged = """{"presentation":{"id":{"uuid":"AA","name":"Hill song (Live)"},"groups":[{"uuid":"v1","name":"Verse 1","slides":[{"text":"Morning on the hill"}]},{"uuid":"c","name":"Chorus","slides":[{"text":"Sing it out"}]},{"uuid":"v2","name":"Verse 2","slides":[{"text":"Evening in the vale"}]}],"arrangements":[{"id":{"uuid":"R"},"groups":["v1","c","v2","c"]}],"current_arrangement":"R"}}""";
        string index = """{"presentation_index":null}""", text = ""; bool broken = false, onlyGet = true;
        void Put(int i, string words, string uuid = "AA") { index = $$$$"""{"presentation_index":{"index":{{{{i}}}},"presentation_id":{"uuid":"{{{{uuid}}}}","name":"x"}}}"""; text = $$$"""{"current":{"text":"{{{words}}}"}}"""; }
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var c = await server.AcceptTcpClientAsync();
                    var s = c.GetStream();
                    var buf = new byte[4096];
                    var ask = System.Text.Encoding.ASCII.GetString(buf, 0, await s.ReadAsync(buf)).Split(' ');
                    onlyGet &= ask[0] == "GET";
                    var b = System.Text.Encoding.UTF8.GetBytes(ask[1] switch { "/version" => """{"host_description":"ProPresenter 21.4"}""", "/v1/presentation/slide_index" => index, "/v1/status/slide" => text, "/v1/presentation/AA" => arranged, _ => "" });
                    var code = broken ? "500 Broken" : b.Length > 0 ? "200 OK" : ask[1] == "/v1/status/slide" ? "204 Empty" : "404 Missing";
                    if (code[0] != '2') b = [];
                    await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {code}\r\n{(code[..3] == "204" ? "" : $"Content-Length: {b.Length}\r\n")}Connection: close\r\n\r\n"));
                    await s.WriteAsync(b);
                }
            }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException or IOException) { }
        });
        Check("follow: found by the port it listens on", await ProPresenterFollow.Find("", default, System.Diagnostics.Process.GetCurrentProcess().ProcessName) is { } found && found.Port == port && ProPresenterFollow.Ports("no such program").Count == 0);

        async Task<bool> Soon(Func<bool> yes) { for (int i = 0; i < 60 && !yes(); i++) await Task.Delay(50); return yes(); }
        bool Up(int i) => live.Slide is { } s && s.PresentationID == song.Id && s.Index == i;
        Put(0, "Morning on the hill");
        lib.EditShow(s => { s.Control.ProPresenterFollow = true; s.Control.ProPresenterFollowAddress = "127.0.0.1:" + port; }, false);
        follow.Apply();
        Check("follow: the same slide goes up", await Soon(() => Up(0)) && follow.Status.Contains("Hill Song, Verse 1 slide 1"));
        Put(2, "Evening in the vale");
        Check("follow: it moves along", await Soon(() => Up(2)));
        broken = true;
        await Task.Delay(700);
        Check("follow: trouble leaves the slide up", Up(2));
        broken = false;
        var (form, _) = Dialogs.FollowForm();
        var b = new System.Windows.Controls.Border { Background = Ui.Surface, Padding = new(18), Child = form, Width = 480 };
        System.Windows.Documents.TextElement.SetForeground(b, Ui.Ink);
        b.Measure(new(480, 900)); b.Arrange(new(b.DesiredSize)); b.UpdateLayout();
        Save(b, 480, (int)b.ActualHeight, Path.Combine(folder, "follow.png"));
        index = """{"presentation_index":null}"""; text = "";
        Check("follow: clearing there clears here", await Soon(() => live.Slide == null));
        Put(0, "Morning on the hill");
        await Soon(() => Up(0));
        var other = lib.Presentations.First(p => p.Name == "Doxology");
        live.Trigger(new(other.Id, 1));
        index = """{"presentation_index":null}"""; text = "";
        await Task.Delay(900);
        Check("follow: the operator's own slide stays", live.Slide?.PresentationID == other.Id);
        Put(0, "x", "BB");
        await Task.Delay(700);
        Check("follow: a song it can't read changes nothing", live.Slide?.PresentationID == other.Id);
        lib.EditShow(s => { s.Control.ProPresenterFollow = false; s.Control.ProPresenterFollowAddress = ""; }, false);
        follow.Apply();
        Put(1, "Sing it out");
        await Task.Delay(600);
        Check("follow: off stops it, and it only ever read", live.Slide?.PresentationID == other.Id && follow.Status == "Off" && onlyGet);
        server.Stop();
        live.Perform("clearAll");
        lib.Delete(song);
    }

    static async Task Customize(string folder, MainWindow w)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var main = (FrameworkElement)w.Content;
        System.Windows.Controls.Button? B(string title, DependencyObject? at = null) => Find<System.Windows.Controls.Button>(at ?? w).FirstOrDefault(b => Equals(b.Content, title));
        bool Seen(string title) => B(title)?.IsVisible == true;
        void Click(System.Windows.Controls.Button b) => b.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        bool Text(string s) => Find<System.Windows.Controls.TextBlock>(w).Any(t => t.IsVisible && t.Text == s);
        async Task Settle() { await Task.Delay(250); w.UpdateLayout(); }
        void Set(string key, string state) => lib.EditShow(s => ShowMode.Set(s.ShowProfile!, ShowMode.Parts.First(p => p.Key == key), state));
        live.Perform("clearAll");
        bool Follows() => Find<System.Windows.Controls.TextBlock>(w).Any(t => t.IsVisible && t.Text == ProPresenterFollow.Shared.Status);
        w.ShowState(false, false); await Settle();
        bool quiet = !Follows();
        lib.EditShow(s => s.Control.ProPresenterFollow = true, false); await Settle();
        Check("follow: Show mode says what it is doing", quiet && Follows());
        Save(main, (int)main.ActualWidth, (int)main.ActualHeight, Path.Combine(folder, "window-follow.png"));
        lib.EditShow(s => s.Control.ProPresenterFollow = false, false); await Settle();
        Check("show mode: a library made here shows everything", ShowMode.Parts.All(p => ShowMode.State(p.Key) == "open") && Seen("Screens…") && Seen("Music…") && Text("TIMERS"));

        lib.EditShow(s => s.ShowProfile!.States["ask"] = "open");
        w.ShowState(true, false); await Settle();
        Click(B("Customize…")!); await Settle();
        var c = Application.Current.Windows.OfType<ShowModeWindow>().Single();
        c.Left = c.Top = -20000;
        Click(B("Slides only", c)!); await Settle();
        Check("show mode: slides only hides the rest", !Seen("Screens…") && !Seen("Music…") && !Text("TIMERS") && Text("MESSAGES") && Text("PROGRAM"));
        Check("show mode: next and clear all stay", Seen("NEXT  ▶") && Seen("Clear all"));
        Check("show mode: parts only the Mac has are kept", lib.Show.ShowProfile!.States is { Count: 1 } st && st["ask"] == "open");
        Save(c, (int)c.ActualWidth, (int)c.ActualHeight, Path.Combine(folder, "show-mode.png"));
        Save(main, (int)main.ActualWidth, (int)main.ActualHeight, Path.Combine(folder, "window-slides-only.png"));
        c.Close(); await Settle();
        Check("show mode: edit has everything, and comes back after customizing", Seen("Customize…") && Seen("Screens…") && Seen("Music…") && Text("TIMERS"));

        w.ShowState(false, false);
        Set("timers", "locked"); Set("fireSlides", "locked"); await Settle();
        Check("show mode: a locked part shows but doesn't work", Text("TIMERS (LOCKED)") && B("Start") is { IsVisible: true, IsEnabled: false });
        // A slide's picture, under the label that names it
        var slide = Find<System.Windows.Controls.Border>(w).First(b => b.Cursor == System.Windows.Input.Cursors.Hand && b.IsVisible && b.ActualHeight > 100 && b.ActualWidth > 200);
        void Press(UIElement e) => e.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Press(slide);
        bool held = live.Slide == null && live.Announcement == null;
        live.Perform("next");
        Check("show mode: with clicks locked, next still works", held && live.Slide != null);
        live.Perform("clearAll");
        Set("fireSlides", "open"); await Settle();
        slide = Find<System.Windows.Controls.Border>(w).First(b => b.Cursor == System.Windows.Input.Cursors.Hand && b.IsVisible && b.ActualHeight > 100 && b.ActualWidth > 200);
        Press(slide);
        Check("show mode: unlocked, a click shows the slide", live.Slide != null || live.Announcement != null);
        live.Perform("clearAll");

        foreach (var k in new[] { "serviceTab", "libraryTab", "macros", "timers", "messages", "overlays", "stage" }) Set(k, "hidden");
        await Settle();
        Check("show mode: an empty side gives its room to the slides", !Text("MACROS") && slide.IsVisible == false && Find<System.Windows.Controls.ScrollViewer>(w).Any(v => v.IsVisible && v.ActualWidth > main.ActualWidth - 20));
        w.ShowState(true, false); await Settle();
        Check("show mode: and gets it back in edit", Text("MACROS") && B("Customize…")!.IsVisible);
        Set("serviceTab", "open");
        w.ShowState(false, true); await Settle();
        Check("show mode: a profile the Mac app wrote reads the same", Json.Read<ShowConfig>("{\"showProfile\":{\"states\":{\"timers\":\"locked\",\"new\":\"odd\"}}}").ShowProfile!.States["timers"] == "locked");
        lib.EditShow(s => s.ShowProfile = ShowMode.Everything());
        await Settle();
    }

    static async Task Timers(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        Check("timers: lengths", TimerEditor.Length("5") == 300 && TimerEditor.Length("5:30") == 330 && TimerEditor.Length("1:05:00") == 3900 && TimerEditor.Length("0:30") == 30 && TimerEditor.Length("soon") == null && TimerEditor.Length("-5") == null && TimerEditor.Length("") == null);
        Check("timers: times of day", TimerEditor.Time("10:30 PM") == new TimeSpan(22, 30, 0) && TimerEditor.Time("22:30") == new TimeSpan(22, 30, 0) && TimerEditor.Time("9") == new TimeSpan(9, 0, 0) && TimerEditor.Time("99") == null && TimerEditor.Time("later") == null);
        var w = TimerEditor.Window(null);
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = w.Top = -20000; w.ShowActivated = false;
        w.Show();
        var e = (TimerEditor)w.Content;
        int had = lib.Show.Timers.Count;
        e.New(); w.UpdateLayout();
        var id = e.Chosen!.Value;
        TimerDef T() => lib.Show.Timers.First(t => t.Id == id);
        System.Windows.Controls.TextBox Box(string text) => Find<System.Windows.Controls.TextBox>(w).First(t => t.Text == text);
        void Press(string title) { Find<System.Windows.Controls.Button>(w).First(b => Equals(b.Content, title)).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); w.UpdateLayout(); }
        Box("New timer").Text = "Offering"; e.Choose(id);
        Box("5:00").Text = "2:30"; e.Choose(id);
        Box("2:30").Text = "soon"; e.Choose(id);
        Check("timers: a new one, named, with a length", lib.Show.Timers.Count == had + 1 && T().Name == "Offering" && T().Duration == 150 && Box("2:30") != null);

        // Steps along the way
        Press("Add a time");
        lib.EditShow(_ => { T().Cues[0].At = 149; T().Cues[0].Actions = [SwiftEnum.Of("stageMessage", "One second in")]; T().Cues.Add(new() { At = 60, Actions = [SwiftEnum.Of("stageMessage", "One minute left")] }); });
        live.Perform("hideStageMessage");
        Press("Start");
        await Task.Delay(1800);
        Check("timers: a step runs at its time", live.StageMessage == "One second in");
        lib.EditShow(_ => T().Duration = 40);
        await Task.Delay(700);
        Check("timers: a new length doesn't run the steps it jumps over", live.StageMessage == "One second in" && live.TimerValue(T()) < 40);
        Press("Stop"); Press("Reset");
        live.Perform("hideStageMessage");
        w.UpdateLayout();
        Save(w, (int)w.ActualWidth, (int)w.ActualHeight, Path.Combine(folder, "timers.png"));

        // The next service
        lib.EditShow(s => { T().Kind = "toNextService"; T().Cues.Clear(); s.ServiceTimes.Clear(); });
        w.UpdateLayout();
        Press("Add a service time"); Press("Add a service time");
        var soon = DateTime.Now.AddHours(2);
        lib.EditShow(s => { var t = s.ServiceTimes[0]; (t.Weekday, t.Hour, t.Minute) = ((int)soon.DayOfWeek + 1, soon.Hour, soon.Minute); var u = s.ServiceTimes[1]; (u.Weekday, u.Hour, u.Minute) = ((int)DateTime.Now.AddDays(3).DayOfWeek + 1, 9, 0); });
        Check("timers: it counts to the next service", lib.Show.ServiceTimes.Count == 2 && live.TimerValue(T()) is > 7000 and <= 7200);
        await Task.Delay(300); w.UpdateLayout();
        Save(w, (int)w.ActualWidth, (int)w.ActualHeight, Path.Combine(folder, "timers-service.png"));
        lib.EditShow(_ => { T().Kind = "countdownToTime"; T().Target = DateTime.Today + soon.TimeOfDay; });
        Check("timers: or to a time of day, saved as the Mac app reads it", live.TimerValue(T()) is > 7100 and <= 7201 && Json.Copy(T()).Target.TimeOfDay.Minutes == soon.Minute && Json.Copy(T()).Target.TimeOfDay.Hours == soon.Hour);
        e.Delete();
        Check("timers: deleted", lib.Show.Timers.Count == had);
        lib.EditShow(s => s.ServiceTimes.Clear());
        w.Close();
    }

    static async Task Messages(string folder, MainWindow main)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var w = MessageEditor.Window(null);
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = w.Top = -20000; w.ShowActivated = false;
        w.Show(); w.UpdateLayout();
        var e = (MessageEditor)w.Content;
        MessageDef M() => lib.Show.Messages.First(m => m.Id == e.Chosen);
        live.Perform("clearAll");
        await Task.Delay(200);
        Save(w, (int)w.ActualWidth, (int)w.ActualHeight, Path.Combine(folder, "messages.png"));
        int had = lib.Show.Messages.Count;
        e.New(); var id = e.Chosen!.Value;
        e.Words!.Text = "Car ";
        e.Words.Select(4, 0);
        e.Insert("Plate");
        Check("messages: a new one, with a blank put in", lib.Show.Messages.Count == had + 1 && M().Template == "Car {Plate}" && M().Fields() is [("Plate", "")]);
        e.Words.Text = "Car {Plate} is blocking the drive";
        e.Choose(lib.Show.Messages[0].Id); e.Choose(id);
        Check("messages: words being typed are saved before another is chosen", M().Template.EndsWith("the drive"));
        var mid = new Point(960, 1020);
        e.Canvas.Snap = false;
        e.Canvas.Press(mid); e.Canvas.Drag(mid + new Vector(0, -900)); e.Canvas.Release();
        Check("messages: dragging moves it", Math.Abs(M().Box.Y - 60) < 2);
        lib.Undo();
        Check("messages: undo puts it back", M().Box.Y == 960);

        // On screen while it changes
        live.Perform(new SwiftEnum("showMessage", new() { ["_0"] = id.ToString(), ["_1"] = new JsonObject { ["Plate"] = "ABC 123" } }));
        Check("messages: it goes up with its blank filled in", live.Message?.Text == "Car ABC 123 is blocking the drive");
        var view = new ScreenView(Defaults.Audience) { Width = 960, Height = 540 };
        var host = new Window { Content = view, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        host.Show();
        byte[] Corner() { var b = Save(view, 960, 540, Path.Combine(folder, "message.png")); var px = new byte[4]; b.CopyPixels(new Int32Rect(4, 535, 1, 1), px, 4, 0); return px; }
        await Task.Delay(900);
        bool dark = Corner()[2] < 60;
        lib.EditShow(_ => M().Fill = new(1, 0, 0));
        await Task.Delay(300);
        Check("messages: a new look shows on one that is already up", dark && Corner()[2] > 200);
        lib.EditShow(s => s.Macros[0].Actions.Add(SwiftEnum.Of("showMessage", id)));
        Check("messages: what shows it is found", Steps.Uses(id, "showMessage").Count == 1);
        e.Delete();
        Check("messages: deleting takes it off the screen and out of the list", lib.Show.Messages.Count == had && e.Chosen != id);
        await Task.Delay(900);
        Check("messages: the bar is gone", Corner()[2] < 60);
        host.Close();
        live.Perform("hideMessage");

        // Typing in the main window through a change to the library
        main.ShowState(false, false); main.UpdateLayout();
        System.Windows.Controls.TextBox Child() => Find<System.Windows.Controls.TextBox>(main).First(t => Equals(t.ToolTip, "Child"));
        Child().Focus(); Child().Text = "Sam"; Child().Select(3, 0);
        bool typing = System.Windows.Input.Keyboard.FocusedElement == Child();
        var old = Child();
        live.Perform(SwiftEnum.Of("setLook", lib.CurrentLook.Id));
        await Task.Delay(300); main.UpdateLayout();
        Check("messages: what the operator is typing stays, and so does the cursor", typing && Child() != old && Child().Text == "Sam" && System.Windows.Input.Keyboard.FocusedElement == Child() && Child().SelectionStart == 3);
        Child().Text = "";
        while (lib.Show.Messages.Count > 0) { e.Choose(lib.Show.Messages[0].Id); e.Delete(); }
        Check("messages: there can be none", e.Chosen == null && !e.Canvas.IsVisible);
        for (int i = 0; i < had; i++) lib.Undo();
        Check("messages: undo brings them back", lib.Show.Messages.Count == had);
        w.Close();
    }

    /// A silent sound file.
    static string Silence(string folder, string name, double seconds)
    {
        int bytes = (int)(8000 * seconds) * 2;
        var f = Path.Combine(folder, name);
        using var w = new BinaryWriter(File.Create(f));
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
        return f;
    }

    static async Task Music(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var dir = Path.Combine(folder, "music");
        Directory.CreateDirectory(dir);
        var w = new MusicWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false };
        w.Show();
        w.New();
        var id = w.Chosen!.Value;
        AudioPlaylist P() => lib.Show.AudioPlaylists.First(p => p.Id == id);
        Find<System.Windows.Controls.TextBox>(w).First(t => t.Text == "New playlist").Text = "Walk-in"; w.SaveName();
        w.Add([Silence(dir, "One.wav", 3), Silence(dir, "Two.wav", 3), Silence(dir, "Three.wav", 60), Path.Combine(dir, "Notes.txt")]);
        Check("music: a playlist takes only music", P().Name == "Walk-in" && P().Tracks.Count == 3);
        w.Move(2, -1); bool moved = P().Tracks[1].Name == "Three.wav";
        lib.Undo();
        Check("music: songs move, and undo puts them back", moved && P().Tracks[1].Name == "Two.wav");
        string Playing() => live.Audio?.Ref.Name ?? "";
        async Task<bool> Until(Func<bool> done, double seconds) { for (var end = DateTime.Now.AddSeconds(seconds); DateTime.Now < end; await Task.Delay(50)) if (done()) return true; return done(); }
        var start = SwiftEnum.Of("playAudioPlaylist", id);

        lib.EditShow(_ => P().Crossfade = 1);
        live.Perform(start);
        Check("music: it starts with the first song", Playing() == "One.wav" && live.MusicPlaylist == id);
        var one = live.Audio!;
        bool opened = await Until(() => one.Length > 0, 8);
        Check("music: Windows can play it", opened && one.Length is > 2.9 and < 3.1);
        Check("music: the next song starts before the last one ends", await Until(() => Playing() == "Two.wav", 6) && one.Left is > 0.2 and < 1.2);
        w.UpdateLayout();
        live.Perform("pauseMedia");
        var two = live.Audio!;
        await Task.Delay(3500);
        Check("music: a paused song stays", live.Audio == two && MusicWindow.Playing().EndsWith("(paused)"));
        live.Perform("resumeMedia");
        Check("music: and carries on", await Until(() => Playing() == "Three.wav", 6));
        live.Perform("nextTrack");
        Check("music: repeat goes back to the first song", Playing() == "One.wav");
        await Task.Delay(400);
        Save(w, (int)w.ActualWidth, (int)w.ActualHeight, Path.Combine(folder, "music.png"));
        var main = (FrameworkElement)Application.Current.Windows.OfType<MainWindow>().First().Content;
        Save(main, (int)main.ActualWidth, (int)main.ActualHeight, Path.Combine(folder, "window-music.png"));

        // Changes while it plays
        lib.EditShow(_ => P().Tracks.RemoveAt(0));
        live.Perform("nextTrack");
        Check("music: taking out the song that is playing leaves the next one next", Playing() == "Two.wav");
        lib.EditShow(_ => P().Loop = false);
        live.Perform("nextTrack"); live.Perform("nextTrack");
        Check("music: without repeat it ends after the last song", live.Audio == null && live.MusicPlaylist == null);
        lib.EditShow(_ => { P().Loop = true; P().Shuffle = true; P().Tracks.AddRange(Enumerable.Range(0, 4).Select(i => MediaRef.From(Silence(dir, $"S{i}.wav", 60))!)); });
        live.Perform(start);
        var order = new List<string> { Playing() };
        for (int i = 1; i < 12; i++) { live.Perform("nextTrack"); order.Add(Playing()); }
        Check("music: shuffle plays every song once each time through, and none twice running", order.Take(6).Distinct().Count() == 6 && order.Skip(6).Distinct().Count() >= 5 && order.Zip(order.Skip(1)).All(p => p.First != p.Second));
        live.Perform(SwiftEnum.Of("playMedia", P().Tracks[0]));
        Check("music: one song on its own ends the playlist", live.MusicPlaylist == null && live.Audio != null);

        // Songs that can't play
        File.WriteAllText(Path.Combine(dir, "Bad.wav"), "not music");
        lib.EditShow(_ => { P().Shuffle = false; P().Tracks = [MediaRef.From(Path.Combine(dir, "Gone.wav"))!, MediaRef.From(Path.Combine(dir, "Bad.wav"))!, MediaRef.From(Path.Combine(dir, "Three.wav"))!]; });
        live.Perform(start);
        Check("music: songs that are missing or damaged are skipped", await Until(() => Playing() == "Three.wav", 8));
        lib.EditShow(_ => P().Tracks.RemoveAt(2));
        live.Perform(start);
        Check("music: with nothing to play it stops", await Until(() => live.Audio == null, 8) && live.Activity.Any(a => a.Contains("Nothing in Walk-in")));

        Check("music: commands", Commands.Parse("music walk")[0].Id() == id && Commands.Parse("music next")[0].Case == "nextTrack" && Commands.Parse("next track")[0].Case == "nextTrack" && Commands.Parse("music stop")[0].Case == "stopAudio");
        Check("music: it is saved as the Mac app does", JsonNode.Parse(Json.Write(lib.Show))!["audioPlaylists"]![0]!["crossfade"] != null);
        live.Perform("clearAll");
        w.Delete();
        Check("music: a deleted playlist is gone", lib.Show.AudioPlaylists.Count == 0);
        w.Close();
    }

    static async Task Stage(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        var w = StageEditor.Window(null);
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = w.Top = -20000; w.ShowActivated = false;
        w.Show(); w.UpdateLayout();
        var e = (StageEditor)w.Content;
        StageLayout L() => lib.Show.StageLayouts.First(l => l.Id == e.Chosen);
        live.Perform("clearAll");
        await Task.Delay(200);
        var band = e.Chosen;
        Save(e, (int)e.ActualWidth, (int)e.ActualHeight, Path.Combine(folder, "stage-band.png"));
        int had = lib.Show.StageLayouts.Count;
        e.New();
        Check("stage layouts: a new one", lib.Show.StageLayouts.Count == had + 1 && L().Items.Count == 0);
        e.Add("currentText"); e.Add("timer");
        Check("stage layouts: items are added, a timer with a timer", L().Items.Count == 2 && L().Items[1].TimerID == lib.Show.Timers[0].Id && e.Canvas.Picked.Contains(L().Items[1].Id));
        var from = L().Items[1].Box.Rect;
        e.Canvas.Snap = false;
        var mid = new Point(from.X + from.Width / 2, from.Y + from.Height / 2);
        e.Canvas.Press(mid, false); e.Canvas.Drag(mid + new Vector(300, -200)); e.Canvas.Release();
        var to = L().Items[1].Box.Rect;
        Check("stage layouts: dragging moves the item and saves it", Math.Abs(to.X - from.X - 300) < 2 && Math.Abs(to.Y - from.Y + 200) < 2 && L().Items[0].Box.Rect.X == 510);
        mid += new Vector(300, -200); e.Canvas.Press(mid); e.Canvas.Release();
        Check("stage layouts: clicking a selected item doesn't start typing", !e.Canvas.Busy);
        lib.Undo();
        Check("stage layouts: undo puts it back", L().Items[1].Box.Rect == from && e.Canvas.Slide.Elements[1].Box.Rect == from);
        lib.Redo();
        e.Duplicate();
        Check("stage layouts: a copy has its own id", L().Items.Count == 3 && L().Items.Select(i => i.Id).Distinct().Count() == 3);
        e.Delete();
        Check("stage layouts: delete takes only what is selected", L().Items.Count == 2);

        var screen = lib.Show.Screens.First(s => s.Role == "stage"); var look = lib.CurrentLook;
        byte[] Shown()
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) StageDraw.Layout(dc, screen.Id);
            var bmp = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
            var px = new byte[4]; bmp.CopyPixels(new Int32Rect(5, 1075, 1, 1), px, 4, 0);
            return px;
        }
        lib.EditShow(_ => L().Background = new(0, 0, 1));
        var (usual, here) = (screen.StageLayoutID, look.For(screen.Id).StageLayoutID);
        lib.EditShow(_ => Dialogs.SetStageLayouts(look, screen, band, e.Chosen));
        Check("stage layouts: a look's own layout wins over the screen's usual one", Shown()[0] == 255);
        lib.EditShow(_ => Dialogs.SetStageLayouts(look, screen, band, null));
        Check("stage layouts: without one the usual layout shows", Shown()[0] != 255);
        lib.EditShow(_ => Dialogs.SetStageLayouts(look, screen, usual, here));

        foreach (var k in new[] { "clock", "stageMessage", "nextSlide", "groupName", "nextGroup", "playlistItem", "videoCountdown", "notes", "currentSlide", "nextText" }) e.Add(k);
        e.Canvas.Pick(L().Items.Select(i => i.Id));
        lib.EditShow(_ => L().Items.Add(new() { Kind = "playback" }));
        Check("stage layouts: the Mac's own items are kept and named", StageEditor.Title("playback").Contains("Mac only") && L().Items[^1].Kind == "playback");
        e.Canvas.Pick([L().Items[1].Id]);
        await Task.Delay(200); w.UpdateLayout();
        Save(e, (int)e.ActualWidth, (int)e.ActualHeight, Path.Combine(folder, "stage.png"));
        while (lib.Show.StageLayouts.Count > 1) e.DeleteLayout();
        e.DeleteLayout();
        Check("stage layouts: the last one can't be deleted", lib.Show.StageLayouts.Count == 1 && e.Chosen == band);
        w.Close();
    }

    static async Task Macros(string folder)
    {
        var lib = Store.Shared; var live = Live.Shared;
        Macro M(Guid id) => lib.Show.Macros.First(m => m.Id == id);
        var w = new MacroWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false };
        w.Show();
        int had = lib.Show.Macros.Count;
        w.New();
        var id = w.Chosen!.Value;
        var box = Find<System.Windows.Controls.TextBox>(w).First(t => t.Text == "New macro");
        box.Text = "Sermon"; w.SaveName();
        Check("macros: a new one, named", lib.Show.Macros.Count == had + 1 && M(id).Name == "Sermon");
        var look = lib.Show.Looks[^1]; var was = lib.CurrentLook;
        w.StepList!.Add(SwiftEnum.Of("stageMessage", "Ten minutes"));
        w.StepList.Add(SwiftEnum.Of("setLook", look.Id));
        w.StepList.Add(SwiftEnum.Of("clear", "props"));
        w.StepList.Move(1, -1);
        w.StepList.Remove(2);
        Check("macros: steps are added, moved and removed", M(id).Actions.Select(a => a.Case).SequenceEqual(["setLook", "stageMessage"]));
        lib.Undo();
        w.UpdateLayout();
        Check("macros: undo takes back one change", M(id).Actions.Count == 3 && Find<System.Windows.Controls.TextBlock>(w).Any(t => t.Text == "Clear the overlays"));
        lib.Redo();
        live.Perform(SwiftEnum.Of("macro", id));
        Check("macros: it runs its steps", lib.CurrentLook.Id == look.Id && live.StageMessage == "Ten minutes");
        live.Perform(SwiftEnum.Of("setLook", was.Id)); live.Perform("hideStageMessage");

        // The menu offers everything, and never the macro itself
        var picked = new List<SwiftEnum>();
        var menu = Steps.Menu(w, id, picked.Add);
        var choices = menu.Items.OfType<System.Windows.Controls.MenuItem>().SelectMany(i => i.Items.OfType<System.Windows.Controls.MenuItem>()).ToList();
        foreach (var c in choices.Where(c => !((string)c.Header).EndsWith('…'))) c.RaiseEvent(new(System.Windows.Controls.MenuItem.ClickEvent));
        Check("macros: every step in the menu reads well and is saved whole", picked.Count > 25 && picked.All(a => Steps.Tag(a) != "Mac only" && !Steps.Say(a).Contains("deleted") && Json.Write(Json.Read<SwiftEnum>(Json.Write(a))) == Json.Write(a)));
        Check("macros: none runs itself", picked.All(a => a.Case != "macro" || a.Id() != id));
        Check("macros: the Mac's own steps are kept", Steps.Say(new SwiftEnum("sendMIDI", new() { ["port"] = "x" })).StartsWith("Send MIDI"));

        // Two that start each other
        var other = new Macro { Name = "Other", Actions = [SwiftEnum.Of("macro", id)] };
        lib.EditShow(s => { s.Macros.Add(other); M(id).Actions = [SwiftEnum.Of("macro", other.Id), SwiftEnum.Of("macro", other.Id), SwiftEnum.Of("macro", other.Id)]; });
        live.Perform(SwiftEnum.Of("macro", id));
        Check("macros: two that start each other are stopped", live.Activity.Any(a => a.Contains("keep starting each other")));
        Check("macros: where one runs from", Steps.Uses(id).SequenceEqual(["The Other macro"]));
        lib.EditShow(s => { other.Actions = [SwiftEnum.Of("clearAll")]; M(id).Actions = [SwiftEnum.Of("macro", other.Id), SwiftEnum.Of("stageMessage", "Still going")]; });
        live.Perform(SwiftEnum.Of("macro", id));
        Check("macros: steps after one that clears still run", live.StageMessage == "Still going");
        live.Perform("hideStageMessage");

        lib.EditShow(s => M(id).Actions = [SwiftEnum.Of("setLook", was.Id), SwiftEnum.Of("wait", new JsonObject { ["_0"] = 1.5 }), SwiftEnum.Of("startTimer", lib.Show.Timers[0].Id), SwiftEnum.Of("stageMessage", "Ten minutes")]);
        await Task.Delay(200); w.UpdateLayout();
        var all = (FrameworkElement)w.Content;
        Save(all, (int)all.ActualWidth, (int)all.ActualHeight, Path.Combine(folder, "macros.png"));
        w.Delete();
        Check("macros: deleted, and undo brings it back", lib.Show.Macros.All(m => m.Id != id));
        lib.Undo();
        Check("macros: undo after a delete", M(id).Actions.Count == 4);
        w.Close();
        lib.EditShow(s => s.Macros.RemoveAll(m => m.Id == id || m.Id == other.Id));
    }

    static RenderTargetBitmap Save(Visual v, int width, int height, string file)
    {
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        using var f = File.Create(file);
        png.Save(f);
        return bmp;
    }
    static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(o)).Select(i => VisualTreeHelper.GetChild(o, i))
        .SelectMany(c => c is T t ? [t, .. Find<T>(c)] : Find<T>(c));
    static int Colors(BitmapSource b)
    {
        var px = new int[b.PixelWidth * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px.Distinct().Count();
    }
}
