// Drive Bosher: window, drive cards and jobs
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// Raw access to \\.\PhysicalDriveN
static class Raw {
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr buf, int len, out int done, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, IntPtr buf, int len, out int done, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool FlushFileBuffers(SafeFileHandle h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr i, int il, out long o, int ol, out int ret, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr a, UIntPtr size, uint type);
    const int Chunk = 4 << 20;

    public static void Pass(int disk, long expected, bool write, Func<bool> stop, Action<long, long> progress) {
        // NO_BUFFERING so the verify pass reads the platters, not the Windows cache
        using (var h = CreateFile(@"\\.\PhysicalDrive" + disk, write ? 0xC0000000u : 0x80000000u, 3, IntPtr.Zero, 3, 0xA0000000u, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            long length; int ret;
            if (!DeviceIoControl(h, 0x7405C, IntPtr.Zero, 0, out length, 8, out ret, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (Math.Abs(length - expected) > (64L << 20)) throw new Exception("Disk size does not match the selected drive.");
            var buf = VirtualAlloc(IntPtr.Zero, (UIntPtr)Chunk, 0x3000, 0x04); // page aligned and zero filled
            if (buf == IntPtr.Zero) throw new Exception("Out of memory.");
            try {
                var copy = new byte[Chunk];
                for (long pos = 0; pos < length; ) {
                    if (stop()) throw new OperationCanceledException();
                    int want = (int)Math.Min(Chunk, length - pos), done;
                    bool ok = write ? WriteFile(h, buf, want, out done, IntPtr.Zero) : ReadFile(h, buf, want, out done, IntPtr.Zero);
                    if (!ok || done != want) throw new Exception((write ? "Write" : "Read") + " error at byte " + pos + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                    if (!write) {
                        Marshal.Copy(buf, copy, 0, want);
                        for (int i = 0; i < want; i += 8) if (BitConverter.ToInt64(copy, i) != 0) throw new Exception("Data still present near byte " + (pos + i));
                    }
                    pos += want; progress(pos, length);
                }
                if (write && !FlushFileBuffers(h)) throw new Exception("The drive did not confirm the final write.");
            } finally { VirtualFree(buf, UIntPtr.Zero, 0x8000); }
        }
    }
}

class DriveChanged : Exception {
    public DriveChanged() : base("A different drive is now in this slot. Its old results were cleared - check the card and start again.") { }
}

class DriveCard : Panel {
    public Disk Disk; public Record Rec; public readonly MainForm App;
    public volatile bool Busy, Stop; string stage = "", note = ""; int pct;
    Btn quick, full, erase, stop, listing, report;
    readonly FlowLayoutPanel row1, row2;

    public DriveCard(MainForm app, Disk d, Record r) {
        App = app; Disk = d; Rec = r; Size = new Size(564, 262); DoubleBuffered = true; Margin = new Padding(0, 0, 16, 16);
        row1 = new FlowLayoutPanel { Location = new Point(18, 170), Size = new Size(536, 36), WrapContents = false };
        row2 = new FlowLayoutPanel { Location = new Point(18, 210), Size = new Size(536, 36), WrapContents = false };
        quick = new Btn("Quick SMART test", Kind.Secondary, delegate { App.SelfTest(this, false); });
        full = new Btn("Full SMART test", Kind.Secondary, delegate { App.SelfTest(this, true); });
        erase = new Btn("Full erase", Kind.Danger, delegate { App.Erase(this); });
        stop = new Btn("Stop", Kind.Secondary, delegate { if (Msg.Ask(App, "A stopped erase counts as failed.", "Stop this job?")) Stop = true; });
        listing = new Btn("Write listing", Kind.Secondary, delegate { App.Listing(this); });
        report = new Btn("PDF report", Kind.Secondary, delegate { App.Export(this); });
        row1.Controls.AddRange(new Control[] { quick, full, erase, stop });
        row2.Controls.AddRange(new Control[] { listing, report, new Btn("View log", Kind.Secondary, delegate { App.OpenLog(this); }), new Btn("Health", Kind.Secondary, delegate { App.ShowHealth(this); }) });
        Controls.Add(row1); Controls.Add(row2);
        Restyle(); Idle();
    }

    public void Restyle() {
        BackColor = Theme.Bg; row1.BackColor = row2.BackColor = Theme.Surface;
        Invalidate(true);
    }
    public void Set(string newStage, string newNote, int percent) {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke((Action)delegate { Set(newStage, newNote, percent); }); return; }
        stage = newStage; note = newNote; pct = Math.Max(0, Math.Min(100, percent)); Buttons(); Invalidate();
    }
    public void Idle() {
        if (InvokeRequired) { BeginInvoke((Action)Idle); return; }
        bool failed = Rec.TestResult == "Failed" || Rec.EraseResult == "Failed" || Rec.Healthy == false;
        stage = failed ? "FAILED" : Rec.Tested && Rec.Erased ? "PASSED" : "READY";
        note = "SMART test: " + (Rec.TestType + " " + Rec.TestResult).Trim() + "     Erase: " + Rec.EraseResult;
        pct = stage == "PASSED" ? 100 : 0; Buttons(); Invalidate();
    }
    void Buttons() {
        quick.Enabled = full.Enabled = erase.Enabled = report.Enabled = !Busy; stop.Enabled = Busy;
        listing.Enabled = !Busy && Rec.Tested;
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e); var g = e.Graphics;
        Color c = stage == "PASSED" ? Theme.Green : stage == "FAILED" ? Theme.Red : stage == "READY" ? Theme.Dim : stage.Contains("SMART") ? Theme.Purple : Theme.Accent;
        Theme.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 14, Theme.Surface, Theme.Line);
        using (var h = Theme.Font(17, true)) using (var s = Theme.Font(12)) using (var n = Theme.Font(21, true)) using (var tag = Theme.Font(10.5f, true)) {
            TextRenderer.DrawText(g, (Text_.Name(Rec) == "" ? Disk.Model : Text_.Name(Rec)) + " " + Disk.Tb + "TB", h, new Point(17, 14), Theme.Fg);
            TextRenderer.DrawText(g, "Disk " + Disk.Number + "   " + Text_.Mask(Rec.Serial) + "   " + Disk.Letters, s, new Point(18, 40), Theme.Dim);
            var w = TextRenderer.MeasureText(stage, tag).Width + 18;
            var pill = new Rectangle(Width - 18 - w, 17, w, 24);
            Theme.Box(g, pill, 12, Theme.Tint(c, Theme.Surface, 0.16));
            TextRenderer.DrawText(g, stage, tag, pill, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            int level = Text_.TempLevel(Rec.Temp);
            string[] k = { "Power-on hours", level == 2 ? "Temperature: HOT" : level == 1 ? "Temperature: WARM" : "Temperature", "Reallocated", "Pending" };
            string[] v = { Text_.V(Rec.Hours), Rec.Temp == null ? "-" : Rec.Temp + " °C", Text_.V(Rec.Reallocated), Text_.V(Rec.Pending) };
            for (int i = 0; i < 4; i++) {
                Color val = i == 1 && level > 0 ? (level == 2 ? Theme.Red : Theme.Amber) : i > 1 && v[i] != "0" && v[i] != "-" ? Theme.Amber : Theme.Fg;
                var tile = new RectangleF(18 + i * 134, 68, 128, 56);
                Theme.Box(g, tile, 9, i == 1 && level > 0 ? Theme.Tint(val, Theme.Surface, 0.13) : Theme.Raised);
                TextRenderer.DrawText(g, k[i], s, new Point((int)tile.X + 8, 74), i == 1 && level > 0 ? val : Theme.Dim);
                TextRenderer.DrawText(g, v[i], n, new Point((int)tile.X + 7, 92), val);
            }
            Theme.Box(g, new RectangleF(18, 137, 532, 8), 4, Theme.Raised);
            if (pct > 0) Theme.Box(g, new RectangleF(18, 137, Math.Max(8, 532 * pct / 100), 8), 4, stage == "READY" ? Theme.Dim : c);
            TextRenderer.DrawText(g, note, s, new Point(17, 152), Theme.Dim);
        }
    }
}

partial class MainForm : Form {
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(IntPtr h, string reason);
    [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct FlashInfo { public uint Size; public IntPtr Window; public uint Flags, Count, Timeout; }
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);
    readonly FlowLayoutPanel cards = new FlowLayoutPanel();
    readonly TextBox log = new TextBox();
    readonly Label sub = new Label();
    Btn install; Panel head, strip, logBox; FlowLayoutPanel top; Label name;
    readonly string root; readonly bool demo; readonly object gate = new object();
    int running;

    public MainForm(bool demoMode) {
        demo = demoMode;
        Text = "Drive Bosher" + (demo ? " (demo data)" : ""); ClientSize = new Size(1200, 800); MinimumSize = new Size(1000, 600);
        Font = Theme.Font(12); StartPosition = FormStartPosition.CenterScreen;
        root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DriveBosher");
        foreach (var d in new[] { "Logs", "Results", "Exports" }) Directory.CreateDirectory(Path.Combine(root, d));
        var themeFile = Path.Combine(root, "theme.txt");
        if (!demo) Theme.Load(themeFile);

        head = new Panel { Dock = DockStyle.Top, Height = 76 };
        head.Paint += delegate(object s, PaintEventArgs e) {
            var g = e.Graphics;
            Theme.Box(g, new RectangleF(20, 18, 42, 42), 12, Theme.Accent);
            using (var pen = new Pen(Color.White, 2.2f)) { g.DrawEllipse(pen, 30, 28, 22, 22); g.DrawEllipse(pen, 38, 36, 6, 6); }
        };
        name = new Label { Text = "Drive Bosher", Font = Theme.Font(22, true), AutoSize = true, Location = new Point(73, 14), BackColor = Color.Transparent };
        sub.AutoSize = true; sub.Location = new Point(76, 47); sub.BackColor = Color.Transparent; head.Controls.Add(name); head.Controls.Add(sub);
        top = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 640, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 21, 12, 0), WrapContents = false };
        top.Controls.Add(new Btn("Export all (PDF)", Kind.Primary, delegate { ExportAll(); }));
        top.Controls.Add(new Btn("Refresh drives", Kind.Secondary, delegate { Reload(); }));
        install = new Btn("Install Smart Monitoring Tools", Kind.Warning, delegate { InstallSmartctl(); });
        install.Visible = demo || Smartctl() == null; top.Controls.Add(install);
        var mode = new Check("Dark mode", true) { Checked = Theme.Dark, Margin = new Padding(0, 4, 18, 0) };
        mode.CheckedChanged += delegate { Theme.Dark = mode.Checked; if (!demo) Theme.Save(themeFile); Restyle(); };
        top.Controls.Add(mode);
        head.Controls.Add(top);

        cards.Dock = DockStyle.Fill; cards.AutoScroll = true; cards.Padding = new Padding(20, 16, 0, 0);
        log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.Dock = DockStyle.Fill; log.Font = new Font("Consolas", 12f, GraphicsUnit.Pixel); log.BorderStyle = BorderStyle.None;
        logBox = new Panel { Dock = DockStyle.Bottom, Height = 100, Padding = new Padding(20, 30, 8, 8) };
        logBox.Paint += delegate(object s, PaintEventArgs e) {
            using (var pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, 0, 0, logBox.Width, 0);
            using (var f = Theme.Font(12, true)) TextRenderer.DrawText(e.Graphics, "Activity", f, new Point(18, 8), Theme.Dim);
        };
        logBox.Controls.Add(log);
        strip = new Panel { Dock = DockStyle.Top, Height = 32 };
        strip.Paint += delegate(object s, PaintEventArgs e) {
            using (var f = Theme.Font(12.5f, true)) TextRenderer.DrawText(e.Graphics, "Full erase permanently destroys all data. Check the drive on the card before you confirm.", f, strip.ClientRectangle, Theme.Red, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        strip.Resize += delegate { strip.Invalidate(); };
        Controls.Add(cards); Controls.Add(logBox); Controls.Add(strip); Controls.Add(head);
        Restyle();
        cards.HandleCreated += delegate { Theme.ScrollBars(cards); }; log.HandleCreated += delegate { Theme.ScrollBars(log); };
        HandleCreated += delegate { Theme.TitleBar(this); };
        FormClosing += delegate(object s, FormClosingEventArgs e) {
            if (running == 0) return;
            e.Cancel = true;
            if (e.CloseReason != CloseReason.WindowsShutDown) Msg.Info(this, "A job is still running. Stop it or wait for it to finish.", "Still working");
        };
        Shown += delegate { if (Welcome()) Reload(); else Close(); };
    }

    void Restyle() {
        BackColor = Theme.Bg; ForeColor = Theme.Fg;
        head.BackColor = cards.BackColor = Theme.Bg; top.BackColor = Theme.Bg;
        name.ForeColor = Theme.Fg; sub.ForeColor = Theme.Dim;
        strip.BackColor = Theme.Tint(Theme.Red, Theme.Bg, 0.11);
        logBox.BackColor = log.BackColor = Theme.Surface; log.ForeColor = Theme.Dim;
        foreach (var c in cards.Controls.OfType<DriveCard>()) c.Restyle();
        if (IsHandleCreated) { Theme.TitleBar(this); Theme.ScrollBars(cards); Theme.ScrollBars(log); }
        Invalidate(true);
    }

    // Ask Windows not to restart or shut down while a drive is being worked on
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x11 && running > 0) { m.Result = IntPtr.Zero; return; } // WM_QUERYENDSESSION
        base.WndProc(ref m);
    }
    void Guard(bool on) {
        SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); // no sleep while working
        try { if (on) ShutdownBlockReasonCreate(Handle, "Drive Bosher is working on a drive. Restarting now would interrupt it."); else ShutdownBlockReasonDestroy(Handle); }
        catch (Exception) { } // the WM_QUERYENDSESSION refusal still applies
    }
    // Sound and a flashing taskbar button when a job ends
    void Alert(bool problem) {
        try {
            (problem ? System.Media.SystemSounds.Exclamation : System.Media.SystemSounds.Asterisk).Play();
            var info = new FlashInfo { Size = (uint)Marshal.SizeOf(typeof(FlashInfo)), Window = Handle, Flags = 3 | 12, Count = uint.MaxValue }; // until brought to the front
            FlashWindowEx(ref info);
        } catch (Exception) { }
    }

    static string Safe(string s) { return new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray()); }
    static string KeyOf(Disk d) { return Safe(d.Model + "_" + d.Serial); }
    string LogPath(DriveCard c) { return Path.Combine(root, "Logs", c.Rec.Key + ".log"); }

    void Log(DriveCard c, string line) {
        foreach (var serial in new[] { c.Disk.Serial, c.Rec.Serial }) if (serial.Length > 3) line = line.Replace(serial, Text_.Mask(serial));
        line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  Disk " + c.Disk.Number + "  " + line;
        lock (gate) try { File.AppendAllText(LogPath(c), line + Environment.NewLine); } catch { }
        if (IsHandleCreated) BeginInvoke((Action)delegate { log.AppendText(line + Environment.NewLine); });
    }
    void Save(Record r) { File.WriteAllText(Path.Combine(root, "Results", r.Key + ".json"), new JavaScriptSerializer().Serialize(r)); }
    Record LoadRecord(Disk d) {
        var p = Path.Combine(root, "Results", KeyOf(d) + ".json");
        try {
            if (File.Exists(p)) {
                var r = new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(p));
                if (r.Size != d.Size) throw new Exception("Saved results belong to a different drive.");
                r.Key = KeyOf(d); r.Tb = d.Tb;
                if (r.Erased && d.Partitions > 0) { r.EraseResult = "Not run"; r.EraseDate = r.EraseTime = ""; } // used again since
                return r;
            }
        } catch { }
        return new Record { Key = KeyOf(d), Model = d.Model, Serial = d.Serial, Tb = d.Tb, Size = d.Size };
    }

    static List<Disk> Query() {
        var disks = new List<Disk>();
        var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage"); scope.Connect();
        foreach (ManagementObject d in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_Disk")).Get()) {
            var x = new Disk { Number = Convert.ToInt32(d["Number"]), Model = ("" + d["FriendlyName"]).Trim(), Serial = ("" + d["SerialNumber"]).Trim(),
                Size = Convert.ToInt64(d["Size"]), Bus = Convert.ToInt32(d["BusType"]), Partitions = Convert.ToInt32(d["NumberOfPartitions"] ?? 0) };
            if (d["IsSystem"] == null || d["IsBoot"] == null || (bool)d["IsSystem"] || (bool)d["IsBoot"]) x.Why = "system/boot";
            if (x.Serial == "") x.Why = "no serial number";
            disks.Add(x);
        }
        string win = Environment.SystemDirectory.Substring(0, 1).ToUpper(), app = Application.StartupPath.Substring(0, 1).ToUpper();
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).Substring(0, 1).ToUpper();
        var page = new List<string>();
        foreach (ManagementObject p in new ManagementObjectSearcher("SELECT Name FROM Win32_PageFileUsage").Get()) page.Add(("" + p["Name"]).Substring(0, 1).ToUpper());
        foreach (ManagementObject p in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_Partition")).Get()) {
            char ch = Convert.ToChar(p["DriveLetter"] ?? '\0'); if (ch == '\0') continue;
            string l = ch.ToString().ToUpper(); var x = disks.Find(k => k.Number == Convert.ToInt32(p["DiskNumber"])); if (x == null) continue;
            x.Letters += l + ": ";
            if (l == win || l == app || l == docs || page.Contains(l)) x.Why = "in use by Windows or this app";
        }
        return disks.OrderBy(d => d.Number).ToList();
    }

    void Reload() {
        if (running > 0) { Msg.Info(this, "Wait for running jobs to finish before refreshing."); return; }
        foreach (Control c in cards.Controls.Cast<Control>().ToList()) c.Dispose();
        cards.Controls.Clear();
        if (demo) { Demo(); return; }
        install.Visible = Smartctl() == null;
        try {
            var all = Query(); var free = all.Where(d => d.Why == "").ToList();
            sub.Text = free.Count + " drive(s) available, " + (all.Count - free.Count) + " locked" + (Smartctl() == null ? "  -  smartctl not found, SMART is unavailable" : "");
            foreach (var d in free) {
                var card = new DriveCard(this, d, LoadRecord(d)); cards.Controls.Add(card);
                if (Smartctl() != null) Job(card, "READING", delegate { ReadSmart(card); }, false);
            }
        } catch (Exception ex) { sub.Text = "Could not list drives: " + ex.Message; }
    }

    // Runs winget in a visible window, so any licence or source prompts are yours to answer
    void InstallSmartctl() {
        if (demo) { Msg.Info(this, "Demo mode: nothing is installed."); return; }
        if (!Msg.Ask(this, "This uses Windows Package Manager (winget) and needs internet access.", "Install smartmontools?")) return;
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
        try {
            var p = Process.Start(new ProcessStartInfo(SystemExe("cmd.exe"), "/c \"\"" + winget + "\" install -e --id smartmontools.smartmontools --source winget\" & pause") { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
            install.Enabled = false;
            var t = new Thread(delegate() {
                p.WaitForExit();
                BeginInvoke((Action)delegate {
                    install.Enabled = true;
                    if (Smartctl() == null) Msg.Info(this, "smartmontools was not installed. You can download it from https://www.smartmontools.org");
                    else { install.Visible = false; if (running == 0) Reload(); }
                });
            });
            t.IsBackground = true; t.Start();
        } catch (Exception ex) { Msg.Info(this, "Could not start the install: " + ex.Message); }
    }

    void Demo() {
        sub.Text = "Demo data - nothing on this screen is a real drive";
        string[] models = { "ST10000NE0008-2PL103", "ST10000NE0008-2PL103", "WDC WD120EFGX-68", "WDC WD120EFGX-68" };
        for (int i = 0; i < 4; i++) {
            var d = new Disk { Number = i + 1, Model = models[i], Serial = "DEMO000" + (i + 1), Size = (i < 2 ? 10 : 12) * 1000000000000L };
            var r = new Record { Model = d.Model, Serial = d.Serial, Tb = d.Tb, Hours = i < 2 ? 171 : 4077, Temp = i == 0 ? 52 : 27 + i, Reallocated = 0, Pending = 0, Healthy = true };
            if (i == 2) { r.TestType = "Full"; r.TestResult = "Passed"; r.EraseResult = "Passed"; }
            var c = new DriveCard(this, d, r); cards.Controls.Add(c);
            if (i == 0) { c.Busy = true; c.Set("ERASING", "Writing zeros  62%   190 MB/s   about 5 h 40 m left", 62); }
            if (i == 1) { c.Busy = true; c.Set("FULL SMART TEST", "Full SMART test  40% done", 40); }
        }
    }

    // Every job runs on its own thread, one per card
    void Job(DriveCard c, string name, Action work, bool real) {
        if (demo) { Msg.Info(this, "Demo mode: no drives are touched."); return; }
        if (c.Busy) return;
        c.Busy = true; c.Stop = false; if (running++ == 0) Guard(true);
        c.Set(name, "Starting...", 0);
        var t = new Thread(delegate() {
            bool problem = false, stopped = false;
            try { if (real) Log(c, "=== " + name); work(); }
            catch (OperationCanceledException) { stopped = true; Log(c, name + " stopped by user"); }
            catch (Exception ex) { problem = true; Log(c, "ERROR: " + ex.Message); }
            BeginInvoke((Action)delegate {
                c.Busy = false; c.Idle(); if (--running == 0) Guard(false);
                if (real && !stopped) Alert(problem || c.Rec.TestResult == "Failed" || c.Rec.EraseResult == "Failed");
            });
        });
        t.IsBackground = true; t.Start();
    }

    static string Smartctl() {
        // Program Files only: an elevated app must not run a smartctl.exe dropped next to it
        var path = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"smartmontools\bin\smartctl.exe");
        return File.Exists(path) ? path : null;
    }
    static string SystemExe(string name) { return Path.Combine(Environment.SystemDirectory, name); }
    // Commands go in on standard input, so there is no script file for another program to alter
    static string DiskPart(params string[] commands) {
        var p = Process.Start(new ProcessStartInfo(SystemExe("diskpart.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true });
        foreach (var line in commands) p.StandardInput.WriteLine(line);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return output;
    }
    static int Run(string exe, string args, out string output, int timeout = Timeout.Infinite) {
        using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) {
            var reading = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { p.Kill(); throw new TimeoutException("smartctl did not answer."); }
            output = reading.Result; return p.ExitCode;
        }
    }
    // Tries the drive directly, then as a SATA disk behind a USB adapter
    static string SmartCall(int disk, string args, int timeout = Timeout.Infinite) {
        var exe = Smartctl(); if (exe == null) throw new Exception("smartctl not found. Click Install Smart Monitoring Tools.");
        string o;
        if ((Run(exe, args + " /dev/pd" + disk, out o, timeout) & 3) == 0) return o;
        if ((Run(exe, "-d sat " + args + " /dev/pd" + disk, out o, timeout) & 3) == 0) return o;
        throw new Exception("smartctl could not talk to this drive.");
    }
    Smart ReadSmart(DriveCard c) {
        var s = Smart.Parse(SmartCall(c.Disk.Number, "-x -j"));
        bool other = c.Rec.IsOtherDrive(s);
        if (other) c.Rec.ForgetResults();
        c.Rec.Apply(s); Save(c.Rec);
        if (other) throw new DriveChanged();
        return s;
    }
    void Recheck(Disk d) {
        var n = Query().Find(k => k.Number == d.Number);
        if (n == null || n.Why != "" || n.Serial != d.Serial || n.Model != d.Model || n.Size != d.Size) throw new Exception("This disk has changed or is locked. Click Refresh drives.");
    }

    public void SelfTest(DriveCard c, bool full) {
        string type = full ? "Full" : "Quick", stage = type.ToUpper() + " SMART TEST";
        Job(c, stage, delegate {
            Recheck(c.Disk); ReadSmart(c);
            c.Rec.TestType = type; c.Rec.TestResult = "Incomplete"; c.Rec.TestDate = DateTime.Now.ToString("d MMM yyyy HH:mm"); Save(c.Rec);
            SmartCall(c.Disk.Number, "-t " + (full ? "long" : "short") + " -j");
            bool seen = false; int polls = 0;
            while (true) {
                for (int i = 0; i < (full ? 60 : 10); i++) {
                    if (c.Stop) { SmartCall(c.Disk.Number, "-X -j"); throw new OperationCanceledException(); }
                    Thread.Sleep(1000);
                }
                var s = ReadSmart(c);
                if (s.TestStatus == null) throw new Exception("This drive or adapter does not report self-test status.");
                if ((s.TestStatus.Value >> 4) == 15) { seen = true; c.Set(stage, type + " SMART test  " + (100 - s.TestRemaining) + "% done", 100 - s.TestRemaining); continue; }
                if (!seen) { if (++polls < 3) continue; throw new Exception("The test was never seen running, so there is no result."); }
                int code = s.TestStatus.Value >> 4;
                // 1 = aborted by host, 2 = interrupted by reset: not a drive failure
                c.Rec.TestResult = code == 0 ? "Passed" : code == 1 || code == 2 ? "Incomplete" : "Failed";
                Save(c.Rec); Log(c, type + " SMART test: " + c.Rec.TestResult); return;
            }
        }, true);
    }

    // Never lets a failed reading interrupt the erase
    void CheckTemperature(DriveCard c) {
        if (Smartctl() == null) return;
        try {
            var t = Smart.Parse(SmartCall(c.Disk.Number, "-A -j", 15000)).Temp;
            if (t == null) return;
            int before = Text_.TempLevel(c.Rec.Temp), now = Text_.TempLevel(t);
            c.Rec.Temp = t;
            if (now > before) {
                Log(c, "Temperature " + t + " °C: " + (now == 2 ? "too hot. Improve airflow or stop the erase." : "running warm."));
                if (now == 2) BeginInvoke((Action)delegate { Alert(true); });
            }
        } catch (Exception) { }
    }

    public void Erase(DriveCard c) {
        if (!demo && !Confirm(c)) return;
        Job(c, "ERASING", delegate {
            Recheck(c.Disk);
            if (Smartctl() != null) try { ReadSmart(c); } catch (DriveChanged) { throw; } catch (Exception ex) { Log(c, ex.Message); }
            var start = DateTime.Now;
            c.Rec.EraseResult = "Failed"; c.Rec.EraseDate = start.ToString("d MMM yyyy HH:mm"); c.Rec.EraseTime = ""; Save(c.Rec);
            // Remove partitions first: Windows blocks raw writes inside mounted volumes
            Recheck(c.Disk);
            var o = DiskPart("select disk " + c.Disk.Number, "clean", "exit");
            Thread.Sleep(3000); Recheck(c.Disk);
            if (Query().Find(k => k.Number == c.Disk.Number).Partitions != 0) throw new Exception("Could not remove the partitions: " + o);
            foreach (bool write in new[] { true, false }) {
                var began = DateTime.Now; var shown = DateTime.MinValue; var checkedTemp = DateTime.MinValue;
                string what = write ? "Writing zeros" : "Reading back"; Log(c, what);
                Recheck(c.Disk); // disk numbers can move if something is unplugged
                Raw.Pass(c.Disk.Number, c.Disk.Size, write, () => c.Stop, (done, total) => {
                    if ((DateTime.Now - shown).TotalMilliseconds < 700 && done != total) return;
                    shown = DateTime.Now;
                    if ((shown - checkedTemp).TotalSeconds >= 60) { checkedTemp = shown; CheckTemperature(c); }
                    double secs = Math.Max(1, (shown - began).TotalSeconds), rate = done / secs; var left = TimeSpan.FromSeconds((total - done) / Math.Max(1, rate));
                    int p = (int)(done * 100 / total);
                    c.Set(write ? "ERASING" : "VERIFYING", what + "  " + p + "%   " + (rate / 1e6).ToString("0") + " MB/s   about " + (int)left.TotalHours + " h " + left.Minutes + " m left in this pass", p);
                });
            }
            c.Rec.EraseResult = "Passed"; c.Rec.EraseTime = (DateTime.Now - start).ToString(@"d\d\ hh\h\ mm\m"); Save(c.Rec);
            Log(c, "Erase passed: every addressable sector written with zeros and read back");
            if (Smartctl() != null) try { ReadSmart(c); } catch (Exception ex) { Log(c, ex.Message); }
        }, true);
    }

    // Sample readings for demo mode only
    static string DemoJson() {
        var rows = new[] { "1,Raw_Read_Error_Rate,75,64,44,34991089", "3,Spin_Up_Time,93,93,0,0", "4,Start_Stop_Count,100,100,20,7", "5,Reallocated_Sector_Ct,100,100,10,0",
            "7,Seek_Error_Rate,76,60,45,42551374", "9,Power_On_Hours,100,100,0,171", "10,Spin_Retry_Count,100,100,97,0", "12,Power_Cycle_Count,100,100,20,7",
            "187,Reported_Uncorrect,100,100,0,0", "194,Temperature_Celsius,18,47,0,18", "197,Current_Pending_Sector,100,100,0,0", "198,Offline_Uncorrectable,100,100,0,0" };
        var table = string.Join(",", rows.Select(x => x.Split(',')).Select(a => "{\"id\":" + a[0] + ",\"name\":\"" + a[1] + "\",\"value\":" + a[2] + ",\"worst\":" + a[3] + ",\"thresh\":" + a[4] + ",\"raw\":{\"value\":" + a[5] + "}}"));
        return "{\"firmware_version\":\"DEMO\",\"serial_number\":\"DEMO0001\",\"ata_version\":{\"string\":\"ACS-3\"},\"interface_speed\":{\"current\":{\"string\":\"6.0 Gb/s\"},\"max\":{\"string\":\"6.0 Gb/s\"}},\"rotation_rate\":7200,\"power_cycle_count\":7,\"power_on_time\":{\"hours\":171},\"temperature\":{\"current\":18},\"smart_support\":{\"available\":true},\"smart_status\":{\"passed\":true},\"ata_sct_capabilities\":{},\"ata_smart_attributes\":{\"table\":[" + table + "]}}";
    }

    public Form HealthWindow(DriveCard c) {
        var json = demo ? DemoJson() : SmartCall(c.Disk.Number, "-x -j");
        string bus = c.Disk.Bus == 7 ? "USB (Serial ATA)" : c.Disk.Bus == 11 || demo ? "Serial ATA" : c.Disk.Bus == 17 ? "NVMe" : "Bus type " + c.Disk.Bus;
        var name = (Text_.Name(c.Rec) == "" ? c.Disk.Model : Text_.Name(c.Rec)) + " " + c.Disk.Tb + "TB";
        return Health.Parse(json).Window(name, bus, c.Disk.Letters);
    }
    public void ShowHealth(DriveCard c) {
        try { using (var w = HealthWindow(c)) w.ShowDialog(this); }
        catch (Exception ex) { Msg.Info(this, "Could not read health data: " + ex.Message); }
    }

    public void OpenLog(DriveCard c) {
        if (!demo && File.Exists(LogPath(c))) Process.Start(Explorer, "\"" + LogPath(c) + "\"");
        else Msg.Info(this, "There is no log for this drive yet.");
    }

    static string Explorer { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"); } }
    void SavePdf(string name, IList<Record> records) {
        var path = Path.Combine(root, "Exports", name + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".pdf");
        try { Pdf.Write(path, records); } catch (Exception ex) { Msg.Info(this, "Could not create the PDF: " + ex.Message); return; }
        if (demo) Msg.Info(this, "Saved " + path); else Process.Start(Explorer, "\"" + path + "\"");
    }
    public void Export(DriveCard c) { SavePdf("drive_" + c.Disk.Tb + "TB_" + Text_.Mask(c.Rec.Serial).Replace("*", ""), new[] { c.Rec }); }
    void ExportAll() {
        // A running job has no result yet, so leave that drive out rather than report it as failed
        var done = cards.Controls.OfType<DriveCard>().Where(c => !c.Busy || demo).Select(c => c.Rec).ToList();
        if (done.Count < cards.Controls.OfType<DriveCard>().Count()) Msg.Info(this, "Drives with a job still running are left out of this report.");
        SavePdf("all-drives", done);
    }

    public void Listing(DriveCard c) {
        if (!demo && Smartctl() != null) try { ReadSmart(c); } catch (Exception ex) { Log(c, ex.Message); }
        c.Idle(); if (c.Rec.Tested) ListingWindow(c.Rec).ShowDialog(this);
    }

    [STAThread]
    static void Main(string[] args) {
        Application.EnableVisualStyles();
        bool demo = args.Contains("--demo");
        if (args.Contains("--light")) Theme.Dark = false;
        if (!demo && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" }); }
            catch { Msg.Info(null, "Drive Bosher needs to run as administrator.", "Administrator needed"); }
            return;
        }
        bool first; using (var one = new Mutex(true, "Global\\DriveBosher", out first)) {
            if (!first) { Msg.Info(null, "Drive Bosher is already open.", "Already running"); return; }
            var main = new MainForm(demo);
            if (args.Contains("--demo-listing")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.ListingWindow(((DriveCard)main.cards.Controls[2]).Rec); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-health")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.HealthWindow((DriveCard)main.cards.Controls[0]); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-confirm") || args.Contains("--demo-welcome")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                Btn ok; var w = args.Contains("--demo-welcome") ? main.WelcomeWindow() : main.ConfirmWindow((DriveCard)main.cards.Controls[3], out ok);
                w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            Application.Run(main);
        }
    }
}
