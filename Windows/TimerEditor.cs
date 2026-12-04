using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// The timers: each one on the left, and what it counts and does on the right. Changes are saved as they are made and
/// count for a timer that is running, except new service times: it keeps the service it started with.
public class TimerEditor : FieldPanel
{
    static Store Lib => Store.Shared;
    static Live Now => Live.Shared;
    static readonly (string Kind, string Title)[] Kinds = [("countdown", "Count down from a length of time"), ("countdownToTime", "Count down to a time of day"), ("toNextService", "Count down to the next service"), ("elapsed", "Count up")];

    public Guid? Chosen { get; private set; }
    readonly StackPanel list = new();
    readonly TextBlock value = Ui.Text("", 40, Ui.Ink, FontWeights.SemiBold);
    string built = "?";

    TimerDef? Timer => Lib.Show.Timers.FirstOrDefault(t => t.Id == Chosen);

    public TimerEditor()
    {
        Background = Ui.Bg;
        Chosen = Lib.Show.Timers.FirstOrDefault()?.Id;
        panel.Margin = new(22, 18, 22, 22);
        var add = Ui.Button("New timer", New);
        add.Margin = new(10);
        var side = new DockPanel { Width = 220, Background = Ui.Surface };
        side.Children.Add(Ui.Dock(add, Dock.Bottom));
        side.Children.Add(Ui.Scroll(list));
        Children.Add(Ui.Dock(side, Dock.Left));
        Children.Add(Ui.Scroll(panel));
        Loaded += (_, _) => { Lib.Changed += Refresh; Now.Tick += ShowValue; };
        Unloaded += (_, _) => { Lib.Changed -= Refresh; Now.Tick -= ShowValue; };
        Refresh();
    }

    public static Window Window(Window? owner)
    {
        var e = new TimerEditor();
        var w = new Window
        {
            Title = "Timers", Owner = owner, Content = e, Width = 780, Height = 640, MinWidth = 640, MinHeight = 400, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.Bg, Foreground = Ui.Ink, FontFamily = Ui.Font, FontSize = 13,
        };
        w.Closing += (_, _) => e.Flush();
        w.PreviewKeyDown += (_, k) =>
        {
            if (k.Key == Key.F1) Now.Perform("clearAll");
            else if (Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox) return;
            else if (k.Key == Key.Z) Lib.Undo();
            else if (k.Key == Key.Y) Lib.Redo();
            else return;
            k.Handled = true;
        };
        return w;
    }

    /// "5" is five minutes, "5:30" has seconds, "1:05:00" has hours.
    public static double? Length(string s)
    {
        var parts = s.Trim().Split(':');
        if (parts.Length > 3) return null;
        double total = 0;
        foreach (var p in parts)
        {
            if (!double.TryParse(p, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var v)) return null;
            total = total * 60 + v;
        }
        if (parts.Length == 1) total *= 60;
        return total < 100 * 3600 ? Math.Round(total) : null;
    }

    /// "10:30", "10:30 AM", "22:30" or just "10".
    public static TimeSpan? Time(string s)
    {
        s = s.Trim();
        if (int.TryParse(s, out _)) s += ":00";
        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var t) && t.Date == default ? t.TimeOfDay : null;
    }
    static string Say(TimeSpan t) => DateTime.Today.Add(t).ToShortTimeString();

    // Changes

    void Edit(Action<TimerDef> a) { if (Timer is { } t) Lib.EditShow(_ => a(t)); }

    public void Choose(Guid id) { Flush(); Chosen = id; Refresh(); }
    public void New()
    {
        Flush();
        var t = new TimerDef { Name = "New timer" };
        Chosen = t.Id;
        Lib.EditShow(s => s.Timers.Add(t));
    }
    void Copy()
    {
        Flush();
        if (Timer is not { } t) return;
        var c = Json.Copy(t);
        c.Id = Guid.NewGuid(); c.Name += " copy";
        Chosen = c.Id;
        Lib.EditShow(s => s.Timers.Insert(s.Timers.IndexOf(t) + 1, c));
    }
    void Move(int by)
    {
        Flush();
        if (Timer is not { } t) return;
        int to = Lib.Show.Timers.IndexOf(t) + by;
        if (to >= 0 && to < Lib.Show.Timers.Count) Lib.EditShow(s => { s.Timers.Remove(t); s.Timers.Insert(to, t); });
    }
    public void Delete()
    {
        Flush();
        if (Timer is not { } t) return;
        int steps = new[] { "startTimer", "stopTimer", "resetTimer" }.SelectMany(s => Steps.Uses(t.Id, s)).Distinct().Count();
        var stage = Lib.Show.StageLayouts.Where(l => l.Items.Any(i => i.Kind == "timer" && i.TimerID == t.Id)).Select(l => l.Name).ToList();
        if (App.Interactive && MessageBox.Show(System.Windows.Window.GetWindow(this)!, $"Delete \"{t.Name}\"?" + (steps > 0 ? $" {(steps == 1 ? "One macro, slide or timer uses" : $"{steps} macros, slides or timers use")} it." : "")
            + (stage.Count > 0 ? $" It leaves a gap in these stage layouts: {string.Join(", ", stage)}." : "") + " Ctrl+Z brings it back.", App.Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        int at = Lib.Show.Timers.IndexOf(t);
        Chosen = (Lib.Show.Timers.ElementAtOrDefault(at + 1) ?? Lib.Show.Timers.ElementAtOrDefault(at - 1))?.Id;
        Lib.EditShow(s => s.Timers.Remove(t));
    }

    // What shows

    void ShowValue()
    {
        if (Timer is not { } t) return;
        double v = Now.TimerValue(t);
        value.Text = Live.Format(v);
        value.Foreground = v < 0 ? Ui.Danger : Ui.Ink;
    }

    void Refresh()
    {
        if (Timer == null) Chosen = Lib.Show.Timers.FirstOrDefault()?.Id;
        list.Children.Clear();
        foreach (var t in Lib.Show.Timers)
        {
            var row = new Border { Padding = new(12, 7, 8, 7), Cursor = Cursors.Hand, Background = t.Id == Chosen ? Ui.AccentSoft : Brushes.Transparent, Child = Ui.Text(t.Name, 13, t.Id == Chosen ? Ui.Accent : Ui.Ink) };
            row.MouseLeftButtonDown += (_, _) => Choose(t.Id);
            list.Children.Add(row);
        }
        Sync();
    }

    protected override void Sync()
    {
        var now = $"{Chosen} {Timer?.Kind} {Timer?.Cues.Count} {string.Join(",", Lib.Show.ServiceTimes.Select(t => t.Id))}";
        if (now != built) { built = now; BuildPanel(); }
        ShowNow();
        ShowValue();
    }

    TextBlock Note(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Subtle, FontSize = 11, MaxWidth = 480, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 0, 0, 6) };

    void BuildPanel()
    {
        syncs.Clear();
        panel.Children.Clear();
        if (Timer is not { } timer) { panel.Children.Add(Ui.Text("No timers yet. Make one with New timer.", 13, Ui.Subtle)); return; }
        TimerDef T() => Timer ?? new();
        var id = timer.Id;
        (value.Parent as Panel)?.Children.Remove(value);
        value.Margin = new(0, 0, 18, 0);
        void Do(string step) { Flush(); Now.Perform(SwiftEnum.Of(step, id)); }
        Row("", value, Ui.Button("Start", () => Do("startTimer"), null, true), Ui.Button("Stop", () => Do("stopTimer")), Ui.Button("Reset", () => Do("resetTimer")));
        Row("Name", Wide(Field(() => T().Name, v => { if (v.Trim() != "") Edit(t => t.Name = v.Trim()); })));
        var kind = Choice(Kinds.Select(k => k.Title), () => Array.FindIndex(Kinds, k => k.Kind == T().Kind), i => Edit(t => t.Kind = Kinds[i].Kind), "What it counts");
        kind.Width = 262;
        Row("Counts", kind);
        TextBox Small(Func<string> get, Action<string> set, string tip) { var f = Field(get, set, 0, tip); f.Width = 96; return f; }
        if (timer.Kind == "countdown")
            Row("Length", Small(() => Live.Format(T().Duration), s => { if (Length(s) is > 0 and var v) Edit(t => t.Duration = v); }, "5 is five minutes; 5:30 has seconds; 1:05:00 has hours"), Ui.Text("minutes : seconds", 12, Ui.Subtle));
        if (timer.Kind == "countdownToTime")
            Row("Time", Small(() => Say(T().Target.TimeOfDay), s => { if (Time(s) is { } v) Edit(t => t.Target = DateTime.Today + v); }, "Such as 10:30 AM"));
        if (timer.Kind == "toNextService") ServiceTimes();
        if (timer.Kind != "elapsed") Row("", Check("Keep counting past zero", () => T().AllowsOverrun, v => Edit(t => t.AllowsOverrun = v), "Shows how far over it has run, in red"));
        var show = Note("");
        syncs.Add(() => show.Text = $"To put it on a slide, an overlay or a message, write {{timer:{T().Name}}} there. If you rename it, change it there too.");
        panel.Children.Add(show);

        Head("Steps along the way");
        panel.Children.Add(Note(timer.Kind == "elapsed" ? "What happens by itself when it has counted this far. It has to be started." : "What happens by itself with this much time left. It has to be started."));
        for (int n = 0; n < timer.Cues.Count; n++)
        {
            int i = n;
            TimerCue C() => T().Cues.ElementAtOrDefault(i) ?? new();
            Row("At", Small(() => Live.Format(C().At), s => { if (Length(s) is { } v) Edit(t => t.Cues[i].At = v); }, "1 is one minute; 0:30 is thirty seconds"),
                Ui.Text(timer.Kind == "elapsed" ? "counted   " : "left   ", 12, Ui.Subtle), Ui.Button("Remove", () => { Flush(); Edit(t => t.Cues.RemoveAt(i)); }, "Removes this time and its steps"));
            var steps = new StepList(() => C().Actions, l => Edit(t => t.Cues[i].Actions = l), "Nothing yet. Add what should happen then.") { Margin = new(66, 0, 0, 12), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch };
            syncs.Add(steps.Refresh);
            panel.Children.Add(steps);
        }
        Row("", Ui.Button("Add a time", () => { Flush(); Edit(t => t.Cues.Add(new() { At = 60 })); }));

        Head("This timer");
        Row("", Ui.Button("Move up", () => Move(-1)), Ui.Button("Move down", () => Move(1)), Ui.Button("Duplicate", Copy), Ui.Button("Delete", Delete));
    }

    /// When the church meets, for every timer of this kind.
    void ServiceTimes()
    {
        Head("Service times");
        foreach (var at in Lib.Show.ServiceTimes)
        {
            var id = at.Id;
            ServiceTime S() => Lib.Show.ServiceTimes.FirstOrDefault(t => t.Id == id) ?? new();
            void Set(Action<ServiceTime> a) => Lib.EditShow(_ => a(S()));
            var day = Choice(CultureInfo.CurrentCulture.DateTimeFormat.DayNames, () => S().Weekday - 1, i => Set(t => t.Weekday = i + 1), "Day");
            day.Width = 130; day.Margin = new(0, 0, 4, 0);
            var time = Field(() => Say(new(S().Hour, S().Minute, 0)), s => { if (Time(s) is { } v) Set(t => (t.Hour, t.Minute) = (v.Hours, v.Minutes)); }, 0, "Such as 10:30 AM");
            time.Width = 96; time.VerticalContentAlignment = VerticalAlignment.Center;
            Row("", day, time, Ui.Button("Remove", () => { Flush(); Lib.EditShow(s => s.ServiceTimes.RemoveAll(t => t.Id == id)); }));
        }
        Row("", Ui.Button("Add a service time", () => { Flush(); Lib.EditShow(s => s.ServiceTimes.Add(new())); }));
        var next = Note("");
        syncs.Add(() => next.Text = ServiceTime.Next(DateTime.Now, Lib.Show.ServiceTimes) is { } n ? $"Next: {n:dddd} {n.ToShortTimeString()}. If you start it up to 20 minutes late, it still counts to that service. A timer already running keeps the time it started with until you reset it." : "Add when your church meets.");
        panel.Children.Add(next);
    }
}
