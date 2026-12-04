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
        w.Close();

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

    static RenderTargetBitmap Save(Visual v, int width, int height, string file)
    {
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        using var f = File.Create(file);
        png.Save(f);
        return bmp;
    }
    static int Colors(BitmapSource b)
    {
        var px = new int[b.PixelWidth * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px.Distinct().Count();
    }
}
