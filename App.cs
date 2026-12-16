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

partial class MainForm : Form {
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(IntPtr h, string reason);
    [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct FlashInfo { public uint Size; public IntPtr Window; public uint Flags, Count, Timeout; }
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);
    readonly FlowLayoutPanel cards = new FlowLayoutPanel();
    readonly TextBox log = new TextBox();
    readonly Label sub = new Label();
    Btn install, themeButton; Panel side, brand, tools; Detail detail; Label name;
    readonly string root; readonly bool demo; readonly object gate = new object();
    int running;

    public MainForm(bool demoMode) {
        demo = demoMode;
        var U = (Func<float, int>)Theme.U;
        Text = "Drive Bosher" + (demo ? " (demo data)" : "");
        var screen = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(U(1200), screen.Width), Math.Min(U(800), screen.Height - U(32)));
        MinimumSize = new Size(Math.Min(U(1040), screen.Width), Math.Min(U(640), screen.Height));
        Font = Theme.Font(12); StartPosition = FormStartPosition.CenterScreen;
        root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DriveBosher");
        foreach (var d in new[] { "Logs", "Results", "Exports" }) Directory.CreateDirectory(Path.Combine(root, d));
        var themeFile = Path.Combine(root, "theme.txt");
        if (!demo) Theme.Load(themeFile);

        side = new Panel { Dock = DockStyle.Left, Width = U(286) };
        brand = new Panel { Dock = DockStyle.Top, Height = U(116) };
        brand.Paint += delegate(object s, PaintEventArgs e) {
            var g = e.Graphics;
            Theme.Box(g, new RectangleF(U(20), U(22), U(40), U(40)), 12, Theme.Accent);
            Icons.Draw(g, "drive", new RectangleF(U(29), U(31), U(22), U(22)), Color.White);
            Theme.Text(g, "YOUR DRIVES", 10.5f, true, Theme.Dim, new Rectangle(U(22), U(90), U(200), U(16)));
        };
        name = new Label { Text = "Drive Bosher", Font = Theme.Font(17, true), AutoSize = true, Location = new Point(U(70), U(20)), BackColor = Color.Transparent };
        sub.Location = new Point(U(72), U(45)); sub.Size = Theme.Sz(208, 34); sub.Font = Theme.Font(11); sub.BackColor = Color.Transparent;
        brand.Controls.Add(name); brand.Controls.Add(sub);

        tools = new Panel { Dock = DockStyle.Bottom };
        install = new Btn("Install Smart Monitoring Tools", Kind.Warning, delegate { InstallSmartctl(); }, "download");
        var refresh = new Btn("Refresh drives", Kind.Secondary, delegate { Reload(); }, "refresh");
        var export = new Btn("Export all (PDF)", Kind.Primary, delegate { ExportAll(); }, "download");
        foreach (var b in new[] { install, refresh, export }) { b.Width = U(256); tools.Controls.Add(b); }
        Action stack = () => {
            int y = U(12);
            foreach (var b in new[] { install, refresh, export }) { if (b == install && !showInstall) continue; b.Location = new Point(U(14), y); y += U(48); }
            tools.Height = y + U(10);
        };
        showInstall = demo || Smartctl() == null; install.Visible = showInstall; stack();
        restack = stack;

        cards.Dock = DockStyle.Fill; cards.AutoScroll = true; cards.FlowDirection = FlowDirection.TopDown; cards.WrapContents = false;
        side.Controls.Add(cards); side.Controls.Add(tools); side.Controls.Add(brand);

        log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.Font = new Font("Consolas", 12f * Theme.K, GraphicsUnit.Pixel); log.BorderStyle = BorderStyle.None;
        detail = new Detail(this, log);
        themeButton = new Btn("", Kind.Secondary, delegate { Theme.Dark = !Theme.Dark; if (!demo) Theme.Save(themeFile); Restyle(); });
        themeButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        var tip = new ToolTip(); tip.SetToolTip(themeButton, "Switch between light and dark");
        detail.Controls.Add(themeButton);
        var edge = new Panel { Dock = DockStyle.Left, Width = 1 };
        Controls.Add(detail); Controls.Add(edge); Controls.Add(side);
        edge.Name = "edge";
        Load += delegate { themeButton.Location = new Point(detail.Width - U(28) - themeButton.Width, U(26)); Restyle(); };
        Restyle();
        cards.HandleCreated += delegate { Theme.ScrollBars(cards); }; log.HandleCreated += delegate { Theme.ScrollBars(log); };
        HandleCreated += delegate { Theme.TitleBar(this, Theme.Side); };
        FormClosing += delegate(object s, FormClosingEventArgs e) {
            if (running == 0) return;
            e.Cancel = true;
            if (e.CloseReason != CloseReason.WindowsShutDown) Msg.Info(this, "A job is still running. Stop it or wait for it to finish.", "Still working");
        };
        Shown += delegate { if (Welcome()) Reload(); else Close(); };
    }
    bool showInstall; Action restack;
    void ShowInstall(bool show) { showInstall = show; install.Visible = show; restack(); }

    void Restyle() {
        BackColor = Theme.Bg; ForeColor = Theme.Fg;
        side.BackColor = brand.BackColor = tools.BackColor = cards.BackColor = Theme.Side;
        Controls["edge"].BackColor = Theme.Line;
        detail.BackColor = Theme.Bg; log.BackColor = Theme.Surface; log.ForeColor = Theme.Dim;
        name.ForeColor = Theme.Fg; sub.ForeColor = Theme.Dim;
        themeButton.Icon = Theme.Dark ? "sun" : "moon";
        if (IsHandleCreated) { Theme.TitleBar(this, Theme.Side); Theme.ScrollBars(cards); Theme.ScrollBars(log); }
        Invalidate(true);
    }

    public void Pick(DriveCard card) {
        detail.Card = card;
        foreach (var c in cards.Controls.OfType<DriveCard>()) c.Selected = c == card;
        detail.Update_();
    }
    public void Changed(DriveCard card) { if (detail != null && detail.Card == card) detail.Update_(); }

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
        cards.Controls.Clear(); Pick(null);
        if (demo) { Demo(); return; }
        ShowInstall(Smartctl() == null);
        try {
            var all = Query(); var free = all.Where(d => d.Why == "").ToList();
            sub.Text = free.Count + " drive(s) available, " + (all.Count - free.Count) + " locked" + (Smartctl() == null ? "  -  smartctl not found, SMART is unavailable" : "");
            foreach (var d in free) {
                var card = new DriveCard(this, d, LoadRecord(d)); cards.Controls.Add(card);
                if (Smartctl() != null) Job(card, "READING", delegate { ReadSmart(card); }, false);
            }
            if (cards.Controls.Count > 0) Pick((DriveCard)cards.Controls[0]);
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
                    else { ShowInstall(false); if (running == 0) Reload(); }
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
            if (i == 0) { c.Busy = true; c.Set("ERASING", "190 MB/s  ·  about 5 h 40 m left in this pass", 62); }
            if (i == 1) { c.Busy = true; c.Set("FULL SMART TEST", "The drive is testing itself. 40% done.", 40); }
        }
        Pick((DriveCard)cards.Controls[0]);
        log.Text = "Sample activity (demo mode)\r\nDisk 1  === ERASING\r\nDisk 1  Writing zeros\r\nDisk 1  Temperature 52 °C: running warm.";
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
                    c.Set(write ? "ERASING" : "VERIFYING", (rate / 1e6).ToString("0") + " MB/s  ·  about " + (int)left.TotalHours + " h " + left.Minutes + " m left in this pass", p);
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
        Theme.Scale();
        foreach (var x in args) if (x.StartsWith("--scale=")) Theme.K = float.Parse(x.Substring(8), System.Globalization.CultureInfo.InvariantCulture);
        if (!demo && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" }); }
            catch { Msg.Info(null, "Drive Bosher needs to run as administrator.", "Administrator needed"); }
            return;
        }
        bool first; using (var one = new Mutex(true, "Global\\DriveBosher", out first)) {
            if (!first) { Msg.Info(null, "Drive Bosher is already open.", "Already running"); return; }
            var main = new MainForm(demo);
            foreach (var x in args) if (x.StartsWith("--select=")) { var n = int.Parse(x.Substring(9)); main.Shown += delegate { main.BeginInvoke((Action)delegate { main.Pick((DriveCard)main.cards.Controls[n]); }); }; }
            if (args.Contains("--demo-listing")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.ListingWindow(((DriveCard)main.cards.Controls[2]).Rec); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-health")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.HealthWindow((DriveCard)main.cards.Controls[0]); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-confirm") || args.Contains("--demo-welcome")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                Btn ok; var w = args.Contains("--demo-welcome") ? main.WelcomeWindow() : main.ConfirmWindow((DriveCard)main.cards.Controls[3], out ok);
                w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            Application.Run(main);
        }
    }
}
