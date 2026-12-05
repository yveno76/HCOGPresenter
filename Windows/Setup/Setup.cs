// The installer, and on the installed PC the uninstaller. It is built with the compiler that comes with Windows (C# 5), for
// the .NET Framework every Windows 10 and 11 has, so it runs where nothing else is installed. The app is a zip at its end.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("HCOG Presenter Setup")]
[assembly: AssemblyProduct("HCOG Presenter")]

static class Setup
{
    const string Name = "HCOG Presenter", Exe = "HCOGPresenter.exe", Remover = "Uninstall.exe";

    /// Set with /root, so a test touches nothing of the user's.
    static string root;
    static string App { get { return root != null ? Path.Combine(root, "App") : Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", Name); } }
    static string Key { get { return @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name + (root != null ? " Test" : ""); } }
    static string[] Shortcuts
    {
        get
        {
            return (root != null ? new[] { Path.Combine(root, "Desktop"), Path.Combine(root, "Start") }
                : new[] { Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.Programs) })
                .Select(d => Path.Combine(d, Name + ".lnk")).ToArray();
        }
    }
    static string Folder(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }
    static string Me { get { return Assembly.GetExecutingAssembly().Location; } }

    [STAThread]
    static int Main(string[] args)
    {
        int at = Array.IndexOf(args, "/root");
        if (at >= 0) root = Path.GetFullPath(args[at + 1]);
        bool quiet = args.Contains("/quiet");
        Application.EnableVisualStyles();
        try
        {
            if (args.Contains("/remove")) { Remove(quiet, args); return 0; }
            int up = Array.IndexOf(args, "/update");
            if (up >= 0) return Update(up + 1 < args.Length ? args[up + 1] : "");
            if (quiet) { Install(delegate { }); return 0; }
            Application.Run(Window());
            return 0;
        }
        catch (Exception e)
        {
            if (quiet) Console.Error.WriteLine(e); else MessageBox.Show(Why(e), Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static string Why(Exception e)
    {
        return e is InvalidDataException ? "This setup file is damaged or wasn't copied completely. Copy it again." : e.Message;
    }

    // Installing

    static void Install(Action<int> progress)
    {
        if (!Environment.Is64BitOperatingSystem || Environment.OSVersion.Version.Major < 10) throw new NotSupportedException(Name + " needs 64-bit Windows 10 or 11.");
        CheckClosed();
        string fresh = App + ".new", old = App + ".old";
        // Never takes the place of a folder that isn't this app.
        if (Directory.Exists(App) && Directory.EnumerateFileSystemEntries(App).Any() && !File.Exists(Path.Combine(App, Exe)))
            throw new IOException("There is already something else in " + App);
        Delete(fresh);
        Delete(old);
        long size = 0;
        try
        {
            using (var file = File.OpenRead(Me))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                size = zip.Entries.Sum(e => e.Length);
                long free = new DriveInfo(Path.GetPathRoot(App)).AvailableFreeSpace, done = 0;
                if (free < size + (20 << 20)) throw new IOException(string.Format("There isn't enough space on this PC. It needs {0} MB, and {1} MB is free.", (size >> 20) + 20, free >> 20));
                foreach (var e in zip.Entries)
                {
                    string to = Path.Combine(fresh, e.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    e.ExtractToFile(to);
                    done += e.Length;
                    progress((int)(done * 100 / size));
                }
            }
            // The version already here stays until the new one is complete.
            bool had = Directory.Exists(App);
            if (had) Directory.Move(App, old);
            try { Directory.Move(fresh, App); }
            catch { if (had) Directory.Move(old, App); throw; }
        }
        catch { try { Delete(fresh); } catch (Exception e) { if (!IsFile(e)) throw; } throw; }
        try { Delete(old); } catch (Exception e) { if (!IsFile(e)) throw; }                // it goes next time

        foreach (var s in Shortcuts) Shortcut(s);
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            string remove = "\"" + Path.Combine(App, Remover) + "\" /remove" + (root != null ? " /root \"" + root + "\"" : "");
            k.SetValue("DisplayName", Name);
            k.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(Path.Combine(App, Exe)).FileVersion ?? "");
            k.SetValue("DisplayIcon", Path.Combine(App, Exe));
            k.SetValue("InstallLocation", App);
            k.SetValue("UninstallString", remove);
            k.SetValue("QuietUninstallString", remove + " /quiet");
            k.SetValue("EstimatedSize", (int)(size >> 10), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    static bool IsFile(Exception e) { return e is IOException || e is UnauthorizedAccessException; }
    static void Delete(string folder) { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    static void CheckClosed()
    {
        string exe = Path.Combine(App, Exe);
        if (!File.Exists(exe)) return;
        try { using (File.Open(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
        catch (Exception e) { if (!IsFile(e)) throw; throw new IOException(Name + " is open. Close it, then try again."); }
    }

    /// The app works without one, so a folder that can't be written to doesn't stop the rest.
    static void Shortcut(string at)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(at));
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic s = shell.CreateShortcut(at);
            s.TargetPath = Path.Combine(App, Exe);
            s.WorkingDirectory = App;
            s.Save();
        }
        catch (Exception e) { if (!IsFile(e) && !(e is COMException)) throw; }
    }

    // Updating, started by the app: it has downloaded this installer and is closing.

    static int Update(string pid)
    {
        int id;
        if (int.TryParse(pid, out id))
            try { using (var p = Process.GetProcessById(id)) p.WaitForExit(120000); }
            catch (ArgumentException) { }                                                      // already closed
        string wrong = null;
        var f = new Form
        {
            Text = Name, AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(380, 90), Font = new Font("Segoe UI", 10),
            FormBorderStyle = FormBorderStyle.FixedDialog, ControlBox = false, StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White,
        };
        var bar = new ProgressBar { Location = new Point(20, 50), Size = new Size(340, 14) };
        f.Controls.AddRange(new Control[] { new Label { Text = "Updating " + Name + "…", Location = new Point(18, 16), AutoSize = true }, bar });
        f.Shown += delegate
        {
            var work = new Thread(() =>
            {
                // The app has just closed: Windows may hold its files a moment longer.
                for (int i = 0; ; i++)
                {
                    try { Install(p => f.BeginInvoke((Action)(() => bar.Value = p))); break; }
                    catch (Exception e)
                    {
                        if (IsFile(e) && i < 20) { Thread.Sleep(500); continue; }
                        wrong = Why(e);
                        break;
                    }
                }
                f.BeginInvoke((Action)f.Close);
            });
            work.SetApartmentState(ApartmentState.STA);
            work.Start();
        };
        Application.Run(f);
        if (wrong != null) MessageBox.Show("The update didn't finish: " + wrong + "\n\nThe version you had is still there.", Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        string exe = Path.Combine(App, Exe);
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = App, UseShellExecute = false });
        return wrong == null ? 0 : 1;
    }

    // Removing

    static void Remove(bool quiet, string[] args)
    {
        // A program can't delete itself, so a copy in the temporary folder does it.
        if (Me.StartsWith(App + "\\", StringComparison.OrdinalIgnoreCase))
        {
            if (!quiet && MessageBox.Show("Remove " + Name + " from this PC?\n\nYour songs and services stay in Documents.", Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            CheckClosed();
            string copy = Path.Combine(Path.GetTempPath(), Name + " Uninstall.exe");
            File.Copy(Me, copy, true);
            Process.Start(new ProcessStartInfo(copy, string.Join(" ", args.Select(a => "\"" + a + "\""))) { WorkingDirectory = Path.GetTempPath(), UseShellExecute = false });
            return;
        }
        if (File.Exists(Path.Combine(App, Exe)))
            for (int i = 0; ; i++)
            {
                try { Delete(App); break; }
                catch (Exception e) { if (!IsFile(e) || i == 20) throw; Thread.Sleep(250); }     // the one that started this is still closing
            }
        foreach (var s in Shortcuts) File.Delete(s);
        Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        if (!quiet) MessageBox.Show(Name + " was removed.", Name);
    }

    // The window

    static Form Window()
    {
        bool update = File.Exists(Path.Combine(App, Exe)), busy = false, done = false;
        var f = new Form
        {
            Text = Name + " Setup", AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(440, 190), Font = new Font("Segoe UI", 10),
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White,
        };
        var title = new Label { Text = Name, Font = new Font("Segoe UI Semibold", 16), Location = new Point(20, 16), AutoSize = true };
        var text = new Label
        {
            Text = update ? "This updates the copy on this PC. Your songs and services stay as they are." : "Church slides, screens and services. Nothing else needs to be installed.",
            Location = new Point(22, 56), Size = new Size(396, 46),
        };
        var bar = new ProgressBar { Location = new Point(22, 108), Size = new Size(396, 14), Visible = false };
        var go = new Button { Text = update ? "Update" : "Install", Location = new Point(212, 140), Size = new Size(100, 32) };
        var close = new Button { Text = "Cancel", Location = new Point(318, 140), Size = new Size(100, 32) };
        f.Controls.AddRange(new Control[] { title, text, bar, go, close });
        f.AcceptButton = go; f.CancelButton = close;
        close.Click += delegate { f.Close(); };
        f.FormClosing += (o, e) => e.Cancel = busy;
        go.Click += delegate
        {
            if (done)
            {
                Process.Start(new ProcessStartInfo(Path.Combine(App, Exe)) { WorkingDirectory = App, UseShellExecute = false });
                f.Close();
                return;
            }
            busy = bar.Visible = true;
            go.Enabled = close.Enabled = false;
            text.Text = "Installing…";
            // Shortcuts are made through a part of Windows that wants this kind of thread.
            var work = new Thread(() =>
            {
                string wrong = null;
                try { Install(p => f.BeginInvoke((Action)(() => bar.Value = p))); }
                catch (Exception e) { wrong = Why(e); }
                f.BeginInvoke((Action)(() =>
                {
                    busy = bar.Visible = false;
                    done = wrong == null;
                    go.Enabled = close.Enabled = true;
                    text.Text = wrong ?? "Installed. There is a shortcut on the Desktop and in the Start menu.";
                    go.Text = done ? "Open it" : "Try again";
                    close.Text = "Close";
                }));
            });
            work.SetApartmentState(ApartmentState.STA);
            work.Start();
        };
        return f;
    }
}
