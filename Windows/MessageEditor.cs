using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// The messages an operator can put over the slides: each one on the left, the chosen one over a slide in the middle,
/// and its words and look on the right. Changes are saved as they are made.
public class MessageEditor : FieldPanel
{
    static Store Lib => Store.Shared;

    public Guid? Chosen { get; private set; }
    public SlideCanvas Canvas { get; } = new();
    /// The message's words, as they are being typed.
    public TextBox? Words { get; private set; }
    readonly StackPanel list = new();
    readonly TextBlock none = Ui.Text("No messages yet. Make one with New message.", 13, Ui.Subtle);
    string built = "?";

    MessageDef? Message => Lib.Show.Messages.FirstOrDefault(m => m.Id == Chosen);

    public MessageEditor()
    {
        Background = Ui.Bg;
        Chosen = Lib.Show.Messages.FirstOrDefault()?.Id;
        Canvas.Pressing += Flush;
        Canvas.Changed += () => { if (Canvas.Slide.Elements.FirstOrDefault() is { } e) Edit(m => m.Box = Json.Copy(e.Box)); };
        Canvas.Paint = Paint;
        var add = Ui.Button("New message", New);
        add.Margin = new(10);
        var side = new DockPanel { Width = 190, Background = Ui.Surface };
        side.Children.Add(Ui.Dock(add, Dock.Bottom));
        side.Children.Add(Ui.Scroll(list));
        Children.Add(Ui.Dock(side, Dock.Left));
        Children.Add(Ui.Dock(new Border { Width = 300, Background = Ui.Surface, Child = Ui.Scroll(panel) }, Dock.Right));
        none.HorizontalAlignment = HorizontalAlignment.Center;
        var middle = new Grid();
        middle.Children.Add(Canvas); middle.Children.Add(none);
        Children.Add(middle);
        Loaded += (_, _) => { Lib.Changed += Refresh; Live.Shared.Tick += Canvas.InvalidateVisual; };
        Unloaded += (_, _) => { Lib.Changed -= Refresh; Live.Shared.Tick -= Canvas.InvalidateVisual; };
        Refresh();
    }

    public static Window Window(Window? owner)
    {
        var e = new MessageEditor();
        var w = new Window
        {
            Title = "Messages", Owner = owner, Content = e, Width = 1240, Height = 700, MinWidth = 900, MinHeight = 450, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Bg, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        w.Closing += (_, _) => e.Flush();
        w.PreviewKeyDown += (_, k) => k.Handled = e.Key(k);
        return w;
    }

    // Changes

    void Edit(Action<MessageDef> a) { if (Message is { } m) Lib.EditShow(_ => a(m)); }
    void Restyle(Action<TextStyle> a) => Edit(m => a(m.Style));

    public void Choose(Guid id) { Flush(); Chosen = id; Refresh(); }
    public void New()
    {
        Flush();
        var m = new MessageDef { Name = "New message", Template = "{Name}, please come to the front desk" };
        Chosen = m.Id;
        Lib.EditShow(s => s.Messages.Add(m));
    }
    public void Copy()
    {
        Flush();
        if (Message is not { } m) return;
        var c = Json.Copy(m);
        c.Id = Guid.NewGuid(); c.Name += " copy";
        Chosen = c.Id;
        Lib.EditShow(s => s.Messages.Insert(s.Messages.IndexOf(m) + 1, c));
    }
    public void Delete()
    {
        Flush();
        if (Message is not { } m) return;
        int used = Steps.Uses(m.Id, "showMessage").Count;
        if (App.Interactive && MessageBox.Show(System.Windows.Window.GetWindow(this)!, $"Delete \"{m.Name}\"?" + (Live.Shared.Message?.Id == m.Id ? " It is on screen now, and will come off." : "")
            + (used > 0 ? $" {(used == 1 ? "One place shows" : $"{used} places show")} it, and will do nothing in its place." : "") + " Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        int at = Lib.Show.Messages.IndexOf(m);
        Chosen = (Lib.Show.Messages.ElementAtOrDefault(at + 1) ?? Lib.Show.Messages.ElementAtOrDefault(at - 1))?.Id;
        Lib.EditShow(s => s.Messages.Remove(m));
    }
    public void Move(int by)
    {
        Flush();
        if (Message is not { } m) return;
        int to = Lib.Show.Messages.IndexOf(m) + by;
        if (to >= 0 && to < Lib.Show.Messages.Count) Lib.EditShow(s => { s.Messages.Remove(m); s.Messages.Insert(to, m); });
    }

    /// Puts a blank, the time and so on into the words where the cursor is.
    public void Insert(string token)
    {
        if (Words is not { } w) return;
        int at = w.SelectionStart;
        w.SelectedText = "{" + token + "}";
        w.Select(at + token.Length + 2, 0);
        Flush();
    }
    void InsertBlank()
    {
        var w = System.Windows.Window.GetWindow(this)!;
        if (Dialogs.Ask(w, "A blank to fill in", "What goes in it, such as Child or Car", "Name") is not { } n) return;
        n = Regex.Replace(n, "[{}=]", "").Trim();
        if (n != "") Insert(n);
    }

    bool Key(KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F1) { Live.Shared.Perform("clearAll"); return true; }
        if (Keyboard.FocusedElement is TextBox) return false;
        int by = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        bool Nudge(int x, int y)
        {
            if (Message == null || Canvas.Busy) return false;
            Edit(m => m.Box = new(m.Box.X + x * by, m.Box.Y + y * by, m.Box.W, m.Box.H));
            return true;
        }
        switch (e.Key, Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            case (System.Windows.Input.Key.Left, false): return Nudge(-1, 0);
            case (System.Windows.Input.Key.Right, false): return Nudge(1, 0);
            case (System.Windows.Input.Key.Up, false): return Nudge(0, -1);
            case (System.Windows.Input.Key.Down, false): return Nudge(0, 1);
            case (System.Windows.Input.Key.Z, true): Lib.Undo(); return true;
            case (System.Windows.Input.Key.Y, true): Lib.Redo(); return true;
        }
        return false;
    }

    // What shows

    /// Over the live slide, or the first song's, with each blank showing what it starts with or its name.
    void Paint(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Black, null, new(0, 0, Draw.W, Draw.H));
        if (Message is not { } m) return;
        var p = Lib.Presentation(Live.Shared.Slide?.PresentationID) ?? Lib.Presentations.FirstOrDefault(x => x.Kind == "song" && x.Ordered().Count > 0);
        if ((Live.Shared.CurrentSlide ?? p?.Ordered().FirstOrDefault())?.Slide is { } s) Draw.Slide(dc, s, Lib.ThemeFor(p!), true, true);
        var now = new MessageDef { Template = Words?.Text.ReplaceLineEndings("\n") ?? m.Template };
        var text = now.Render(now.Fields().ToDictionary(f => f.Name, f => f.Start.Trim() == "" ? f.Name : f.Start));
        Draw.Element(dc, new() { Text = text, Box = Canvas.Slide.Elements.FirstOrDefault()?.Box ?? m.Box, Style = m.Style, Fill = m.Fill }, Lib.DefaultTheme, false);
    }

    void Refresh()
    {
        if (Message == null) Chosen = Lib.Show.Messages.FirstOrDefault()?.Id;
        list.Children.Clear();
        foreach (var m in Lib.Show.Messages)
        {
            var row = new Border { Padding = new(12, 7, 8, 7), Cursor = Cursors.Hand, Background = m.Id == Chosen ? Ui.AccentSoft : Brushes.Transparent, Child = Ui.Text(m.Name, 13, m.Id == Chosen ? Ui.Accent : Ui.Ink) };
            row.MouseLeftButtonDown += (_, _) => Choose(m.Id);
            list.Children.Add(row);
        }
        Canvas.Visibility = Message == null ? Visibility.Collapsed : Visibility.Visible;
        none.Visibility = Message == null ? Visibility.Visible : Visibility.Collapsed;
        if (!Canvas.Busy)
        {
            Canvas.Show(new() { Elements = Message is { } m ? [new SlideElement { Id = m.Id, Kind = "shape", Box = Json.Copy(m.Box) }] : [] }, Canvas.Theme);
            Canvas.Pick(Canvas.Slide.Elements.Select(e => e.Id));
        }
        Sync();
    }

    protected override void Sync()
    {
        var now = Chosen?.ToString() ?? "";
        if (now != built) { built = now; BuildPanel(); }
        ShowNow();
        Canvas.InvalidateVisual();
    }

    void BuildPanel()
    {
        syncs.Clear();
        panel.Children.Clear();
        Words = null;
        if (Message == null) return;
        MessageDef M() => Message ?? new();
        Head("Message");
        Row("Name", Wide(Field(() => M().Name, v => { if (v.Trim() != "") Edit(m => m.Name = v.Trim()); })));
        Words = Full(Field(() => M().Template, v => Edit(m => m.Template = v), 84, "What it says"));
        Row("", Words);
        var asks = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.Subtle, FontSize = 11, Width = 262 };
        void Asks()
        {
            var f = new MessageDef { Template = Words?.Text ?? "" }.Fields();
            asks.Text = f.Count == 0 ? "The operator only has to press Show." : "The operator fills in: " + string.Join(", ", f.Select(x => x.Name))
                + (f.All(x => x.Start == "") ? $". To start one with words in it, write {{{f[0].Name}=Like this}}." : ".");
        }
        Words.TextChanged += (_, _) => { Asks(); Canvas.InvalidateVisual(); };
        syncs.Add(Asks);
        Row("", Menu("Insert", "Something that changes each time", () => [
            Ui.Item("A blank to fill in…", InsertBlank), new Separator(), Ui.Item("The time", () => Insert("time")), Ui.Item("The date", () => Insert("date")), Ui.Item("The day", () => Insert("day")),
            .. Lib.Show.Timers.Select(t => Ui.Item(t.Name.Replace("_", "__"), () => Insert("timer:" + t.Name)))]));
        Row("", asks);

        Head("Look");
        var font = Choice(Families, () => Families.IndexOf(M().Style.Font), i => Restyle(s => s.Font = Families[i]), "Font");
        font.Width = 196; font.Margin = new(0, 0, 4, 0);
        Row("", font, Number(() => M().Style.Size, v => Restyle(s => s.Size = v), 8, 600, "Size"));
        Row("", Switch("B", "Bold", () => M().Style.Weight >= 600, () => Restyle(s => s.Weight = s.Weight >= 600 ? 400 : 700)), Switch("I", "Italic", () => M().Style.Italic, () => Restyle(s => s.Italic = !s.Italic)),
            Color("Color of the words", () => M().Style.Color, c => Restyle(s => s.Color = c)), Check("All caps", () => M().Style.Uppercase, v => Restyle(s => s.Uppercase = v)));
        Row("Across", [.. new[] { "Left", "Center", "Right" }.Select((t, i) => Switch(t, t, () => M().Style.HAlign == Across[i], () => Restyle(s => s.HAlign = Across[i])))]);
        Row("Down", [.. new[] { "Top", "Middle", "Bottom" }.Select((t, i) => Switch(t, t, () => M().Style.VAlign == Down[i], () => Restyle(s => s.VAlign = Down[i])))]);
        Row("Bar", Color("Color of the bar behind the words", () => M().Fill, c => Edit(m => m.Fill = c), () => Edit(m => m.Fill = new(0, 0, 0, 0))));
        Row("", Check("Shadow", () => M().Style.Shadow, v => Restyle(s => s.Shadow = v)), Check("Shrink to fit", () => M().Style.ShrinkToFit, v => Restyle(s => s.ShrinkToFit = v)));

        Effects(() => M().Style, Restyle);

        Head("Place");
        void Put(double x, double y, double w, double h) => Edit(m => m.Box = new(x, y, w, h));
        Row("", Ui.Button("Across the top", () => Put(0, 0, Draw.W, M().Box.H)), Ui.Button("Across the bottom", () => Put(0, Draw.H - M().Box.H, Draw.W, M().Box.H)));
        TextBox Side(string tip, Func<Box, double> get, Action<Box, double> set, double min) => Number(() => get(M().Box), v => Edit(m => set(m.Box, v)), min, 10000, tip);
        Row("Place", Side("From the left", b => b.X, (b, v) => b.X = v, -10000), Side("From the top", b => b.Y, (b, v) => b.Y = v, -10000));
        Row("Size", Side("Width", b => b.W, (b, v) => b.W = v, 20), Side("Height", b => b.H, (b, v) => b.H = v, 20));

        Head("This message");
        Row("", Ui.Button("Move up", () => Move(-1)), Ui.Button("Move down", () => Move(1)));
        Row("", Ui.Button("Duplicate", Copy), Ui.Button("Delete", Delete));
    }
}
