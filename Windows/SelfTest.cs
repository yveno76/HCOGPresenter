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
