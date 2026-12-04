using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// The stage layouts: every layout on the left, the chosen one in the middle, and what is selected on the right.
/// Changes are saved as they are made, and show at once on a stage display that is using the layout.
public class StageEditor : FieldPanel
{
    static Store Lib => Store.Shared;

    /// What a layout can hold, with the size each starts at.
    static readonly (string Kind, string Title, double W, double H, double Size)[] Kinds = [
        ("currentText", "Current words", 900, 420, 60), ("nextText", "Next words", 900, 420, 60), ("currentSlide", "Current slide", 900, 506, 60), ("nextSlide", "Next slide", 900, 506, 60),
        ("notes", "Slide notes", 900, 420, 60), ("groupName", "Section", 480, 140, 70), ("nextGroup", "Next section", 480, 140, 70), ("playlistItem", "Song or item name", 480, 140, 70),
        ("clock", "Clock", 480, 140, 70), ("timer", "Timer", 480, 140, 70), ("videoCountdown", "Video countdown", 480, 140, 70), ("stageMessage", "Stage message", 900, 140, 60)];
    public static string Title(string kind) => Kinds.FirstOrDefault(k => k.Kind == kind).Title ?? kind switch { "playback" => "Playback (Mac only)", "screen" => "Screen output (Mac only)", _ => "Mac only" };

    static readonly (string Format, string Title)[] Clocks = [("h:mm:ss", "10:30:15"), ("h:mm", "10:30"), ("h:mm a", "10:30 AM"), ("HH:mm:ss", "22:30:15"), ("HH:mm", "22:30")];

    public Guid Chosen { get; private set; }
    public SlideCanvas Canvas { get; } = new();
    readonly StackPanel list = new(), items = new();
    string built = "?";

    StageLayout Layout => Lib.Show.StageLayouts.FirstOrDefault(l => l.Id == Chosen) ?? Lib.Show.StageLayouts[0];
    List<StageItem> Picked => Layout.Items.Where(i => Canvas.Picked.Contains(i.Id)).ToList();
    StageItem? First => Picked.FirstOrDefault();

    public StageEditor()
    {
        Background = Ui.Bg;
        Chosen = Lib.Show.StageLayouts[0].Id;
        Canvas.Pressing += Flush;
        Canvas.PickedChanged += Sync;
        Canvas.Changed += Moved;
        Canvas.Menu = ItemMenu;
        Canvas.Paint = Paint;

        var add = Ui.Button("New layout", New);
        add.Margin = new(10);
        var side = new DockPanel { Width = 190, Background = Ui.Surface };
        side.Children.Add(Ui.Dock(add, Dock.Bottom));
        side.Children.Add(Ui.Scroll(list));
        Children.Add(Ui.Dock(side, Dock.Left));
        Children.Add(Ui.Dock(new Border { Width = 300, Background = Ui.Surface, Child = Ui.Scroll(panel) }, Dock.Right));
        Children.Add(Ui.Dock(Header(), Dock.Top));
        Children.Add(Canvas);
        Loaded += (_, _) => { Lib.Changed += Refresh; Live.Shared.Tick += Canvas.InvalidateVisual; Live.Shared.Changed += Canvas.InvalidateVisual; };
        Unloaded += (_, _) => { Lib.Changed -= Refresh; Live.Shared.Tick -= Canvas.InvalidateVisual; Live.Shared.Changed -= Canvas.InvalidateVisual; };
        Refresh();
    }

    public static Window Window(Window? owner)
    {
        var e = new StageEditor();
        var w = new Window
        {
            Title = "Stage layouts", Owner = owner, Content = e, Width = 1240, Height = 700, MinWidth = 900, MinHeight = 450, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Bg, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        w.Closing += (_, _) => e.Flush();
        w.PreviewKeyDown += (_, k) => k.Handled = e.Key(k);
        return w;
    }

    // Changes

    /// Applies what is still being typed first: it belongs to what was selected until now.
    void Change(Action<StageLayout> a) { Flush(); Edit(a); }
    void Edit(Action<StageLayout> a) { var l = Layout; Lib.EditShow(_ => a(l)); }
    void Each(Action<StageItem> a) => Edit(_ => { foreach (var i in Picked) a(i); });

    void Moved() => Edit(l => { foreach (var i in l.Items) if (Canvas.Slide.Elements.FirstOrDefault(e => e.Id == i.Id) is { } e) i.Box = Json.Copy(e.Box); });

    public void Choose(Guid id) { Flush(); Canvas.Pick([]); Chosen = id; Refresh(); }
    public void New()
    {
        Flush(); Canvas.Pick([]);
        var l = new StageLayout { Name = "New layout" };
        Chosen = l.Id;
        Lib.EditShow(s => s.StageLayouts.Add(l));
    }
    void CopyLayout()
    {
        Flush(); Canvas.Pick([]);
        var from = Layout;
        var c = Json.Copy(from);
        c.Id = Guid.NewGuid(); c.Name += " copy";
        foreach (var i in c.Items) i.Id = Guid.NewGuid();
        Chosen = c.Id;
        Lib.EditShow(s => s.StageLayouts.Insert(s.StageLayouts.IndexOf(from) + 1, c));
    }
    public void DeleteLayout()
    {
        if (Lib.Show.StageLayouts.Count < 2) return;                    // a stage display always has one to show
        var l = Layout;
        if (App.Interactive && MessageBox.Show(System.Windows.Window.GetWindow(this)!, $"Delete \"{l.Name}\"? A stage display that uses it will show the first layout in the list. Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        Canvas.Pick([]);
        Lib.EditShow(s => s.StageLayouts.Remove(l));
    }

    public void Add(string kind)
    {
        var k = Kinds.First(x => x.Kind == kind);
        var i = new StageItem { Kind = kind, Size = k.Size, Box = new((Draw.W - k.W) / 2, (Draw.H - k.H) / 2, k.W, k.H), TimerID = kind == "timer" ? Lib.Show.Timers.FirstOrDefault()?.Id : null };
        Change(l => l.Items.Add(i));
        Canvas.Pick([i.Id]);
    }
    public void Delete() => Change(l => l.Items.RemoveAll(i => Canvas.Picked.Contains(i.Id)));
    public void Duplicate()
    {
        var copies = Picked.Select(Json.Copy).ToList();
        if (copies.Count == 0) return;
        foreach (var c in copies) { c.Id = Guid.NewGuid(); c.Box.X += 40; c.Box.Y += 40; }
        Change(l => l.Items.AddRange(copies));
        Canvas.Pick(copies.Select(c => c.Id));
    }
    void Order(bool front) => Change(l => { var p = Picked; l.Items.RemoveAll(p.Contains); l.Items.InsertRange(front ? l.Items.Count : 0, p); });
    void Arrange(Action a) { Flush(); a(); Moved(); }

    bool Key(KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == System.Windows.Input.Key.F1) { Live.Shared.Perform("clearAll"); return true; }
        if (Keyboard.FocusedElement is TextBox) return false;
        int by = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        bool Nudge(int x, int y)
        {
            if (First == null || Canvas.Busy) return false;
            Each(i => i.Box = new(i.Box.X + x * by, i.Box.Y + y * by, i.Box.W, i.Box.H));
            return true;
        }
        switch (e.Key, ctrl)
        {
            case (System.Windows.Input.Key.Left, false): return Nudge(-1, 0);
            case (System.Windows.Input.Key.Right, false): return Nudge(1, 0);
            case (System.Windows.Input.Key.Up, false): return Nudge(0, -1);
            case (System.Windows.Input.Key.Down, false): return Nudge(0, 1);
            case (System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back, false): if (First != null) Delete(); return true;
            case (System.Windows.Input.Key.Escape, false): Canvas.Pick([]); return true;
            case (System.Windows.Input.Key.A, true): Canvas.Pick(Layout.Items.Select(i => i.Id)); return true;
            case (System.Windows.Input.Key.D, true): Duplicate(); return true;
            case (System.Windows.Input.Key.Z, true): Lib.Undo(); return true;
            case (System.Windows.Input.Key.Y, true): Lib.Redo(); return true;
        }
        return false;
    }

    // The picture

    void Paint(DrawingContext dc)
    {
        dc.DrawRectangle(Layout.Background.Brush, null, new(0, 0, Draw.W, Draw.H));
        var edge = new Pen(Ui.Subtle, 2) { DashStyle = new([5, 4], 0) };
        foreach (var i in Layout.Items)
        {
            // Where it is being dragged to, before that is saved.
            var at = Canvas.Slide.Elements.FirstOrDefault(e => e.Id == i.Id)?.Box ?? i.Box;
            var now = i;
            if (at.Rect != i.Box.Rect) { now = Json.Copy(i); now.Box = at; }
            StageDraw.Item(dc, now, true);
            dc.DrawRectangle(null, edge, at.Rect);
            double px = 1 / Canvas.Scale;                               // the same size however big the picture is
            var name = new TextStyle { Font = "Segoe UI", Size = 11 * px, Weight = 400, Color = new(0.6, 0.6, 0.62), Shadow = false, HAlign = "trailing", VAlign = "top" };
            var tag = new Rect(at.X, at.Y + px, Math.Max(1, at.W - 4 * px), 16 * px);
            Draw.Words(dc, Title(i.Kind), name, tag);
        }
    }

    // Around it

    WrapPanel Header()
    {
        var w = new WrapPanel { Background = Ui.Surface };
        void Put(params UIElement[] es) { var r = Ui.Row(es); r.Margin = new(10, 6, 6, 6); w.Children.Add(r); }
        Put(Menu("+ Add", "Something for the stage display to show", () => Kinds.Select(k => Ui.Item(k.Title, () => Add(k.Kind)))));
        void Align(string to) => Arrange(() => Arranger.Align(Canvas.Selected, Canvas.BoxOf, to));
        void Space(bool across) => Arrange(() => Arranger.Distribute(Canvas.Selected, Canvas.BoxOf, across));
        Put(Menu("Align", "Line up what is selected: to the screen, or to each other when there are several", () => [
            Ui.Item("Left", () => Align("left")), Ui.Item("Center", () => Align("center")), Ui.Item("Right", () => Align("right")), new Separator(),
            Ui.Item("Top", () => Align("top")), Ui.Item("Middle", () => Align("middle")), Ui.Item("Bottom", () => Align("bottom")), new Separator(),
            Ui.Item("Space evenly across", () => Space(true)), Ui.Item("Space evenly down", () => Space(false))]));
        var snap = Box("Snap", "Snap to the middle, the edges and other items. Hold Ctrl to move freely.", v => Canvas.Snap = v);
        snap.IsChecked = true;
        Put(snap);
        Put(Ui.Button("↶", () => { Flush(); Lib.Undo(); }, "Undo (Ctrl+Z)"), Ui.Button("↷", () => { Flush(); Lib.Redo(); }, "Redo (Ctrl+Y)"));
        Put(Ui.Button("Show on stage now", () => { Flush(); Live.Shared.Perform(SwiftEnum.Of("setStageLayout", new System.Text.Json.Nodes.JsonObject { ["layout"] = Layout.Id.ToString().ToUpperInvariant() })); },
            "Puts this layout on every stage display until the look changes"));
        return w;
    }

    ContextMenu? ItemMenu() => First == null ? null : new()
    {
        Items = { Ui.Item("Duplicate", Duplicate), Ui.Item("Bring to front", () => Order(true)), Ui.Item("Send to back", () => Order(false)), new Separator(), Ui.Item("Delete", Delete) },
    };

    void Refresh()
    {
        Chosen = Layout.Id;                                             // the first one, when it was deleted
        list.Children.Clear();
        foreach (var l in Lib.Show.StageLayouts)
        {
            var row = new Border { Padding = new(12, 7, 8, 7), Cursor = Cursors.Hand, Background = l.Id == Chosen ? Ui.AccentSoft : Brushes.Transparent, Child = Ui.Text(l.Name, 13, l.Id == Chosen ? Ui.Accent : Ui.Ink) };
            row.MouseLeftButtonDown += (_, _) => Choose(l.Id);
            list.Children.Add(row);
        }
        if (!Canvas.Busy) Canvas.Show(new() { Elements = Layout.Items.Select(i => new SlideElement { Id = i.Id, Kind = "shape", Box = Json.Copy(i.Box) }).ToList() }, Canvas.Theme);
        Sync();
    }

    protected override void Sync()
    {
        var now = Chosen + string.Join(",", Picked.Select(i => i.Id + i.Kind)) + string.Join(",", Lib.Show.Timers.Select(t => t.Name));
        if (now != built) { built = now; BuildPanel(); }
        ShowNow();
        items.Children.Clear();
        foreach (var i in Enumerable.Reverse(Layout.Items))
        {
            bool on = Canvas.Picked.Contains(i.Id);
            var row = new Border { Padding = new(8, 5, 8, 5), Cursor = Cursors.Hand, Background = on ? Ui.AccentSoft : Brushes.Transparent, Child = Ui.Text(Title(i.Kind), 13, on ? Ui.Accent : Ui.Ink) };
            row.MouseLeftButtonDown += (_, _) => { Flush(); Canvas.Pick(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? Canvas.Picked.Append(i.Id) : [i.Id]); };
            items.Children.Add(row);
        }
        if (Layout.Items.Count == 0) items.Children.Add(Ui.Text("Nothing yet. Use + Add above the picture.", 12, Ui.Subtle));
    }

    void BuildPanel()
    {
        syncs.Clear();
        panel.Children.Clear();
        if (First != null) ItemPanel();
        Head("Items");
        (items.Parent as Panel)?.Children.Remove(items);
        panel.Children.Add(items);
        Head("This layout");
        Row("Name", Wide(Field(() => Layout.Name, v => { if (v.Trim() != "") Edit(l => l.Name = v.Trim()); })));
        Row("Color", Color("Behind everything", () => Layout.Background, c => Edit(l => l.Background = c)));
        Row("", Ui.Button("Duplicate", CopyLayout), Ui.Button("Delete", DeleteLayout));
    }

    void ItemPanel()
    {
        var kinds = Picked.Select(i => i.Kind).ToList();
        bool one = kinds.Count == 1, picture = kinds.All(k => k is "currentSlide" or "nextSlide");
        Head(one ? Title(kinds[0]) : $"{kinds.Count} items");
        if (kinds.All(k => k == "timer"))
            Row("Timer", Wide(Choice(Lib.Show.Timers.Select(t => t.Name), () => Lib.Show.Timers.FindIndex(t => t.Id == First?.TimerID), i => Each(x => x.TimerID = Lib.Show.Timers[i].Id), "Which timer")),
                Check("Its name above it", () => First?.ShowLabel != false, v => Each(x => x.ShowLabel = v)));
        if (kinds.All(k => k == "clock"))
            Row("Shows", Wide(Choice(Clocks.Select(c => c.Title), () => Array.FindIndex(Clocks, c => c.Format == (First?.ClockFormat ?? "h:mm:ss")), i => Each(x => x.ClockFormat = Clocks[i].Format), "How the time reads")));
        if (kinds.All(k => k is "groupName" or "nextGroup" or "playlistItem"))
            Row("Before", Wide(Field(() => First?.Prefix ?? (First?.Kind == "nextGroup" ? "Next: " : ""), v => Each(x => x.Prefix = v), 0, "Words in front of it, such as \"Next: \"")));
        if (!picture)
        {
            var font = Choice(Families, () => Families.IndexOf(First?.Font ?? "Figtree"), i => Each(x => x.Font = Families[i]), "Font");
            font.Width = 196; font.Margin = new(0, 0, 4, 0);
            Row("", font, Number(() => First?.Size ?? 60, v => Each(x => x.Size = v), 10, 600, "Size"));
            Row("", Switch("B", "Bold", () => (First?.Weight ?? 700) >= 600, () => { int w = (First?.Weight ?? 700) >= 600 ? 400 : 700; Each(x => x.Weight = w); }),
                Color("Color of the words", () => First?.Color, c => Each(x => x.Color = c)), Check("All caps", () => First?.Uppercase == true, v => Each(x => x.Uppercase = v)));
            string H() => First?.HAlign ?? (StageDraw.Centred(First?.Kind ?? "") ? "center" : "leading");
            string V() => First?.VAlign ?? (StageDraw.Centred(First?.Kind ?? "") ? "middle" : "top");
            Row("Across", [.. new[] { "Left", "Center", "Right" }.Select((t, i) => Switch(t, t, () => H() == Across[i], () => Each(x => x.HAlign = Across[i])))]);
            Row("Down", [.. new[] { "Top", "Middle", "Bottom" }.Select((t, i) => Switch(t, t, () => V() == Down[i], () => Each(x => x.VAlign = Down[i])))]);
            Row("Fill", Color("A box behind the words", () => First?.Fill, c => Each(x => x.Fill = c), () => Each(x => x.Fill = null)),
                Number(() => First?.CornerRadius ?? 0, v => Each(x => x.CornerRadius = v), 0, 999, "How rounded the corners are"));
        }
        Row("Border", Color("Border color", () => First?.BorderColor, c => Each(x => x.BorderColor = c), () => Each(x => x.BorderColor = null)),
            Number(() => First?.BorderWidth ?? 2, v => Each(x => x.BorderWidth = v), 0, 100, "Border width"));
        if (!one) return;
        TextBox Side(string tip, Func<Box, double> get, Action<Box, double> set, double min) => Number(() => First is { } i ? get(i.Box) : 0, v => Each(x => set(x.Box, v)), min, 10000, tip);
        Row("Place", Side("From the left", b => b.X, (b, v) => b.X = v, -10000), Side("From the top", b => b.Y, (b, v) => b.Y = v, -10000));
        Row("Size", Side("Width", b => b.W, (b, v) => b.W = v, 20), Side("Height", b => b.H, (b, v) => b.H = v, 20));
    }
}
