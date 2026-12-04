using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;

namespace CueScreens;

/// Copies of the library's slides and settings, never its media, in <library>/Backups as the Mac app keeps them.
/// One is made each day, and the newest are kept.
public static class Backups
{
    public record Entry(string Folder, DateTime Date, int Presentations, string Note);

    public const int Keep = 30;
    static readonly TimeSpan every = TimeSpan.FromHours(20);
    const string Stamp = "yyyy-MM-dd HH.mm.ss";
    static DispatcherTimer? timer;
    static Store Lib => Store.Shared;

    public static string Folder => Path.Combine(Lib.Root, "Backups");
    /// Why the last one could not be made.
    public static string? Error { get; private set; }

    static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException;

    public static void Start()
    {
        BackUpIfDue();
        timer = new() { Interval = TimeSpan.FromHours(1) };
        timer.Tick += (_, _) => BackUpIfDue();
        timer.Start();
    }

    public static void BackUpIfDue()
    {
        if (Lib.ReadOnly) return;
        // One dated later than now was made before the clock was put right, and says nothing about today.
        if (All().Select(e => DateTime.Now - e.Date).Any(age => age >= TimeSpan.Zero && age < every)) return;
        BackUp("daily");
    }

    /// Newest first.
    public static List<Entry> All()
    {
        if (!Directory.Exists(Folder)) return [];
        var found = new List<Entry>();
        try
        {
            foreach (var d in Directory.GetDirectories(Folder))
            {
                var name = Path.GetFileName(d);
                if (name.Length < Stamp.Length || !DateTime.TryParseExact(name[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
                string slides = Path.Combine(d, "Presentations"), note = Path.Combine(d, "note.txt");
                found.Add(new(d, date, Directory.Exists(slides) ? Directory.GetFiles(slides, "*.json").Length : 0, File.Exists(note) ? File.ReadAllText(note) : ""));
            }
        }
        catch (Exception e) when (IsFileError(e)) { Live.Shared.Log($"Backups: {e.Message}"); }
        return [.. found.OrderByDescending(e => e.Date).ThenByDescending(e => e.Folder, StringComparer.Ordinal)];
    }

    /// The new backup's folder, or null when it could not be made (see Error).
    public static string? BackUp(string note)
    {
        if (Error != null) Lib.Problems.Remove(Error);
        Error = null;
        // Copied under another name first, so a copy that was cut short is never taken for a backup.
        var part = Path.Combine(Folder, "Unfinished");
        try
        {
            if (Lib.ReadOnly && !Lib.Damaged) throw new IOException("this library is open without saving");
            Lib.SaveNow();
            if (Lib.Unsaved) throw new IOException("the latest changes could not be saved");
            if (Directory.Exists(part)) Directory.Delete(part, true);
            Directory.CreateDirectory(Path.Combine(part, "Presentations"));
            File.Copy(Path.Combine(Lib.Root, "show.json"), Path.Combine(part, "show.json"));
            foreach (var f in Directory.GetFiles(Path.Combine(Lib.Root, "Presentations"), "*.json"))
                File.Copy(f, Path.Combine(part, "Presentations", Path.GetFileName(f)));
            File.WriteAllText(Path.Combine(part, "note.txt"), note);
            string dest = Path.Combine(Folder, DateTime.Now.ToString(Stamp, CultureInfo.InvariantCulture)), name = dest;
            for (int n = 2; Directory.Exists(dest); n++) dest = $"{name} ({n})";
            Directory.Move(part, dest);
            Prune();
            return dest;
        }
        catch (Exception e) when (IsFileError(e))
        {
            Error = $"The backup could not be made: {e.Message}";
            Lib.Problems.Add(Error);
            Live.Shared.Log(Error);
            Live.Shared.Raise();
            try { if (Directory.Exists(part)) Directory.Delete(part, true); } catch (Exception x) when (IsFileError(x)) { }
            return null;
        }
    }

    /// Older ones go to the Recycle Bin. Windows can put up a message about that, so not while a slide is on screen,
    /// and not from a damaged library, which needs them.
    static void Prune()
    {
        if (Live.Shared.Slide != null || Lib.Damaged) return;
        foreach (var e in All().Skip(Keep))
            try { FileSystem.DeleteDirectory(e.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); }
            catch (Exception x) when (IsFileError(x) || x is OperationCanceledException) { Live.Shared.Log($"Backups: {x.Message}"); }
    }

    /// Puts a backup in place of the library, after making a backup of now. Returns what to tell the operator.
    public static string Restore(Entry e)
    {
        bool damaged = Lib.Damaged;
        Store.Copy copy;
        try { copy = Lib.ReadCopy(e.Folder); }
        catch (Exception x) when (IsFileError(x) || x is System.Text.Json.JsonException or FormatException or InvalidOperationException) { return $"Nothing was changed. That backup can't be read: {x.Message}"; }
        if (BackUp($"before restoring {Path.GetFileName(e.Folder)}") == null) return $"Nothing was changed, because a backup of now comes first. {Error}";
        Lib.PutInPlace(copy);
        Live.Shared.Log($"Library: restored the backup from {Path.GetFileName(e.Folder)}");
        return (damaged ? "Restored. Choose each screen's display again under Screens." : "Restored. Ctrl+Z in the main window takes it back.")
            + (copy.Unreadable.Count > 0 ? $" These could not be read in the backup and stay as they are: {string.Join(", ", copy.Unreadable)}." : "");
    }
}
