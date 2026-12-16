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

static class Ui {
    public static Color Bg = Color.FromArgb(14, 19, 27), Card = Color.FromArgb(23, 30, 41), Line = Color.FromArgb(58, 70, 90),
        Fg = Color.FromArgb(232, 237, 244), Dim = Color.FromArgb(154, 167, 184), Blue = Color.FromArgb(76, 194, 255),
        Purple = Color.FromArgb(198, 160, 255), Green = Color.FromArgb(93, 220, 154), Amber = Color.FromArgb(255, 196, 87), Red = Color.FromArgb(255, 120, 110);
    public static Button Button(string text, EventHandler click, Color? fill = null) {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Height = 30, AutoSize = true, Margin = new Padding(0, 0, 6, 0),
            BackColor = fill ?? Card, ForeColor = fill == null ? Fg : Color.FromArgb(7, 19, 28), UseVisualStyleBackColor = false };
        b.FlatAppearance.BorderColor = fill ?? Line; b.Click += click; return b;
    }
}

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
    Button quick, full, erase, stop, listing, report;

    public DriveCard(MainForm app, Disk d, Record r) {
        App = app; Disk = d; Rec = r; Size = new Size(570, 250); BackColor = Ui.Card; DoubleBuffered = true; Margin = new Padding(0, 0, 16, 16);
        var row1 = new FlowLayoutPanel { Location = new Point(18, 170), Size = new Size(540, 32), BackColor = Ui.Card, WrapContents = false };
        var row2 = new FlowLayoutPanel { Location = new Point(18, 208), Size = new Size(540, 32), BackColor = Ui.Card, WrapContents = false };
        quick = Ui.Button("Quick SMART test", delegate { App.SelfTest(this, false); });
        full = Ui.Button("Full SMART test", delegate { App.SelfTest(this, true); });
        erase = Ui.Button("Full erase", delegate { App.Erase(this); }, Ui.Blue);
        stop = Ui.Button("Stop", delegate { if (MessageBox.Show(App, "Stop this job? A stopped erase counts as failed.", "Drive Bosher", MessageBoxButtons.YesNo) == DialogResult.Yes) Stop = true; });
        listing = Ui.Button("Write listing", delegate { App.Listing(this); });
        report = Ui.Button("PDF report", delegate { App.Export(this); });
        row1.Controls.AddRange(new Control[] { quick, full, erase, stop });
        row2.Controls.AddRange(new Control[] { listing, report, Ui.Button("View log", delegate { App.OpenLog(this); }), Ui.Button("Health", delegate { App.ShowHealth(this); }) });
        Controls.Add(row1); Controls.Add(row2);
        Idle();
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
        quick.Enabled = full.Enabled = erase.Enabled = listing.Enabled = report.Enabled = !Busy; stop.Enabled = Busy;
        erase.BackColor = Busy ? Ui.Card : Ui.Blue;
        listing.Enabled = !Busy && Rec.Tested;
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e); var g = e.Graphics;
        Color c = stage == "PASSED" ? Ui.Green : stage == "FAILED" ? Ui.Red : stage == "READY" ? Ui.Amber : stage.Contains("SMART") ? Ui.Purple : Ui.Blue;
        using (var h = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel)) using (var s = new Font("Segoe UI", 12, GraphicsUnit.Pixel))
        using (var n = new Font("Consolas", 20, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var fg = new SolidBrush(Ui.Fg)) using (var dim = new SolidBrush(Ui.Dim)) using (var col = new SolidBrush(c)) using (var pen = new Pen(Ui.Line))
        using (var right = new StringFormat { Alignment = StringAlignment.Far }) {
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            g.DrawString((Text_.Name(Rec) == "" ? Disk.Model : Text_.Name(Rec)) + " " + Disk.Tb + "TB", h, fg, 18, 14);
            g.DrawString("Disk " + Disk.Number + "  " + Text_.Mask(Rec.Serial) + "  " + Disk.Letters, s, dim, 19, 38);
            g.DrawString(stage, h, col, new RectangleF(250, 14, 300, 24), right);
            string[] k = { "Power-on hours", "Temperature", "Reallocated", "Pending" };
            string[] v = { Text_.V(Rec.Hours), Rec.Temp == null ? "-" : Rec.Temp + " °C", Text_.V(Rec.Reallocated), Text_.V(Rec.Pending) };
            for (int i = 0; i < 4; i++) { g.DrawString(k[i], s, dim, 18 + i * 135, 64); g.DrawString(v[i], n, fg, 18 + i * 135, 82); }
            using (var track = new SolidBrush(Ui.Line)) g.FillRectangle(track, 18, 120, 534, 10);
            g.FillRectangle(col, 18, 120, 534 * pct / 100, 10);
            g.DrawString(note, s, dim, new RectangleF(18, 140, 540, 20));
        }
    }
}

class MainForm : Form {
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
    readonly FlowLayoutPanel cards = new FlowLayoutPanel();
    readonly TextBox log = new TextBox();
    readonly Label sub = new Label();
    Button install;
    readonly string root; readonly bool demo; readonly object gate = new object();
    int running;

    public MainForm(bool demoMode) {
        demo = demoMode;
        Text = "Drive Bosher" + (demo ? " (demo data)" : ""); ClientSize = new Size(1200, 780); MinimumSize = new Size(640, 500);
        BackColor = Ui.Bg; ForeColor = Ui.Fg; Font = new Font("Segoe UI", 9f); StartPosition = FormStartPosition.CenterScreen;
        var head = new Panel { Dock = DockStyle.Top, Height = 72 };
        head.Controls.Add(new Label { Text = "Drive Bosher", Font = new Font("Segoe UI", 18f, FontStyle.Bold), AutoSize = true, Location = new Point(20, 8) });
        sub.AutoSize = true; sub.ForeColor = Ui.Dim; sub.Location = new Point(23, 46); head.Controls.Add(sub);
        var top = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 520, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 20, 14, 0) };
        top.Controls.Add(Ui.Button("Export all (PDF)", delegate { ExportAll(); }));
        top.Controls.Add(Ui.Button("Refresh drives", delegate { Reload(); }));
        install = Ui.Button("Install Smart Monitoring Tools", delegate { InstallSmartctl(); }, Ui.Amber);
        install.Visible = demo || Smartctl() == null; top.Controls.Add(install);
        head.Controls.Add(top);
        cards.Dock = DockStyle.Fill; cards.AutoScroll = true; cards.Padding = new Padding(20, 6, 0, 0);
        log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.Dock = DockStyle.Bottom; log.Height = 120;
        log.BackColor = Color.FromArgb(10, 14, 20); log.ForeColor = Ui.Dim; log.Font = new Font("Consolas", 9f); log.BorderStyle = BorderStyle.None;
        var strip = new Label { Dock = DockStyle.Top, Height = 26, BackColor = Color.FromArgb(70, 30, 30), ForeColor = Color.FromArgb(255, 190, 185), TextAlign = ContentAlignment.MiddleCenter,
            Text = "Full erase permanently destroys all data. Check the drive on the card before you confirm." };
        Controls.Add(cards); Controls.Add(log); Controls.Add(strip); Controls.Add(head);
        root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DriveBosher");
        foreach (var d in new[] { "Logs", "Results", "Exports" }) Directory.CreateDirectory(Path.Combine(root, d));
        FormClosing += delegate(object s, FormClosingEventArgs e) { if (running > 0) { e.Cancel = true; MessageBox.Show(this, "A job is still running. Stop it or wait for it to finish.", Text); } };
        Shown += delegate { if (Welcome()) Reload(); else Close(); };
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
        if (running > 0) { MessageBox.Show(this, "Wait for running jobs to finish before refreshing.", Text); return; }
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
        if (demo) { MessageBox.Show(this, "Demo mode: nothing is installed.", Text); return; }
        if (MessageBox.Show(this, "Install smartmontools using Windows Package Manager (winget)?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");
        try {
            var p = Process.Start(new ProcessStartInfo(SystemExe("cmd.exe"), "/c \"\"" + winget + "\" install -e --id smartmontools.smartmontools --source winget\" & pause") { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
            install.Enabled = false;
            var t = new Thread(delegate() {
                p.WaitForExit();
                BeginInvoke((Action)delegate {
                    install.Enabled = true;
                    if (Smartctl() == null) MessageBox.Show(this, "smartmontools was not installed. You can download it from https://www.smartmontools.org", Text);
                    else { install.Visible = false; if (running == 0) Reload(); }
                });
            });
            t.IsBackground = true; t.Start();
        } catch (Exception ex) { MessageBox.Show(this, "Could not start the install: " + ex.Message, Text); }
    }

    void Demo() {
        sub.Text = "Demo data - nothing on this screen is a real drive";
        string[] models = { "ST10000NE0008-2PL103", "ST10000NE0008-2PL103", "WDC WD120EFGX-68", "WDC WD120EFGX-68" };
        for (int i = 0; i < 4; i++) {
            var d = new Disk { Number = i + 1, Model = models[i], Serial = "DEMO000" + (i + 1), Size = (i < 2 ? 10 : 12) * 1000000000000L };
            var r = new Record { Model = d.Model, Serial = d.Serial, Tb = d.Tb, Hours = i < 2 ? 171 : 4077, Temp = 27 + i, Reallocated = 0, Pending = 0, Healthy = true };
            if (i == 2) { r.TestType = "Full"; r.TestResult = "Passed"; r.EraseResult = "Passed"; }
            var c = new DriveCard(this, d, r); cards.Controls.Add(c);
            if (i == 0) { c.Busy = true; c.Set("ERASING", "Writing zeros  62%   190 MB/s   about 5 h 40 m left", 62); }
            if (i == 1) { c.Busy = true; c.Set("FULL SMART TEST", "Full SMART test  40% done", 40); }
        }
    }

    // Every job runs on its own thread, one per card
    void Job(DriveCard c, string name, Action work, bool real) {
        if (demo) { MessageBox.Show(this, "Demo mode: no drives are touched.", Text); return; }
        if (c.Busy) return;
        c.Busy = true; c.Stop = false; running++; SetThreadExecutionState(0x80000001);
        c.Set(name, "Starting...", 0);
        var t = new Thread(delegate() {
            try { if (real) Log(c, "=== " + name); work(); }
            catch (OperationCanceledException) { Log(c, name + " stopped by user"); }
            catch (Exception ex) { Log(c, "ERROR: " + ex.Message); }
            BeginInvoke((Action)delegate { c.Busy = false; c.Idle(); if (--running == 0) SetThreadExecutionState(0x80000000); });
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
    static int Run(string exe, string args, out string output) {
        var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
        output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode;
    }
    // Tries the drive directly, then as a SATA disk behind a USB adapter
    static string SmartCall(int disk, string args) {
        var exe = Smartctl(); if (exe == null) throw new Exception("smartctl not found. Click Install Smart Monitoring Tools.");
        string o;
        if ((Run(exe, args + " /dev/pd" + disk, out o) & 3) == 0) return o;
        if ((Run(exe, "-d sat " + args + " /dev/pd" + disk, out o) & 3) == 0) return o;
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

    Form ConfirmWindow(DriveCard c, out Button ok) {
        var d = c.Disk; string word = "ERASE " + (d.Serial.Length > 4 ? d.Serial.Substring(d.Serial.Length - 4) : d.Serial);
        var f = new Form { Text = "Confirm full erase", ClientSize = new Size(500, 360), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, BackColor = SystemColors.Control, ForeColor = Color.Black };
        var banner = new Label { Left = 0, Top = 0, Width = 500, Height = 52, BackColor = Color.FromArgb(163, 38, 29), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Text = "PERMANENT DATA LOSS - THIS CANNOT BE UNDONE" };
        var warn = new List<string>();
        if (d.Letters.Trim() != "") warn.Add("It has drive letters (" + d.Letters.Trim() + "), so it probably holds files.");
        else if (d.Partitions > 0) warn.Add("It has partitions, so it may hold data.");
        if (d.Bus != 7) warn.Add("It is not a USB drive. Make sure it is not one of this PC's own disks.");
        if (c.Rec.Rpm == 0 || d.Bus == 17) warn.Add("This looks like an SSD. Overwriting cannot guarantee an SSD is fully erased.");
        var l = new Label { Left = 20, Top = 64, Width = 460, Height = 170, Text = "Everything on this drive will be destroyed:\n\nDisk " + d.Number + "   " + d.Model + "\nSerial " + d.Serial + "\n" + d.Tb + " TB   " + d.Letters + "\n\n" + string.Join("\n", warn) };
        var backup = new CheckBox { Left = 20, Top = 238, Width = 460, Text = "I have backed up anything I need from this drive" };
        var prompt = new Label { Left = 20, Top = 270, Width = 460, Text = "Type  " + word + "  to continue:" };
        var t = new TextBox { Left = 20, Top = 292, Width = 460 };
        var erase = new Button { Text = "Erase", Left = 310, Top = 322, DialogResult = DialogResult.OK, Enabled = false };
        var no = new Button { Text = "Cancel", Left = 405, Top = 322, DialogResult = DialogResult.Cancel };
        EventHandler check = delegate { erase.Enabled = backup.Checked && t.Text.Trim() == word; };
        t.TextChanged += check; backup.CheckedChanged += check;
        f.Controls.AddRange(new Control[] { banner, l, backup, prompt, t, erase, no }); f.CancelButton = no; ok = erase;
        return f;
    }
    bool Confirm(DriveCard c) { Button ok; using (var f = ConfirmWindow(c, out ok)) return f.ShowDialog(this) == DialogResult.OK; }

    Form WelcomeWindow() {
        var f = new Form { Text = "Before you use Drive Bosher", ClientSize = new Size(540, 420), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, BackColor = SystemColors.Control, ForeColor = Color.Black };
        var banner = new Label { Left = 0, Top = 0, Width = 540, Height = 52, BackColor = Color.FromArgb(163, 38, 29), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Text = "WARNING: this app permanently destroys data" };
        var l = new Label { Left = 20, Top = 66, Width = 500, Height = 280, Text =
            "Before you start\n\n- A full erase cannot be undone or recovered.\n- Unplug every drive you do not want to erase.\n- Back up anything you need first.\n- Only erase drives you own or have permission to erase.\n- Do not unplug a drive or shut down the PC during a job.\n\n" +
            "Prerequisites\n\n- Windows 10 or 11, run as administrator\n- .NET Framework 4.8 (included in current Windows)\n- smartmontools, for SMART tests and health (there is an install button)\n- Windows Package Manager and internet access, for that button" };
        var agree = new CheckBox { Left = 20, Top = 350, Width = 500, Text = "I have read and understood these warnings" };
        var go = new Button { Text = "Continue", Left = 345, Top = 382, DialogResult = DialogResult.OK, Enabled = false };
        var no = new Button { Text = "Exit", Left = 445, Top = 382, DialogResult = DialogResult.Cancel };
        agree.CheckedChanged += delegate { go.Enabled = agree.Checked; };
        f.Controls.AddRange(new Control[] { banner, l, agree, go, no }); f.CancelButton = no;
        return f;
    }
    // Shown once on each new install
    bool Welcome() {
        var flag = Path.Combine(root, "accepted-v1.txt");
        if (demo || File.Exists(flag)) return true;
        using (var f = WelcomeWindow()) if (f.ShowDialog(this) != DialogResult.OK) return false;
        File.WriteAllText(flag, DateTime.Now.ToString("s")); return true;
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
                var began = DateTime.Now; var shown = DateTime.MinValue;
                string what = write ? "Writing zeros" : "Reading back"; Log(c, what);
                Recheck(c.Disk); // disk numbers can move if something is unplugged
                Raw.Pass(c.Disk.Number, c.Disk.Size, write, () => c.Stop, (done, total) => {
                    if ((DateTime.Now - shown).TotalMilliseconds < 700 && done != total) return;
                    shown = DateTime.Now;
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
        catch (Exception ex) { MessageBox.Show(this, "Could not read health data: " + ex.Message, Text); }
    }

    public void OpenLog(DriveCard c) {
        if (!demo && File.Exists(LogPath(c))) Process.Start(Explorer, "\"" + LogPath(c) + "\"");
        else MessageBox.Show(this, "There is no log for this drive yet.", Text);
    }

    static string Explorer { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"); } }
    void SavePdf(string name, IList<Record> records) {
        var path = Path.Combine(root, "Exports", name + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".pdf");
        try { Pdf.Write(path, records); } catch (Exception ex) { MessageBox.Show(this, "Could not create the PDF: " + ex.Message, Text); return; }
        if (demo) MessageBox.Show(this, "Saved " + path, Text); else Process.Start(Explorer, "\"" + path + "\"");
    }
    public void Export(DriveCard c) { SavePdf("drive_" + c.Disk.Tb + "TB_" + Text_.Mask(c.Rec.Serial).Replace("*", ""), new[] { c.Rec }); }
    void ExportAll() {
        // A running job has no result yet, so leave that drive out rather than report it as failed
        var done = cards.Controls.OfType<DriveCard>().Where(c => !c.Busy || demo).Select(c => c.Rec).ToList();
        if (done.Count < cards.Controls.OfType<DriveCard>().Count()) MessageBox.Show(this, "Drives with a job still running are left out of this report.", Text);
        SavePdf("all-drives", done);
    }

    public Form ListingWindow(Record r) {
        var f = new Form { Text = "eBay listing", ClientSize = new Size(640, 600), StartPosition = FormStartPosition.CenterParent, BackColor = Ui.Bg, ForeColor = Ui.Fg, Font = Font, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog };
        Func<string, int, Label> label = (s, y) => { var l = new Label { Text = s, Left = 16, Top = y, AutoSize = true }; f.Controls.Add(l); return l; };
        Func<int, int, bool, TextBox> box = (y, h, multi) => { var t = new TextBox { Left = 16, Top = y, Width = 608, Height = h, Multiline = multi, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, BackColor = Ui.Card, ForeColor = Ui.Fg, BorderStyle = BorderStyle.FixedSingle }; f.Controls.Add(t); return t; };
        var count = label("Title", 12); var title = box(32, 24, false); title.MaxLength = 80;
        label("Extras (included items, condition)", 66); var extras = box(86, 46, true);
        label("Description", 144); var desc = box(164, 320, true);
        label("Your price (check sold listings)", 496); var price = box(516, 24, false); price.Width = 140;
        title.TextChanged += delegate { count.Text = "Title  (" + title.Text.Length + " of 80)"; };
        extras.TextChanged += delegate { desc.Text = Text_.Description(r, extras.Text).Replace("\r\n", "\n").Replace("\n", Environment.NewLine); };
        title.Text = Text_.Title(r); extras.Text = "Comes in an anti-static (ESD) bag. Drive only: no cables, screws or box.";
        Action<string> copy = s => { if (s != "") Clipboard.SetText(s); };
        var bar = new FlowLayoutPanel { Left = 16, Top = 555, Width = 608, Height = 34 };
        bar.Controls.Add(Ui.Button("Copy title", delegate { copy(title.Text); }, Ui.Blue));
        bar.Controls.Add(Ui.Button("Copy description", delegate { copy(desc.Text); }, Ui.Blue));
        bar.Controls.Add(Ui.Button("Copy price", delegate { copy(price.Text); }));
        f.Controls.Add(bar); return f;
    }
    public void Listing(DriveCard c) {
        if (!demo && Smartctl() != null) try { ReadSmart(c); } catch (Exception ex) { Log(c, ex.Message); }
        c.Idle(); if (c.Rec.Tested) ListingWindow(c.Rec).ShowDialog(this);
    }

    [STAThread]
    static void Main(string[] args) {
        Application.EnableVisualStyles();
        bool demo = args.Contains("--demo");
        if (!demo && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" }); }
            catch { MessageBox.Show("Drive Bosher needs to run as administrator.", "Drive Bosher"); }
            return;
        }
        bool first; using (var one = new Mutex(true, "Global\\DriveBosher", out first)) {
            if (!first) { MessageBox.Show("Drive Bosher is already open.", "Drive Bosher"); return; }
            var main = new MainForm(demo);
            if (args.Contains("--demo-listing")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.ListingWindow(((DriveCard)main.cards.Controls[2]).Rec); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-health")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.HealthWindow((DriveCard)main.cards.Controls[0]); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-confirm") || args.Contains("--demo-welcome")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                Button ok; var w = args.Contains("--demo-welcome") ? main.WelcomeWindow() : main.ConfirmWindow((DriveCard)main.cards.Controls[3], out ok);
                w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            Application.Run(main);
        }
    }
}
