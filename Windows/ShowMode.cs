using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CueScreens;

/// What Show mode does with each part of the main window: "open", "locked" or "hidden". Next, Previous and Clear all
/// always work, and so do macros, slides and the remote: this is against a wrong click, not a wrong person.
public static class ShowMode
{
    /// `Standard` is the Mac app's, which a library only notes differences from.
    public record Part(string Key, string Group, string Title, string Standard, string[] States, string Detail = "");

    static readonly string[] place = ["open", "hidden"], action = ["open", "locked"], either = ["open", "locked", "hidden"];
    public static readonly Part[] Parts = [
        new("serviceTab", "Left", "Service list", "open", place),
        new("switchPlaylist", "Left", "Changing to another service", "open", either),
        new("editPlaylist", "Left", "Adding to the service", "open", action),
        new("libraryTab", "Left", "Library", "open", place),
        new("editLibrary", "Left", "Adding, renaming and deleting songs", "open", action),
        new("lookMenu", "Top", "Look menu", "hidden", either),
        new("layerClears", "Top", "Clearing one layer", "open", either, "Clear all always works"),
        new("screensButton", "Top", "Screens, Themes and Remote", "hidden", place),
        new("outputsSwitch", "Top", "Outputs switch", "hidden", either, "Also Ctrl+1"),
        new("monitors", "Middle", "Program and Next pictures", "open", place),
        new("fireSlides", "Middle", "Clicking a slide to show it", "open", action, "Next and Previous always work"),
        new("bottomDock", "Middle", "Service strip, media and music", "hidden", place),
        new("macros", "Right", "Macros", "hidden", either),
        new("timers", "Right", "Timers", "hidden", either),
        new("messages", "Right", "Messages", "open", either),
        new("overlays", "Right", "Overlays", "hidden", either),
        new("stage", "Right", "Stage message", "open", either)];

    public static string State(string key)
    {
        var p = Parts.First(x => x.Key == key);
        var s = Store.Shared.Show.ShowProfile?.States.GetValueOrDefault(key);
        return p.States.Contains(s) ? s! : p.Standard;
    }

    public static void Set(ShowProfile profile, Part p, string state) { if (state == p.Standard) profile.States.Remove(p.Key); else profile.States[p.Key] = state; }

    public static ShowProfile Everything()
    {
        var all = new ShowProfile();
        foreach (var p in Parts) Set(all, p, "open");
        return all;
    }
}

/// Sets up Show mode, with the main window beside it showing the result.
public class ShowModeWindow : Window
{
    static Store Lib => Store.Shared;
    readonly List<Action> syncs = [];

    public ShowModeWindow()
    {
        Title = "Customize Show mode"; Width = 520; Height = 700; MinWidth = 460; MinHeight = 400; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Ui.Surface; Foreground = Ui.Ink; FontFamily = Ui.Font; FontSize = 13;
        var page = new StackPanel { Margin = new(18) };
        page.Children.Add(new TextBlock { Text = "Choose what the operator sees in Show mode. The main window changes as you go; drag this one aside to see it. Next, Previous and Clear all always work.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Muted, Margin = new(0, 0, 0, 12) });
        page.Children.Add(Ui.Row(Ui.Button("Show everything", () => Use(ShowMode.Everything())),
            Ui.Button("Slides only", () => Use(new()), "The service, the slides, messages and the stage message")));
        foreach (var group in ShowMode.Parts.GroupBy(p => p.Group))
        {
            var head = Ui.Caps(group.Key);
            head.Margin = new(0, 18, 0, 4);
            page.Children.Add(head);
            foreach (var p in group) page.Children.Add(Row(p));
        }
        Content = Ui.Scroll(page);
        Lib.Changed += Sync;
        Closed += (_, _) => Lib.Changed -= Sync;
        PreviewKeyDown += (_, e) =>
        {
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
            if (e.Key == Key.F1) Live.Shared.Perform("clearAll");
            else if (e.Key == Key.Escape) Close();
            else if (ctrl && e.Key == Key.Z) Lib.Undo();
            else if (ctrl && e.Key == Key.Y) Lib.Redo();
            else return;
            e.Handled = true;
        };
        Sync();
    }

    /// Parts only the Mac app has stay as they were.
    static void Use(ShowProfile to) => Lib.EditShow(s =>
    {
        foreach (var (k, v) in s.ShowProfile!.States) if (ShowMode.Parts.All(p => p.Key != k)) to.States[k] = v;
        s.ShowProfile = to;
    });

    DockPanel Row(ShowMode.Part p)
    {
        var buttons = Ui.Row();
        foreach (var state in new[] { "open", "locked", "hidden" })
        {
            var b = Ui.Button(state switch { "open" => "Show", "locked" => "Lock", _ => "Hide" }, () => Lib.EditShow(s => ShowMode.Set(s.ShowProfile!, p, state)));
            b.Width = 56;
            if (!p.States.Contains(state)) b.Visibility = Visibility.Hidden;
            syncs.Add(() =>
            {
                bool on = ShowMode.State(p.Key) == state;
                b.Background = on ? Ui.Accent : Ui.Raised; b.Foreground = on ? Ui.OnAction : Ui.Ink;
            });
            buttons.Children.Add(b);
        }
        var row = new DockPanel { Margin = new(0, 3, 0, 3) };
        row.Children.Add(Ui.Dock(buttons, Dock.Right));
        var title = Ui.Text(p.Title);
        row.Children.Add(p.Detail == "" ? title : Ui.Column(title, Ui.Text(p.Detail, 11, Ui.Subtle)));
        return row;
    }

    void Sync() { foreach (var s in syncs) s(); }
}
