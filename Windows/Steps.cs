using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// What an action is, in words.
public static class Steps
{
    static ShowConfig Show => Store.Shared.Show;

    public static string Tag(SwiftEnum a) => a.Case switch
    {
        "setLook" => "Look",
        "setStageLayout" or "stageMessage" or "hideStageMessage" => "Stage",
        "playMedia" or "pauseMedia" or "resumeMedia" => "Media",
        "stopAudio" or "playAudioPlaylist" or "nextTrack" => "Music",
        "startTimer" or "stopTimer" or "resetTimer" => "Timer",
        "toggleProp" => "Overlay",
        "showMessage" or "hideMessage" => "Message",
        "clearAll" or "clear" or "clearToLogo" => "Clear",
        "wait" => "Wait",
        "sendOSC" => "OSC",
        "http" => "Web",
        "sendTCP" or "sendUDP" => "Text",
        "sendRossTalk" => "RossTalk",
        "macro" => "Macro",
        "next" or "previous" or "nextItem" or "previousItem" or "triggerSlide" or "triggerPlaylistItem" or "triggerGroup" => "Slides",
        _ => "Mac only",
    };

    public static string LayerName(string layer) => layer switch { "props" => "overlays", "slide" => "slide", _ => layer };

    public static string Say(SwiftEnum a)
    {
        string Timer() => Show.Timers.FirstOrDefault(t => t.Id == a.Id())?.Name ?? "a timer that was deleted";
        switch (a.Case)
        {
            case "next": return "Next slide";
            case "previous": return "Previous slide";
            case "nextItem": return "Next item in the service";
            case "previousItem": return "Previous item in the service";
            case "triggerSlide": return $"{Store.Shared.Presentation(a.Id("presentation"))?.Name ?? "A presentation that was deleted"}, slide {a.Int("index") + 1}, goes up";
            case "triggerPlaylistItem":
                var pl = Store.Shared.Playlist(a.Id("playlist"));
                var item = Store.Shared.Presentation(pl?.Items.ElementAtOrDefault(a.Int("item"))?.PresentationID)?.Name ?? $"item {a.Int("item") + 1}";
                return $"{pl?.Name ?? "A service that was deleted"}: {item}, slide {a.Int("slide") + 1}, goes up";
            case "triggerGroup": return $"Jump to {a.Str("name")}";
            case "clearAll": return "Clear every layer";
            case "clear": return $"Clear the {LayerName(a.Str())}";
            case "clearToLogo": return "Clear to the logo";
            case "setLook": return $"Every screen to the {Show.Looks.FirstOrDefault(l => l.Id == a.Id())?.Name ?? "(deleted)"} look";
            case "setStageLayout":
                var screen = a.MaybeId("screen") is { } sid ? Show.Screens.FirstOrDefault(s => s.Id == sid)?.Name : null;
                return $"{screen ?? "Stage"} shows the {Show.StageLayouts.FirstOrDefault(l => l.Id == a.Id("layout"))?.Name ?? "(deleted)"} layout";
            case "macro": return $"Run {Show.Macros.FirstOrDefault(m => m.Id == a.Id())?.Name ?? "a macro that was deleted"}";
            case "toggleProp": return $"Overlay {Show.Props.FirstOrDefault(p => p.Id == a.Id())?.Name ?? "(deleted)"}, on or off";
            case "showMessage":
                var def = Show.Messages.FirstOrDefault(m => m.Id == a.Id());
                return def == null ? "A message that was deleted" : $"Message: {def.Render(a.As<Dictionary<string, string>>("_1") ?? [])}";
            case "hideMessage": return "Hide the message";
            case "stageMessage": return $"Stage message: {a.Str()}";
            case "hideStageMessage": return "Hide the stage message";
            case "startTimer": return $"Start {Timer()}";
            case "stopTimer": return $"Stop {Timer()}";
            case "resetTimer": return $"Reset {Timer()}";
            case "playMedia": return $"Play {a.As<MediaRef>()?.Name}";
            case "stopAudio": return "Fade out the music";
            case "playAudioPlaylist": return $"Play the {Show.AudioPlaylists.FirstOrDefault(p => p.Id == a.Id())?.Name ?? "(deleted)"} music";
            case "nextTrack": return "Skip to the next song in the music";
            case "pauseMedia": return "Pause the media";
            case "resumeMedia": return "Resume the media";
            case "http": return $"Web request ({a.Str("method")}) to {WebSender.Place(a.Str("url"))}";
            case "sendTCP" or "sendUDP" or "sendRossTalk":
                var text = SentText(a).Trim().Split('\n', '\r')[0];
                return $"Send \"{(text.Length > 60 ? text[..60] + "…" : text)}\" to {a.Str("host")}:{a.Int("port")}";
            case "sendOSC": return $"Send {$"{a.Str("address")} {Words(a)}".Trim()} to {a.Str("host")}:{a.Int("port")}";
            case "wait": return $"Wait {a.Num():0.##} {(a.Num() == 1 ? "second" : "seconds")}";
        }
        // Kept for the Mac app: "sendMIDI" reads as "Send MIDI".
        var words = Regex.Replace(a.Case, "(?<=[a-z])(?=[A-Z])", " ");
        return char.ToUpperInvariant(words[0]) + words[1..] + " (does nothing on Windows yet)";
    }

    /// What an OSC step sends after its address. Quotes keep words together.
    public static string Words(SwiftEnum osc) => string.Join(' ', (osc.As<List<string>>("args") ?? []).Select(s => s == "" || s.Contains(' ') ? $"\"{s}\"" : s));
    public static SwiftEnum Osc(string host, int port, string address, string words) => new("sendOSC", new()
    {
        ["host"] = host, ["port"] = port, ["address"] = address,
        ["args"] = new JsonArray([.. Regex.Matches(words, "\"([^\"]*)\"|\\S+").Select(m => (JsonNode)(m.Groups[1].Success ? m.Groups[1].Value : m.Value))]),
    });

    public static string SentText(SwiftEnum a) => a.Str(a.Case == "sendRossTalk" ? "command" : "text");
    /// `kind` is sendTCP, sendUDP or sendRossTalk.
    public static SwiftEnum Text(string kind, string host, int port, string text) => new(kind, new() { ["host"] = host, ["port"] = port, [kind == "sendRossTalk" ? "command" : "text"] = text });

    public static SwiftEnum Http(string method, string url, string body) => new("http", new() { ["method"] = method, ["url"] = url, ["body"] = body });

    /// One a line, for a button's tip.
    public static string? Summary(IReadOnlyList<SwiftEnum> steps) =>
        steps.Count == 0 ? null : string.Join(Environment.NewLine, steps.Take(12).Select((a, i) => $"{i + 1}.  {Say(a)}").Concat(steps.Count > 12 ? [$"and {steps.Count - 12} more"] : []));

    /// Where a macro runs from.
    /// Where a macro runs from, or another kind of step with that id.
    public static List<string> Uses(Guid id, string step = "macro")
    {
        bool Runs(IEnumerable<SwiftEnum> steps) => steps.Any(a => a.Case == step && a.Id() == id);
        return [
            .. Store.Shared.Presentations.SelectMany(p => p.Ordered().Where(s => Runs(s.Slide.Actions)).Select(s => $"{p.Name}, slide {s.Index + 1}")),
            .. Show.Macros.Where(m => m.Id != id && Runs(m.Actions)).Select(m => $"The {m.Name} macro"),
            .. Show.Timers.SelectMany(t => t.Cues.Where(c => Runs(c.Actions)).Select(c => $"{t.Name} at {Live.Format(c.At)}"))];
    }

    static SwiftEnum A(string name) => SwiftEnum.Of(name);
    static SwiftEnum Wait(double s) => SwiftEnum.Of("wait", new JsonObject { ["_0"] = s });

    /// The menu of everything a step can be. Steps that need words or a number ask for them first.
    public static ContextMenu Menu(Window owner, Guid? exceptMacro, Action<SwiftEnum> pick)
    {
        var menu = new ContextMenu();
        void Sub(string title, IEnumerable<(string Title, Func<SwiftEnum?> Make)> items)
        {
            var sub = new MenuItem { Header = title };
            foreach (var (t, make) in items) sub.Items.Add(Ui.Item(t.Replace("_", "__"), () => { if (make() is { } a) pick(a); }));
            if (sub.Items.Count > 0) menu.Items.Add(sub);
        }
        (string, Func<SwiftEnum?>) Plain(SwiftEnum a) => (Say(a), () => a);
        (string, Func<SwiftEnum?>) Ask(string title, SwiftEnum start) => (title, () => Change(owner, start));
        var first = Store.Shared.Presentations.FirstOrDefault(p => p.Ordered().Count > 0);

        Sub("Look", Show.Looks.Select(l => Plain(SwiftEnum.Of("setLook", l.Id))));
        Sub("Slides", [Plain(A("next")), Plain(A("previous")), Plain(A("nextItem")), Plain(A("previousItem")),
            Ask("Jump to a section…", SwiftEnum.Of("triggerGroup", new JsonObject { ["name"] = "Chorus" })), .. first == null ? [] : new[] { Ask("A slide…", Commands.Slide(first, 1)) }]);
        Sub("Media", [.. Show.Media.Select(m => Plain(SwiftEnum.Of("playMedia", m))), Plain(A("pauseMedia")), Plain(A("resumeMedia"))]);
        Sub("Music", [.. Show.AudioPlaylists.Select(p => Plain(SwiftEnum.Of("playAudioPlaylist", p.Id))), Plain(A("nextTrack")), Plain(A("stopAudio"))]);
        Sub("Stage", [.. Show.StageLayouts.Select(l => Plain(SwiftEnum.Of("setStageLayout", new JsonObject { ["layout"] = l.Id.ToString().ToUpperInvariant() }))),
            Ask("Stage message…", SwiftEnum.Of("stageMessage", "")), Plain(A("hideStageMessage"))]);
        Sub("Timer", Show.Timers.SelectMany(t => new[] { "startTimer", "stopTimer", "resetTimer" }.Select(v => Plain(SwiftEnum.Of(v, t.Id)))));
        Sub("Overlay", Show.Props.Select(p => Plain(SwiftEnum.Of("toggleProp", p.Id))));
        Sub("Message", [.. Show.Messages.Select(m => Ask(m.Name + (m.Fields().Count > 0 ? "…" : ""), SwiftEnum.Of("showMessage", new JsonObject { ["_0"] = m.Id.ToString().ToUpperInvariant(), ["_1"] = new JsonObject() }))), Plain(A("hideMessage"))]);
        Sub("Clear", [Plain(A("clearAll")), Plain(A("clearToLogo")), .. ScreenLook.AllLayers.Select(l => Plain(SwiftEnum.Of("clear", l)))]);
        Sub("Run a macro", Show.Macros.Where(m => m.Id != exceptMacro).Select(m => Plain(SwiftEnum.Of("macro", m.Id))));
        // The same equipment as last time, most often.
        var last = Show.Macros.SelectMany(m => m.Actions).LastOrDefault(a => a.Case == "sendOSC");
        menu.Items.Add(Ui.Item("Send OSC…", () => { if (Change(owner, Osc(last?.Str("host") ?? "", last?.Int("port") ?? 8000, "/cue/go", "")) is { } a) pick(a); }));
        var lastText = Show.Macros.SelectMany(m => m.Actions).LastOrDefault(a => a.Case is "sendTCP" or "sendUDP" or "sendRossTalk");
        menu.Items.Add(Ui.Item("Send text…", () => { if (Change(owner, Text(lastText?.Case ?? "sendTCP", lastText?.Str("host") ?? "", lastText?.Int("port") ?? 9000, "")) is { } a) pick(a); }));
        menu.Items.Add(Ui.Item("Send a web request…", () => { if (Change(owner, Http("GET", "http://", "")) is { } a) pick(a); }));
        menu.Items.Add(Ui.Item("Wait…", () => { if (Change(owner, Wait(1)) is { } a) pick(a); }));
        return menu;
    }

    /// True for a step with words or numbers of its own.
    public static bool HasDetails(SwiftEnum a) => a.Case is "triggerGroup" or "triggerSlide" or "stageMessage" or "wait" or "sendOSC" or "http" or "sendTCP" or "sendUDP" or "sendRossTalk"
        || a.Case == "showMessage" && Show.Messages.FirstOrDefault(m => m.Id == a.Id())?.Fields().Count > 0;

    /// Asks for a step's words or numbers. Null when the operator cancels.
    static SwiftEnum? Change(Window owner, SwiftEnum a)
    {
        switch (a.Case)
        {
            case "triggerGroup": return Dialogs.Ask(owner, "Jump to a section", "Its name, such as Chorus. It looks in the song that is live.", a.Str("name")) is { } g ? SwiftEnum.Of("triggerGroup", new JsonObject { ["name"] = g }) : null;
            case "stageMessage": return Dialogs.Ask(owner, "Stage message", "Words for the stage display", a.Str()) is { } s ? SwiftEnum.Of("stageMessage", s) : null;
            case "wait":
                return Dialogs.Ask(owner, "Wait", "Seconds before the next step", a.Num().ToString("0.##")) is { } w && double.TryParse(w, NumberStyles.Float, CultureInfo.CurrentCulture, out var secs) && secs is > 0 and <= 86400 ? Wait(secs) : null;
            case "sendOSC": return Dialogs.Osc(owner, a);
            case "http": return Dialogs.Http(owner, a);
            case "sendTCP" or "sendUDP" or "sendRossTalk": return Dialogs.SendText(owner, a);
            case "triggerSlide": return Dialogs.PickSlide(owner, a.Id("presentation"), a.Int("index"));
            case "showMessage":
                if (Show.Messages.FirstOrDefault(m => m.Id == a.Id()) is not { } def || def.Fields() is not { Count: > 0 } fields) return a;
                var had = a.As<Dictionary<string, string>>("_1") ?? [];
                if (Dialogs.Ask(owner, def.Name, fields.Select(f => (f.Name, had.GetValueOrDefault(f.Name, f.Start))).ToArray()) is not { } said) return null;
                var values = new JsonObject();
                for (int i = 0; i < fields.Count; i++) values[fields[i].Name] = said[i];
                return SwiftEnum.Of("showMessage", new JsonObject { ["_0"] = def.Id.ToString().ToUpperInvariant(), ["_1"] = values });
        }
        return a;
    }
    public static SwiftEnum? Details(Window owner, SwiftEnum a) => Change(owner, a);
}

/// Steps in order, for a macro or a slide. Click one to change it.
public class StepList : StackPanel
{
    readonly Func<IReadOnlyList<SwiftEnum>> get;
    readonly Action<List<SwiftEnum>> save;
    readonly Guid? macro;
    readonly string empty;
    string shown = "?";

    public StepList(Func<IReadOnlyList<SwiftEnum>> get, Action<List<SwiftEnum>> save, string empty, Guid? macro = null)
    {
        (this.get, this.save, this.empty, this.macro) = (get, save, empty, macro);
        Refresh();
    }

    void Change(Action<List<SwiftEnum>> a) { var l = get().ToList(); a(l); save(l); Refresh(); }
    public void Add(SwiftEnum a) => Change(l => l.Add(a));
    public void Remove(int i) => Change(l => l.RemoveAt(i));
    public void Move(int i, int by) => Change(l => { var a = l[i]; l.RemoveAt(i); l.Insert(Math.Clamp(i + by, 0, l.Count), a); });

    void Pick(UIElement at, Action<SwiftEnum> pick)
    {
        var m = Steps.Menu(Window.GetWindow(this)!, macro, pick);
        m.PlacementTarget = at; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.IsOpen = true;
    }

    /// Redraws when the steps, or the names in them, changed.
    public void Refresh()
    {
        var steps = get();
        var now = string.Join("\n", steps.Select(a => Steps.Say(a) + a));
        if (now == shown) return;
        shown = now;
        Children.Clear();
        if (steps.Count == 0) { var t = Ui.Text(empty, 12, Ui.Subtle); t.TextWrapping = TextWrapping.Wrap; t.Margin = new(0, 2, 0, 6); Children.Add(t); }
        for (int n = 0; n < steps.Count; n++)
        {
            int i = n;
            var a = steps[i];
            var row = new DockPanel { Background = Brushes.Transparent, Margin = new(0, 0, 0, 4) };
            Button Small(string s, string tip, bool on, Action click)
            {
                var b = Ui.Button(s, click, tip);
                b.Padding = new(5, 1, 5, 1); b.Margin = new(2, 0, 0, 0); b.IsEnabled = on;
                System.Windows.Automation.AutomationProperties.SetName(b, tip);
                return b;
            }
            row.Children.Add(Ui.Dock(Ui.Row(Small("↑", "Earlier", i > 0, () => Move(i, -1)), Small("↓", "Later", i < steps.Count - 1, () => Move(i, 1)), Small("×", "Remove this step", true, () => Remove(i))), Dock.Right));
            var words = Ui.Text(Steps.Say(a), 12);
            words.TextWrapping = TextWrapping.Wrap; words.TextTrimming = TextTrimming.None;
            var tag = Ui.Caps(Steps.Tag(a), Ui.Accent);
            tag.FontSize = 9;
            var b = new Border { Child = Ui.Column(tag, words), Background = Ui.Raised, CornerRadius = new(4), Padding = new(8, 3, 8, 4), Cursor = Cursors.Hand, ToolTip = "Click to change this step" };
            b.MouseLeftButtonUp += (_, _) =>
            {
                if (!Steps.HasDetails(a)) Pick(b, x => Change(l => l[i] = x));
                else if (Steps.Details(Window.GetWindow(this)!, a) is { } x) Change(l => l[i] = x);
            };
            row.Children.Add(b);
            Children.Add(row);
        }
        Button add = null!;
        add = Ui.Button("Add a step", () => Pick(add, Add));
        add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new(0, 2, 0, 0);
        Children.Add(add);
    }
}

/// Every macro, and the steps of the chosen one. Changes are saved as they are made.
public class MacroWindow : Window
{
    static Store Lib => Store.Shared;
    static readonly string[] Colors = ["#CAE7F9", "#E6E7E8", "#7D93AB", "#B68E8C", "#BBA67F", "#9D90B3", "#88A59B", "#8CA7B5", "#F2B84B", "#EF4136"];

    public Guid? Chosen { get; private set; }
    readonly StackPanel list = new(), uses = new();
    readonly ContentControl detail = new() { Focusable = false };
    Guid? built;
    TextBox? name;
    Action sync = () => { };
    public StepList? StepList { get; private set; }

    Macro? Now => Lib.Show.Macros.FirstOrDefault(m => m.Id == Chosen);

    public MacroWindow(Guid? open = null)
    {
        Title = "Macros"; Width = 760; Height = 620; MinWidth = 600; MinHeight = 400; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Bg; Foreground = Ui.Ink; FontFamily = Ui.Font; FontSize = 13;
        Chosen = open ?? Lib.Show.Macros.FirstOrDefault()?.Id;
        var add = Ui.Button("New macro", New);
        add.Margin = new(10);
        var side = new DockPanel { Width = 220, Background = Ui.Surface };
        side.Children.Add(Ui.Dock(add, Dock.Bottom));
        side.Children.Add(Ui.Scroll(list));
        var root = new DockPanel { Background = Ui.Bg };
        root.Children.Add(Ui.Dock(side, Dock.Left));
        root.Children.Add(Ui.Scroll(detail));
        Content = root;
        Lib.Changed += Refresh;
        Closing += (_, _) => SaveName();
        Closed += (_, _) => Lib.Changed -= Refresh;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F1) Live.Shared.Perform("clearAll");                        // as everywhere
            else if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox) return;
            else if (e.Key == Key.Z) Lib.Undo();
            else if (e.Key == Key.Y) Lib.Redo();
            else return;
            e.Handled = true;
        };
        Refresh();
    }

    void Edit(Action<Macro> a) { if (Now is { } m) Lib.EditShow(_ => a(m)); }
    public void Choose(Guid id) { SaveName(); Chosen = id; Refresh(); }

    public void New()
    {
        SaveName();
        var m = new Macro { Name = "New macro" };
        Chosen = m.Id;
        Lib.EditShow(s => s.Macros.Add(m));
        UpdateLayout();                                 // it can't take the keyboard until it is on the window
        name?.Focus(); name?.SelectAll();
    }

    public void SaveName()
    {
        if (name?.Text.Trim() is { Length: > 0 } n && Now is { } m && built == m.Id && m.Name != n) Edit(x => x.Name = n);
    }

    public void Delete()
    {
        if (Now is not { } m) return;
        int used = Steps.Uses(m.Id).Count;
        if (App.Interactive && MessageBox.Show(this, $"Delete \"{m.Name}\"?" + (used > 0 ? $" {(used == 1 ? "One place runs" : $"{used} places run")} it, and will do nothing in its place." : "") + " Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        int at = Lib.Show.Macros.IndexOf(m);
        var next = Lib.Show.Macros.ElementAtOrDefault(at + 1) ?? Lib.Show.Macros.ElementAtOrDefault(at - 1);
        Chosen = next?.Id;
        Lib.EditShow(s => s.Macros.Remove(m));
    }

    void Copy()
    {
        SaveName();
        if (Now is not { } m) return;
        var c = Json.Copy(m);
        c.Id = Guid.NewGuid(); c.Name += " copy";
        Chosen = c.Id;
        Lib.EditShow(s => s.Macros.Insert(s.Macros.IndexOf(m) + 1, c));
    }

    void Move(int by)
    {
        if (Now is not { } m) return;
        int to = Lib.Show.Macros.IndexOf(m) + by;
        if (to >= 0 && to < Lib.Show.Macros.Count) Lib.EditShow(s => { s.Macros.Remove(m); s.Macros.Insert(to, m); });
    }

    void Refresh()
    {
        if (Now == null) Chosen = Lib.Show.Macros.FirstOrDefault()?.Id;
        list.Children.Clear();
        foreach (var m in Lib.Show.Macros)
        {
            var row = new Border
            {
                Padding = new(12, 7, 8, 7), Cursor = Cursors.Hand, Background = m.Id == Chosen ? Ui.AccentSoft : Brushes.Transparent,
                Child = Ui.Row(new Border { Width = 8, Height = 8, CornerRadius = new(2), Background = m.Color.Brush, Margin = new(0, 0, 8, 0) }, Ui.Text(m.Name, 13, m.Id == Chosen ? Ui.Accent : Ui.Ink)),
            };
            row.MouseLeftButtonDown += (_, _) => Choose(m.Id);
            list.Children.Add(row);
        }
        if (built != Chosen || Chosen == null) Build();
        sync();
    }

    void Build()
    {
        built = Chosen;
        name = null; StepList = null; sync = () => { };
        if (Now is not { } m) { detail.Content = new Border { Padding = new(22), Child = Ui.Text("No macros yet. A macro is a button that does several things at once.", 13, Ui.Subtle) }; return; }
        var id = m.Id;
        var p = new StackPanel { Margin = new(22, 18, 22, 22) };
        void Head(string s) { var h = Ui.Caps(s); h.Margin = new(0, 18, 0, 8); p.Children.Add(h); }

        var box = name = new TextBox { Text = m.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, ToolTip = "Its name, as on its button" };
        box.LostKeyboardFocus += (_, _) => SaveName();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) SaveName(); };
        p.Children.Add(box);
        var buttons = new WrapPanel { Margin = new(0, 10, 0, 0) };
        buttons.Children.Add(Ui.Button("Run now", () => Live.Shared.Perform(SwiftEnum.Of("macro", id)), "Does every step on the screens now", true));
        buttons.Children.Add(Ui.Button("Move up", () => Move(-1))); buttons.Children.Add(Ui.Button("Move down", () => Move(1)));
        buttons.Children.Add(Ui.Button("Duplicate", Copy)); buttons.Children.Add(Ui.Button("Delete", Delete));
        p.Children.Add(buttons);

        Head("Steps, in order");
        var steps = StepList = new StepList(() => Now?.Actions ?? [], l => Edit(x => { x.Actions = l; x.ByOperator(); }), "No steps yet. Add what this button should do, in order.", id);
        p.Children.Add(steps);

        Head("Its button");
        var colors = new WrapPanel();
        var patches = Colors.Select(hex => (hex, Patch: new Border { Width = 26, Height = 26, CornerRadius = new(4), Margin = new(0, 0, 6, 0), BorderThickness = new(2), Background = RGBA.Hex(hex)!.Brush, Cursor = Cursors.Hand, ToolTip = hex })).ToList();
        foreach (var (hex, patch) in patches) { patch.MouseLeftButtonDown += (_, _) => Edit(x => x.Color = RGBA.Hex(hex)!); colors.Children.Add(patch); }
        p.Children.Add(colors);
        var moment = new CheckBox { Content = "A part of the service", Foreground = Ui.Ink, Margin = new(0, 8, 0, 0), ToolTip = "Worship, Sermon, Walk-out: its button stays lit until another part begins" };
        moment.Click += (_, _) => Edit(x => x.Moment = moment.IsChecked == true);
        p.Children.Add(moment);
        Head("Runs from");
        (uses.Parent as Panel)?.Children.Remove(uses);
        p.Children.Add(uses);

        sync = () =>
        {
            if (Now is not { } now) return;
            if (!box.IsKeyboardFocused) box.Text = now.Name;
            steps.Refresh();
            moment.IsChecked = now.Moment;
            foreach (var (hex, patch) in patches) patch.BorderBrush = now.Color.HexString == hex ? Ui.Ink : Brushes.Transparent;
            uses.Children.Clear();
            var from = Steps.Uses(now.Id);
            if (from.Count == 0) uses.Children.Add(Ui.Text("Only its own button.", 12, Ui.Subtle));
            foreach (var u in from.Take(30)) uses.Children.Add(Ui.Text(u, 12, Ui.Muted));
        };
        detail.Content = p;
    }
}
