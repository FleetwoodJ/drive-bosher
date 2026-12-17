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
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// Every DllImport in the app resolves from System32 only, never from the folder the exe sits in
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

// Raw access to \\.\PhysicalDriveN
static class Raw {
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr buf, int len, out int done, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, IntPtr buf, int len, out int done, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool FlushFileBuffers(SafeFileHandle h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr i, int il, out long o, int ol, out int ret, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "DeviceIoControl")] static extern bool Fsctl(SafeFileHandle h, uint code, IntPtr i, int il, IntPtr o, int ol, out int ret, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(IntPtr a, UIntPtr size, uint type);
    const int Chunk = 4 << 20;

    static ulong noise = (ulong)DateTime.Now.Ticks | 1;
    // xorshift: fast enough to keep ahead of the drive, which is all random data has to be here
    static void Scramble(byte[] b, int len) {
        ulong s = noise;
        for (int i = 0; i + 8 <= len; i += 8) {
            s ^= s << 13; s ^= s >> 7; s ^= s << 17;
            b[i] = (byte)s; b[i + 1] = (byte)(s >> 8); b[i + 2] = (byte)(s >> 16); b[i + 3] = (byte)(s >> 24);
            b[i + 4] = (byte)(s >> 32); b[i + 5] = (byte)(s >> 40); b[i + 6] = (byte)(s >> 48); b[i + 7] = (byte)(s >> 56);
        }
        noise = s;
    }
    public const int Verify = 0, Zeros = 1, Random = 2;
    // Returns the number of bytes written or checked, which is the whole device
    public static long Pass(int disk, long expected, int mode, Func<bool> stop, Action<long, long> progress) {
        bool write = mode != Verify;
        // NO_BUFFERING so the verify pass reads the platters, not the Windows cache
        using (var h = CreateFile(@"\\.\PhysicalDrive" + disk, write ? 0xC0000000u : 0x80000000u, 3, IntPtr.Zero, 3, 0xA0000000u, IntPtr.Zero)) {
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            long length; int ret;
            Fsctl(h, 0x90083, IntPtr.Zero, 0, IntPtr.Zero, 0, out ret, IntPtr.Zero); // FSCTL_ALLOW_EXTENDED_DASD_IO: reach every sector, not just the space outside volumes
            if (!DeviceIoControl(h, 0x7405C, IntPtr.Zero, 0, out length, 8, out ret, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (Math.Abs(length - expected) > (64L << 20)) throw new Exception("Disk size does not match the selected drive.");
            var buf = VirtualAlloc(IntPtr.Zero, (UIntPtr)Chunk, 0x3000, 0x04); // page aligned and zero filled
            if (buf == IntPtr.Zero) throw new Exception("Out of memory.");
            try {
                var copy = new byte[Chunk];
                for (long pos = 0; pos < length; ) {
                    if (mode == Random) { Scramble(copy, Chunk); Marshal.Copy(copy, 0, buf, Chunk); }
                    if (stop()) throw new OperationCanceledException();
                    int want = (int)Math.Min(Chunk, length - pos), done;
                    bool ok = write ? WriteFile(h, buf, want, out done, IntPtr.Zero) : ReadFile(h, buf, want, out done, IntPtr.Zero);
                    if (!ok || done != want) throw new Exception((write ? "Write" : "Read") + " error at byte " + pos + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                    if (!write) {
                        Marshal.Copy(buf, copy, 0, want);
                        int whole = want - want % 8;
                        for (int i = 0; i < whole; i += 8) if (BitConverter.ToInt64(copy, i) != 0) throw new DataFound("Data still present near byte " + (pos + i));
                        for (int i = whole; i < want; i++) if (copy[i] != 0) throw new DataFound("Data still present at byte " + (pos + i));
                    }
                    pos += want; progress(pos, length);
                }
                if (write && !FlushFileBuffers(h)) throw new Exception("The drive did not confirm the final write.");
                return length;
            } finally { VirtualFree(buf, UIntPtr.Zero, 0x8000); }
        }
    }
}

static class Demo_ { public static bool Bare; }

// The read-back found a byte that is not zero
class DataFound : Exception { public DataFound(string message) : base(message) { } }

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
    readonly ScrollList log = new ScrollList();
    readonly List<Entry> entries = new List<Entry>();
    class Entry { public string Key = "", Time = "", Who = "", Text = ""; public Color Colour; }
    // The activity panel shows only the selected drive's lines
    List<Entry> ForCard() { var c = detail == null ? null : detail.Card; return c == null ? new List<Entry>() : entries.Where(e => e.Key == c.Rec.Key).ToList(); }
    readonly Label sub = new Label();
    Btn install, themeButton, gearButton, helpButton; Panel side, brand, tools; Scroller scroller; Detail detail; Label name;
    readonly ToolTip tip = new ToolTip();
    Prefs prefs;
    readonly string root; readonly bool demo; readonly object gate = new object();
    int running;

    public MainForm(bool demoMode) {
        demo = demoMode;
        var U = (Func<float, int>)Theme.U;
        Text = Text_.Tool + (demo ? " (demo data)" : "");
        var screen = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(U(1200), screen.Width), Math.Min(U(800), screen.Height - U(32)));
        MinimumSize = new Size(Math.Min(U(1040), screen.Width), Math.Min(U(640), screen.Height));
        Font = Theme.Font(12); StartPosition = FormStartPosition.CenterScreen;
        root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DriveBosher");
        foreach (var d in new[] { "Logs", "Results", "Exports" }) Directory.CreateDirectory(Path.Combine(root, d));
        bool asked = Theme.Dark; // the command line wins in demo mode
        prefs = Prefs.Load(Path.Combine(root, "settings.txt"));
        if (demo) Theme.Dark = asked;
        Text_.Warm = prefs.Warm; Text_.Hot = prefs.Hot;

        side = new Panel { Dock = DockStyle.Left, Width = U(288) };
        brand = new Panel { Dock = DockStyle.Top, Height = U(92) };
        brand.Paint += delegate(object s, PaintEventArgs e) {
            var g = e.Graphics;
            Theme.Box(g, new RectangleF(U(24), U(22), U(40), U(40)), 12, Theme.Accent);
            Icons.Draw(g, "zeroed", new RectangleF(U(32), U(30), U(24), U(24)), Color.White, 2.4f);
        };
        name = new Label { Text = "Drive Bosher", Font = Theme.Font(17, true), AutoSize = true, Location = new Point(U(76), U(21)), BackColor = Color.Transparent };
        sub.Location = new Point(U(78), U(46)); sub.Size = Theme.Sz(202, 34); sub.Font = Theme.Font(11); sub.BackColor = Color.Transparent;
        brand.Controls.Add(name); brand.Controls.Add(sub);

        tools = new Panel { Dock = DockStyle.Bottom };
        install = new Btn("Install Smart Monitoring Tools", Kind.Warning, delegate { InstallSmartctl(); }, "download");
        var refresh = new Btn("Refresh", Kind.Secondary, delegate { Reload(); }, "refresh");
        var export = new Btn("Export all", Kind.Primary, delegate { ExportAll(); }, "download");
        install.Width = U(248);
        // Refresh and Export share a row, so the drive list keeps the room
        refresh.Width = U(112); export.Width = U(128);
        foreach (var b in new[] { install, refresh, export }) tools.Controls.Add(b);
        tip.SetToolTip(install, "Installs smartmontools, which the SMART tests, the health view and the verdict need.");
        tip.SetToolTip(refresh, "Look again for plugged-in drives.");
        tip.SetToolTip(export, "One PDF with a certificate for every drive, and a summary at the front.");
        var stamp = new Label { Text = "Version " + Text_.Version, Font = Theme.Font(10.5f), AutoSize = true, BackColor = Color.Transparent };
        stamp.Name = "stamp"; tools.Controls.Add(stamp);
        Action stack = () => {
            int y = U(16);
            if (showInstall) { install.Location = new Point(U(20), y); y += U(50); }
            refresh.Location = new Point(U(20), y); export.Location = new Point(U(140), y); y += U(50);
            stamp.Location = new Point(U(22), y + U(4));
            tools.Height = y + U(28);
        };
        showInstall = demo || Smartctl() == null; install.Visible = showInstall; stack();
        restack = stack;

        cards.AutoScroll = false; cards.AutoSize = true; cards.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        cards.FlowDirection = FlowDirection.TopDown; cards.WrapContents = false; cards.Padding = new Padding(0, 0, 0, U(16));
        scroller = new Scroller { Dock = DockStyle.Fill };
        scroller.Hold(cards, U(44));
        side.Controls.Add(scroller); side.Controls.Add(tools); side.Controls.Add(brand);

        log.RowHeight = Theme.U(21); log.Pad = Theme.U(2); log.Stick = true;
        log.Count = delegate { return ForCard().Count; };
        log.Row = delegate(Graphics g, int i, Rectangle r) {
            var all = ForCard(); if (i >= all.Count) return;
            var row = all[i];
            using (var mono = new Font("Consolas", 11.5f * Theme.K, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, row.Time, mono, new Rectangle(r.X + Theme.U(2), r.Y, Theme.U(64), r.Height), Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            // a job's opening marker reads as a plain heading rather than "=== ERASING"
            bool start = row.Text.StartsWith("=== ");
            var text = start ? Text_.JobName(row.Text.Substring(4)) + " started" : row.Text;
            Theme.Text(g, text, 12, start, start ? Theme.Accent : row.Colour, new Rectangle(r.X + Theme.U(76), r.Y, r.Width - Theme.U(78), r.Height), TextFormatFlags.VerticalCenter);
        };
        detail = new Detail(this, log);
        themeButton = new Btn("", Kind.Secondary, delegate { Theme.Dark = !Theme.Dark; if (!demo) prefs.Save(); Restyle(); });
        gearButton = new Btn("", Kind.Secondary, delegate { SettingsWindow(); }, "gear");
        helpButton = new Btn("Help", Kind.Secondary, delegate { using (var h = HelpWindow()) h.ShowDialog(this); }, "help");
        foreach (var b in new[] { gearButton, helpButton }) { b.Anchor = AnchorStyles.Top | AnchorStyles.Right; detail.Controls.Add(b); }
        tip.SetToolTip(gearButton, "Settings"); tip.SetToolTip(helpButton, "Help, and Check this PC");
        themeButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        tip.SetToolTip(themeButton, "Switch between light and dark");
        detail.Controls.Add(themeButton);
        var edge = new Panel { Dock = DockStyle.Left, Width = 1 };
        Controls.Add(detail); Controls.Add(edge); Controls.Add(side);
        edge.Name = "edge";
        Load += delegate {
            int x = detail.Width - U(28);
            foreach (var b in new[] { themeButton, gearButton, helpButton }) { x -= b.Width; b.Location = new Point(x, U(26)); x -= U(8); }
            Restyle();
        };
        Restyle();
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

    public void Restyle() {
        BackColor = Theme.Bg; ForeColor = Theme.Fg;
        side.BackColor = brand.BackColor = tools.BackColor = cards.BackColor = scroller.BackColor = Theme.Side;
        Controls["edge"].BackColor = Theme.Line;
        detail.BackColor = Theme.Bg; log.BackColor = Theme.Surface;
        name.ForeColor = Theme.Fg; sub.ForeColor = Theme.Dim;
        if (tools.Controls["stamp"] != null) tools.Controls["stamp"].ForeColor = Theme.Dim;
        themeButton.Icon = Theme.Dark ? "sun" : "moon";
        if (IsHandleCreated) Theme.TitleBar(this, Theme.Side);
        foreach (var row in entries) if (row.Colour != Theme.Red && row.Colour != Theme.Amber) row.Colour = Theme.Fg;
        Invalidate(true);
    }

    public void Pick(DriveCard card) {
        if (detail == null) return;
        bool sweep = detail.Card != card;
        foreach (var c in cards.Controls.OfType<DriveCard>()) c.Selected = c == card;
        detail.Show_(card, sweep);
        log.Changed();
    }
    // Up and down arrows move through the drive list
    public void Step(DriveCard from, int by) {
        var all = cards.Controls.OfType<DriveCard>().ToList();
        int i = all.IndexOf(from) + by;
        if (i < 0 || i >= all.Count) return;
        all[i].Focus(); Pick(all[i]);
    }
    public Detail Detail_ { get { return detail; } }
    public void Changed(DriveCard card) { if (detail != null && detail.Card == card) detail.Refresh_(); }

    // Ask Windows not to restart or shut down while a drive is being worked on
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x11 && running > 0 && prefs != null && prefs.HoldRestart) { m.Result = IntPtr.Zero; return; } // WM_QUERYENDSESSION
        base.WndProc(ref m);
    }
    void Guard(bool on) {
        SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); // no sleep while working
        if (!prefs.HoldRestart) return;
        try { if (on) ShutdownBlockReasonCreate(Handle, "Drive Bosher is working on a drive. Restarting now would interrupt it."); else ShutdownBlockReasonDestroy(Handle); }
        catch (Exception) { } // the WM_QUERYENDSESSION refusal still applies
    }
    // Sound and a flashing taskbar button when a job ends
    void Alert(bool problem) {
        try {
            if (prefs.Sound) (problem ? System.Media.SystemSounds.Exclamation : System.Media.SystemSounds.Asterisk).Play();
            if (!prefs.Flash) return;
            var info = new FlashInfo { Size = (uint)Marshal.SizeOf(typeof(FlashInfo)), Window = Handle, Flags = 3 | 12, Count = uint.MaxValue }; // until brought to the front
            FlashWindowEx(ref info);
        } catch (Exception) { }
    }

    static string Safe(string s) { return new string(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray()); }
    // File names carry the model, the last four of the serial and a hash of the whole serial: unique, but never the serial itself
    static string KeyOf(Disk d) {
        string hash;
        using (var sha = System.Security.Cryptography.SHA256.Create())
            hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(d.Serial)), 0, 4).Replace("-", "").ToLower();
        return Safe(d.Model + "_" + Text_.Mask(d.Serial).Replace("*", "") + "_" + hash);
    }
    string LogPath(DriveCard c) { return Path.Combine(root, "Logs", c.Rec.Key + ".log"); }

    void Log(DriveCard c, string message) {
        foreach (var serial in new[] { c.Disk.Serial, c.Rec.Serial }) if (serial.Length > 3) message = message.Replace(serial, Text_.Mask(serial));
        var now = DateTime.Now;
        lock (gate) try { File.AppendAllText(LogPath(c), now.ToString("yyyy-MM-dd HH:mm:ss") + "  Disk " + c.Disk.Number + "  " + message + Environment.NewLine); } catch { }
        var row = new Entry { Key = c.Rec.Key, Time = now.ToString("HH:mm:ss"), Who = "Disk " + c.Disk.Number, Text = message,
            Colour = message.StartsWith("ERROR") ? Theme.Red : message.Contains("Temperature") ? Theme.Amber : Theme.Fg };
        if (IsHandleCreated) BeginInvoke((Action)delegate { Add(row); });
    }
    void Add(Entry row) {
        entries.Add(row);
        while (entries.Count > 600) entries.RemoveAt(0);
        log.Changed();
        if (detail != null && !log.Visible) detail.Refresh_();
    }
    void Save(Record r) { File.WriteAllText(Path.Combine(root, "Results", r.Key + ".json"), new JavaScriptSerializer().Serialize(r)); }
    Record LoadRecord(Disk d) {
        var p = Path.Combine(root, "Results", KeyOf(d) + ".json");
        try {
            if (File.Exists(p)) {
                var r = new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(p));
                if (r.Size != d.Size) throw new Exception("Saved results belong to a different drive.");
                r.Key = KeyOf(d); r.Tb = d.Tb; r.Link = Text_.Bus(d.Bus);
                if (r.Erased && d.Partitions > 0) { r.EraseResult = "Not run"; r.EraseDate = r.EraseTime = r.CheckedDate = ""; r.Verified = 0; } // used again since
                return r;
            }
        } catch { }
        return new Record { Key = KeyOf(d), Model = d.Model, Serial = d.Serial, Tb = d.Tb, Size = d.Size, Link = Text_.Bus(d.Bus) };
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

    public int Archived { get; private set; }
    readonly List<KeyValuePair<Group, List<DriveCard>>> folders = new List<KeyValuePair<Group, List<DriveCard>>>();
    Group archiveHead; bool archiveOpen = true;

    void Reload() {
        if (running > 0) { Msg.Info(this, "Wait for running jobs to finish before refreshing."); return; }
        foreach (Control c in cards.Controls.Cast<Control>().ToList()) c.Dispose();
        cards.Controls.Clear(); folders.Clear(); archiveHead = null; tally = null; Archived = 0; Pick(null);
        var live = new List<DriveCard>();
        if (demo) live = Demo();
        else {
            ShowInstall(Smartctl() == null);
            try {
                var all = Query(); var free = all.Where(d => d.Why == "").ToList();
                sub.Text = free.Count + " plugged in, " + (all.Count - free.Count) + " locked"
                    + (Smartctl() == null ? "\nno smartmontools: erase works, SMART does not" : "");
                foreach (var d in free) live.Add(new DriveCard(this, d, LoadRecord(d)));
            } catch (Exception ex) { sub.Text = "Could not list drives: " + ex.Message; }
        }
        Fill(live, demo ? DemoPast() : Past(live));
        var first = cards.Controls.OfType<DriveCard>().FirstOrDefault();
        if (first != null) Pick(first);
        if (!demo) foreach (var card in live) if (Smartctl() != null) { var c = card; Job(c, "READING", delegate { ReadSmart(c); }, false); }
    }

    // Drives worked on before, read back from the saved results and grouped by the day they were erased
    List<DriveCard> Past(List<DriveCard> live) {
        var here = live.Select(c => c.Rec.Key).ToList();
        var old = new List<DriveCard>();
        try {
            var files = new DirectoryInfo(Path.Combine(root, "Results")).GetFiles("*.json").OrderByDescending(f => f.LastWriteTime).Take(400);
            foreach (var f in files) {
                Record r;
                try { r = new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(f.FullName)); } catch { continue; }
                if (r == null || r.Key == null) continue;
                r.Key = Safe(r.Key); // the file decides the name, so never let it point somewhere else
                if (r.Key == "" || here.Contains(r.Key)) continue;
                var when = f.LastWriteTime;
                DateTime said;
                if (r.EraseDate != "" && DateTime.TryParse(r.EraseDate, out said)) when = said;
                var disk = new Disk { Number = -1, Model = r.Model, Serial = r.Serial, Size = r.Size };
                old.Add(new DriveCard(this, disk, r, true) { Tag = r.Erased ? (object)when.Date : null });
            }
        } catch { }
        return old;
    }

    void Fill(List<DriveCard> live, List<DriveCard> old) {
        cards.Controls.Add(new Group("ACTIVE", false) { N = live.Count });
        foreach (var c in live) cards.Controls.Add(c);
        if (live.Count == 0)
            cards.Controls.Add(new Note_("No drive plugged in", demo ? "Demo shows saved drives only." : "Plug one in, then choose Refresh.", "plug"));
        Archived = old.Count;
        if (old.Count == 0) return;
        archiveHead = new Group("ARCHIVE", true) { N = old.Count, Open = archiveOpen };
        archiveHead.Toggle = delegate { archiveOpen = archiveHead.Open; Fold(); };
        cards.Controls.Add(archiveHead);
        var done = old.Where(c => c.Rec.Erased).ToList();
        if (done.Count > 0) {
            long bytes = 0; foreach (var c in done) bytes += c.Rec.Size;
            tally = new Note_((done.Count == 1 ? "1 drive erased" : done.Count + " drives erased") + "   \u00b7   " + Text_.Big(bytes), "", "check");
            cards.Controls.Add(tally);
        }
        bool firstFolder = true;
        foreach (var day in old.GroupBy(c => c.Tag).OrderByDescending(k => k.Key == null ? DateTime.MinValue : (DateTime)k.Key)) {
            var members = day.ToList();
            var folder = new Group(Day(day.Key), true) { N = members.Count, Open = firstFolder && archiveOpen, Warn = members.Any(Unsure) };
            var head = folder;
            folder.Toggle = delegate { Fold(); if (!head.Open && members.Contains(Current)) Pick(null); };
            folder.Remove = delegate { Forget(members, members.Count + " drives erased " + head.Label.ToLower()); };
            folder.Indent = Theme.U(10);
            int unsure = members.Count(Unsure);
            if (unsure > 0) tip.SetToolTip(folder, unsure == 1 ? "1 drive here did not finish clean. Open it to see why." : unsure + " drives here did not finish clean. Open them to see why.");
            cards.Controls.Add(folder);
            foreach (var c in members) { c.Indent = Theme.U(10); cards.Controls.Add(c); }
            folders.Add(new KeyValuePair<Group, List<DriveCard>>(folder, members));
            firstFolder = false;
        }
        Fold();
    }
    Note_ tally;
    // A drive we cannot call cleanly finished: it failed, or it was erased with sectors the drive had already retired
    static bool Unsure(DriveCard c) {
        return c.Rec.TestResult == "Failed" || c.Rec.EraseResult == "Failed" || c.Rec.Healthy == false
            || (c.Rec.Erased && Safety.Of(c.Rec) != Safety.Clean);
    }
    static string Day(object key) {
        if (key == null) return "Not erased";
        var d = (DateTime)key;
        return d == DateTime.Today ? "Today" : d == DateTime.Today.AddDays(-1) ? "Yesterday" : d.ToString("d MMMM yyyy");
    }
    void Fold() {
        if (tally != null) tally.Visible = archiveOpen;
        foreach (var f in folders) {
            f.Key.Visible = archiveOpen;
            foreach (var c in f.Value) c.Visible = archiveOpen && f.Key.Open;
        }
    }
    public DriveCard Current { get { return detail == null ? null : detail.Card; } }

    public void Forget(DriveCard card) { if (card != null) Forget(new List<DriveCard> { card }, card.Title); }
    // Removes what this PC saved about a drive. The drive itself is never touched, and exported PDFs are kept.
    public void Forget(List<DriveCard> list, string what) {
        if (list.Count == 0 || list.Any(c => c.Busy)) return;
        if (!Msg.Ask(this, "This deletes the saved results and activity log for " + what + " on this PC. The drive itself is not touched, and any PDF you exported is kept.",
            list.Count == 1 ? "Remove this drive from the archive?" : "Remove " + list.Count + " drives from the archive?")) return;
        var failed = 0;
        foreach (var c in list) {
            foreach (var p in new[] { Path.Combine(root, "Results", c.Rec.Key + ".json"), Path.Combine(root, "Logs", c.Rec.Key + ".log") })
                try { if (File.Exists(p)) File.Delete(p); } catch { failed++; }
        }
        if (failed > 0) Msg.Info(this, "Some files could not be deleted. They may be open in another program.");
        Reload();
    }

    // Runs winget in a visible window, so any licence or source prompts are yours to answer
    const string SmartSite = "https://builds.smartmontools.org/";
    static string Winget { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"); } }
    // Opened through explorer, so the browser runs as the signed-in user and not as administrator
    void OpenLink(string url) {
        try { Process.Start(Explorer, url); } catch (Exception ex) { Msg.Info(this, "Could not open the browser: " + ex.Message + "\n\n" + url); }
    }
    void InstallSmartctl() {
        if (demo) { Msg.Info(this, "Demo mode: nothing is installed."); return; }
        // This app runs as administrator and that folder is writable by the user, so only Microsoft's own signed winget is run
        if (!Signed(Winget, "Microsoft Corporation")) {
            if (Msg.Ask(this, "Windows Package Manager (winget) is not on this PC, or is not the copy Microsoft signed, so it cannot install smartmontools for you.\n\n"
                + "You can install it by hand instead: download the Windows installer, accept the default folder, then come back and choose Refresh.\n\n"
                + "Open the smartmontools download page now?", "Install smartmontools by hand")) OpenLink(SmartSite);
            return;
        }
        if (!Msg.Ask(this, "This uses Windows Package Manager (winget) and needs internet access. A window will open so you can watch it.", "Install smartmontools?")) return;
        try {
            var p = Process.Start(new ProcessStartInfo(SystemExe("cmd.exe"), "/c \"\"" + Winget + "\" install -e --id smartmontools.smartmontools --source winget\" & pause") { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
            install.Enabled = false;
            var t = new Thread(delegate() {
                p.WaitForExit();
                BeginInvoke((Action)delegate {
                    install.Enabled = true;
                    if (Smartctl() != null) { ShowInstall(false); if (running == 0) Reload(); }
                    else if (Msg.Ask(this, "smartmontools still is not there. Open the download page so you can install it by hand?", "That did not work")) OpenLink(SmartSite);
                });
            });
            t.IsBackground = true; t.Start();
        } catch (Exception ex) { Msg.Info(this, "Could not start the install: " + ex.Message); }
    }

    List<DriveCard> Demo() {
        if (Demo_.Bare) return new List<DriveCard>();
        sub.Text = "Demo data\nnothing here is a real drive";
        var live = new List<DriveCard>();
        var d = new Disk { Number = 1, Model = "ST10000NE0008-2PL103", Serial = "DEMO0001", Size = 10000000000000L, Bus = 7 };
        var r = new Record { Key = "demo1", Model = d.Model, Serial = d.Serial, Tb = d.Tb, Size = d.Size, Link = "USB", Hours = 171, Temp = 52, Cycles = 7, Reallocated = 0, Pending = 0, Healthy = true, Rpm = 7200, FormFactor = "3.5 inches" };
        var card = new DriveCard(this, d, r); live.Add(card);
        card.Busy = true; card.Set("ERASING", "", 62);
        card.Progress("190 MB/s", "about 5 h 40 m left in this pass", Text_.Finish(DateTime.Now.AddHours(5.67)), "6.20 TB of 10.00 TB", 1);
        string[,] sample = { { "21:04:11", "Disk 1", "=== ERASING" }, { "21:04:11", "Disk 1", "Removing the partitions" }, { "21:04:19", "Disk 1", "Writing zeros" },
            { "22:31:02", "Disk 1", "Temperature 52 °C: running warm." }, { "19:50:07", "Disk 2", "=== FULL SMART TEST" }, { "21:12:44", "Disk 2", "Full SMART test: Passed" },
            { "21:13:02", "Disk 2", "=== ERASING" }, { "07:41:55", "Disk 2", "Reading back" },
            { "12:22:30", "Disk 2", "Read-back checked 12,000,138,625,024 bytes (12.00 TB): every one a zero" },
            { "12:22:30", "Disk 2", "Erase passed: every addressable sector written with zeros and read back" } };
        for (int i = 0; i < sample.GetLength(0); i++)
            Add(new Entry { Key = sample[i, 1] == "Disk 1" ? "demo1" : "demo-old-0", Time = sample[i, 0], Who = sample[i, 1], Text = sample[i, 2], Colour = sample[i, 2].Contains("Temperature") ? Theme.Amber : Theme.Fg });
        return live;
    }
    // Stand-in archive for demo mode
    List<DriveCard> DemoPast() {
        var old = new List<DriveCard>();
        object[,] rows = {
            { "WDC WD120EFGX-68", 12000000000000L, "DEMO0002", 4077L, 0, 0, "Passed", "Passed", 0 },
            { "WDC WD120EFGX-68", 12000000000000L, "DEMO0003", 4077L, 12, 0, "Passed", "Passed", 0 },
            { "ST10000NE0008-2PL103", 10000000000000L, "DEMO0004", 171L, 0, 0, "Passed", "Passed", 1 },
            { "ST8000VN004-2M2101", 8000000000000L, "DEMO0005", 19204L, 88, 6, "Failed", "Not run", 1 },
            { "WDC WD80EFZZ-68", 8000000000000L, "DEMO0006", 9120L, 0, 0, "Passed", "Passed", 7 } };
        for (int i = 0; i < rows.GetLength(0); i++) {
            var when = DateTime.Today.AddDays(-(int)rows[i, 8]);
            var r = new Record { Key = "demo-old-" + i, Model = (string)rows[i, 0], Serial = (string)rows[i, 2], Size = (long)rows[i, 1],
                Tb = (int)Math.Round((long)rows[i, 1] / 1e12), Hours = (long)rows[i, 3], Reallocated = (int)rows[i, 4], Pending = (int)rows[i, 5],
                Healthy = (string)rows[i, 6] != "Failed", TestType = "Full", TestResult = (string)rows[i, 6], TestDate = when.AddHours(9).ToString("d MMM yyyy HH:mm"),
                EraseResult = (string)rows[i, 7], Rpm = 7200, FormFactor = "3.5 inches", Cycles = 14 + i };
            if (r.Erased) { r.EraseDate = when.AddHours(12).ToString("d MMM yyyy HH:mm"); r.EraseTime = "15h 0" + i + "m"; r.Verified = (long)rows[i, 1] + 138625024L; r.HiddenChecked = true; }
            r.Link = "SATA"; r.Country = i == 0 ? "Thailand" : "";
            var disk = new Disk { Number = -1, Model = r.Model, Serial = r.Serial, Size = r.Size };
            old.Add(new DriveCard(this, disk, r, true) { Tag = r.Erased ? (object)when : null });
        }
        return old;
    }

    // Every job runs on its own thread, one per card
    void Job(DriveCard c, string name, Action work, bool real) {
        if (demo) { Msg.Info(this, "Demo mode: no drives are touched."); return; }
        if (c.Busy) return;
        c.Busy = true; c.Stop = false; c.Job = name; if (running++ == 0) Guard(true);
        c.Set(name, "Starting...", 0);
        var t = new Thread(delegate() {
            bool problem = false, stopped = false;
            try { if (real) Log(c, "=== " + name); work(); }
            catch (OperationCanceledException) { stopped = true; Log(c, name + " stopped by user"); }
            catch (Exception ex) { problem = true; Log(c, "ERROR: " + ex.Message); }
            BeginInvoke((Action)delegate {
                c.Busy = false; c.Unstoppable = false; c.Idle(); if (--running == 0) Guard(false);
                if (!real || stopped) return;
                bool bad = problem || c.Rec.TestResult == "Failed" || c.Rec.EraseResult == "Failed";
                Alert(bad);
                detail.Note.Pop(bad ? "Something went wrong" : name == "ERASING" ? "Erase finished" : name == "VERIFYING" ? "Drive is empty" : "Test finished",
                    bad ? c.Title + ": check the activity log"
                        : name == "ERASING" ? "Every sector zeroed and read back"
                        : name == "VERIFYING" ? "Every sector read back as zero" : c.Rec.TestType + " SMART test " + c.Rec.TestResult.ToLower(),
                    bad ? Theme.Red : Theme.Green, bad ? "warn" : "check");
            });
        });
        t.IsBackground = true; t.Start();
    }

    static string Smartctl() {
        // Program Files only: an elevated app must not run a smartctl.exe dropped next to it
        var path = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"smartmontools\bin\smartctl.exe");
        return File.Exists(path) ? path : null;
    }
    public static string Winget_ { get { return Winget; } }
    static string SystemExe(string name) { return Path.Combine(Environment.SystemDirectory, name); }
    // True only if Windows itself validates the file's Authenticode signature AND that signature is the named publisher's.
    // Reading the certificate alone is not enough: a tampered file can still carry a genuine certificate that no longer
    // matches its contents, so WinVerifyTrust is asked to check the signature against the bytes on disk.
    public static bool Signed(string path, string publisher) {
        try {
            if (!File.Exists(path)) return false;
            if (!Trusted(path)) return false;
            var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            return cert.Subject.IndexOf("O=" + publisher, StringComparison.OrdinalIgnoreCase) >= 0;
        } catch (Exception) { return false; }
    }
    // WINTRUST_FILE_INFO and WINTRUST_DATA, field for field in the order Windows declares them, so the
    // marshaller lays them out and aligns them itself rather than us computing offsets by hand.
    [StructLayout(LayoutKind.Sequential)] struct TrustFile {
        public uint Size; public IntPtr Window;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr KnownSubject;
    }
    [StructLayout(LayoutKind.Sequential)] struct TrustData {
        public uint Size; public IntPtr PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr Union;
        public uint StateAction; public IntPtr StateData;
        [MarshalAs(UnmanagedType.LPWStr)] public string Url;
        public uint ProvFlags, UiContext;
    }
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    // Asks Windows whether the file's Authenticode signature is valid for its current contents and chains to a
    // trusted root. Nothing is fetched from the network, and no dialog is ever shown. Any failure answers no,
    // which only means the Install button offers the manual download instead.
    static bool Trusted(string path) {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var file = new TrustFile { Size = (uint)Marshal.SizeOf(typeof(TrustFile)), Path = path };
        IntPtr pFile = Marshal.AllocHGlobal((int)file.Size);
        try {
            Marshal.StructureToPtr(file, pFile, false);
            var data = new TrustData {
                Size = (uint)Marshal.SizeOf(typeof(TrustData)),
                UiChoice = 2,        // WTD_UI_NONE: never put a dialog in front of the user
                RevocationChecks = 0,// WTD_REVOKE_NONE: the chain is still checked, nothing is fetched
                UnionChoice = 1,     // WTD_CHOICE_FILE
                Union = pFile,
                StateAction = 0,     // WTD_STATEACTION_IGNORE: one shot, Windows cleans up after itself
                ProvFlags = 0x00001000 | 0x00000010 // cache-only URL retrieval, and the stricter Safer policy
            };
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0;
        } catch (Exception) { return false; }
        finally { Marshal.DestroyStructure(pFile, typeof(TrustFile)); Marshal.FreeHGlobal(pFile); }
    }
    // Commands go in on standard input, so there is no script file for another program to alter
    static string DiskPart(params string[] commands) {
        using (var p = Process.Start(new ProcessStartInfo(SystemExe("diskpart.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })) {
            foreach (var line in commands) p.StandardInput.WriteLine(line);
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return output;
        }
    }
    // Two minutes is far longer than any healthy reply; a hung USB bridge must not freeze a job or the window for ever
    const int SmartWait = 120000;
    static int Run(string exe, string args, out string output, int timeout = SmartWait) {
        using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) {
            var reading = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { try { p.Kill(); } catch (Exception) { } throw new TimeoutException("smartctl did not answer."); }
            output = reading.Result; return p.ExitCode;
        }
    }
    // Tries the drive directly, then as a SATA disk behind a USB adapter
    static string SmartCall(int disk, string args, int timeout = SmartWait) {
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
        if (n == null || n.Why != "" || n.Serial != d.Serial || n.Model != d.Model || n.Size != d.Size) throw new Exception("This disk has changed or is locked. Click Refresh.");
    }

    public void SelfTest(DriveCard c, bool full) {
        string type = full ? "Full" : "Quick", stage = type.ToUpper() + " SMART TEST";
        Job(c, stage, delegate {
            Recheck(c.Disk); ReadSmart(c);
            c.Set(stage, "Asking the drive to test itself.", 0);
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
                if ((s.TestStatus.Value >> 4) == 15) { seen = true; c.Set(stage, "The drive is testing itself. Nothing is written or changed.", 100 - s.TestRemaining); continue; }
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
        if (Smartctl() == null || !prefs.Heat) return;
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

    // Smartctl warns about a Host Protected Area or Device Configuration Overlay, which hides sectors from Windows
    // The drive's own name, serial and firmware are left out of the search: a serial such as "WD-WCAHPA..." is not a hidden area
    public static string Hidden(string json) {
        var text = json;
        try {
            var all = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (all != null) {
                foreach (var key in new[] { "model_name", "model_family", "serial_number", "firmware_version", "wwn", "device", "vendor", "product", "revision" }) all.Remove(key);
                text = new JavaScriptSerializer().Serialize(all);
            }
        } catch (Exception) { } // not JSON: search it as it is
        foreach (var flag in new[] { "HPA", "Host Protected", "DCO", "Device Configuration Overlay" })
            if (text.IndexOf(flag, StringComparison.OrdinalIgnoreCase) >= 0) return flag.StartsWith("D") ? "DCO" : "HPA";
        return null;
    }
    // Asks the drive itself first. looked is true only when the drive answered, so "none" is never claimed without asking.
    public string HiddenArea(DriveCard c, out bool looked, out string why) {
        looked = false; why = "";
        if (demo) { looked = true; return null; }
        var found = Ata.HiddenArea(c.Disk.Number, out why);
        if (found != null) { looked = true; return found == "" ? null : found; }
        if (Smartctl() == null) return null;
        // Short timeout, because the confirmation dialog waits on this
        try { return Hidden(SmartCall(c.Disk.Number, "-i -j", 10000)); } catch (Exception) { return null; }
    }
    // Records what was found, or that nothing could be checked, and says so in the log
    void NoteHidden(DriveCard c) {
        bool looked; string why;
        var hidden = HiddenArea(c, out looked, out why);
        c.Rec.Hidden = hidden ?? ""; c.Rec.HiddenChecked = looked || hidden != null;
        if (hidden != null) Log(c, "WARNING: the drive reports a " + hidden + ", so some sectors are hidden from Windows and will not be erased");
        else if (!looked) Log(c, "Hidden areas not checked: " + why + ". This is normal over USB");
        else Log(c, "No hidden area: the drive shows Windows every sector it has");
    }
    // Reads the whole drive and proves every sector is still zero. Writes nothing.
    public void CheckEmpty(DriveCard c) {
        if (c == null) return;
        if (!demo && !Msg.Ask(this, "This reads every sector of " + c.Title + " and checks each one is zero. Nothing is written. It takes about as long as the read-back part of an erase.",
            "Check the drive is empty?")) return;
        Job(c, "VERIFYING", delegate {
            Recheck(c.Disk);
            var began = DateTime.Now; var shown = DateTime.MinValue;
            long covered;
            try {
                covered = Raw.Pass(c.Disk.Number, c.Disk.Size, Raw.Verify, () => c.Stop, (done, total) => {
                if ((DateTime.Now - shown).TotalMilliseconds < 700 && done != total) return;
                shown = DateTime.Now;
                double secs = Math.Max(1, (shown - began).TotalSeconds), rate = done / secs;
                var left = TimeSpan.FromSeconds((total - done) / Math.Max(1, rate));
                c.Set("VERIFYING", "", (int)(done * 100 / total));
                c.Progress((rate / 1e6).ToString("0") + " MB/s", "about " + Text_.Span(left) + " left",
                    Text_.Finish(DateTime.Now.Add(left)), Text_.Big(done) + " of " + Text_.Big(total), 2);
                });
            } catch (DataFound) {
                // Whatever was recorded before, this drive is not empty now
                bool was = c.Rec.Erased;
                c.Rec.Verified = 0; c.Rec.CheckedDate = "";
                if (was) { c.Rec.EraseResult = "Not run"; c.Rec.EraseDate = c.Rec.EraseTime = ""; }
                Save(c.Rec);
                if (was) Log(c, "Data was found, so this drive no longer counts as erased");
                throw;
            }
            c.Rec.Verified = covered; c.Rec.CheckedDate = DateTime.Now.ToString("d MMM yyyy HH:mm"); NoteHidden(c); Save(c.Rec);
            Log(c, "Checked " + covered.ToString("N0") + " bytes (" + Text_.Big(covered) + "): every one a zero, nothing was written");
        }, true);
    }

    public void Erase(DriveCard c) {
        if (c == null) return;
        string mode = demo ? Erasure.Clear : Choose(c);
        if (mode == "") return;
        int passes = mode == Erasure.Clear3 ? 3 : 1;
        c.Stages = mode == Erasure.Purge ? new[] { "Prepare", "Drive sanitise", "Read back" }
            : mode == Erasure.Clear3 ? new[] { "Prepare", "Pass 1 random", "Pass 2 random", "Pass 3 zeros", "Read back" }
            : new[] { "Prepare", "Write zeros", "Read back" };
        c.Unstoppable = mode == Erasure.Purge;
        Job(c, "ERASING", delegate {
            c.Progress("", "", "", "", 0);
            Recheck(c.Disk);
            if (Smartctl() != null) try { ReadSmart(c); } catch (DriveChanged) { throw; } catch (Exception ex) { Log(c, ex.Message); }
            NoteHidden(c);
            var start = DateTime.Now;
            c.Rec.EraseResult = "Failed"; c.Rec.EraseDate = start.ToString("d MMM yyyy HH:mm"); c.Rec.EraseTime = "";
            c.Rec.Verified = 0; c.Rec.CheckedDate = ""; // nothing from before this erase may vouch for it
            c.Rec.Passes = passes; c.Rec.Mode = mode; Save(c.Rec);
            if (mode == Erasure.Purge) {
                string why;
                if (!Ata.Supported(c.Disk.Number, out why)) throw new Exception("This drive cannot be sanitised here: " + why);
            }
            // Remove partitions first: Windows blocks raw writes inside mounted volumes
            Recheck(c.Disk);
            c.Set("ERASING", "Removing the partitions.", 0);
            var o = DiskPart("select disk " + c.Disk.Number, "attributes disk clear readonly", "clean", "exit");
            Thread.Sleep(3000); Recheck(c.Disk);
            var after = Query().Find(k => k.Number == c.Disk.Number);
            if (after == null || after.Partitions != 0) throw new Exception("Could not remove the partitions: " + o);
            if (mode == Erasure.Purge) {
                Log(c, "Asking the drive to sanitise itself (ATA SANITIZE OVERWRITE)");
                c.Set("ERASING", "", 0); c.Progress("", "", "", "", 1);
                Ata.Start(c.Disk.Number, 0);
                var began = DateTime.Now; int seen, silent = 0;
                Thread.Sleep(3000);
                while (true) {
                    int state = Ata.Status(c.Disk.Number, out seen);
                    if (state == Ata.Done) break;
                    if (state == Ata.Failed) throw new Exception("The drive reports the sanitise failed, and it may now refuse reads and writes. Try Drive sanitise once more. If that is refused too, destroy the drive.");
                    if (state == Ata.NoAnswer) {
                        // A minute of silence: give up watching, but the drive carries on regardless
                        if (++silent >= 12) throw new Exception("The drive stopped answering while it sanitised. Leave it powered on for a few hours, then run Check it is empty.");
                    } else {
                        silent = 0;
                        c.Set("ERASING", "", (int)(seen * 100L / 65536));
                        c.Progress("the drive is working on its own", "started " + began.ToString("HH:mm"), "it cannot be stopped", "", 1);
                    }
                    Thread.Sleep(5000);
                }
                Log(c, "The drive reports the sanitise finished without error");
            }
            for (int turn = mode == Erasure.Purge ? passes : 0; turn <= passes; turn++) {
                bool write = turn < passes;
                int fill = !write ? Raw.Verify : turn == passes - 1 ? Raw.Zeros : Raw.Random;
                var began = DateTime.Now; var shown = DateTime.MinValue; var checkedTemp = DateTime.MinValue;
                string what = !write ? "Reading back" : fill == Raw.Zeros ? "Writing zeros" + (passes > 1 ? " (pass " + (turn + 1) + " of " + passes + ")" : "")
                    : "Writing random data (pass " + (turn + 1) + " of " + passes + ")";
                Log(c, what);
                Recheck(c.Disk); // disk numbers can move if something is unplugged
                long covered = Raw.Pass(c.Disk.Number, c.Disk.Size, fill, () => c.Stop, (done, total) => {
                    if ((DateTime.Now - shown).TotalMilliseconds < 700 && done != total) return;
                    shown = DateTime.Now;
                    if ((shown - checkedTemp).TotalSeconds >= 60) { checkedTemp = shown; CheckTemperature(c); }
                    double secs = Math.Max(1, (shown - began).TotalSeconds), rate = done / secs;
                    var left = TimeSpan.FromSeconds((total - done) / Math.Max(1, rate));
                    c.Set(write ? "ERASING" : "VERIFYING", "", (int)(done * 100 / total));
                    c.Progress((rate / 1e6).ToString("0") + " MB/s", "about " + Text_.Span(left) + " left in this pass",
                        Text_.Finish(DateTime.Now.Add(left)), Text_.Big(done) + " of " + Text_.Big(total), turn + 1);
                });
                if (!write) { c.Rec.Verified = covered; Log(c, "Read-back checked " + covered.ToString("N0") + " bytes (" + Text_.Big(covered) + "): every one a zero"); }
            }
            c.Rec.EraseResult = "Passed"; c.Rec.EraseTime = (DateTime.Now - start).ToString(@"d\d\ hh\h\ mm\m"); Save(c.Rec);
            Log(c, "Erase passed: " + Erasure.Method(mode) + ", then read back as zeros");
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
        try { Pdf.Write(path, records, prefs.Who, prefs.Org); } catch (Exception ex) { Msg.Info(this, "Could not create the PDF: " + ex.Message); return; }
        if (demo) Msg.Info(this, "Saved " + path); else Process.Start(Explorer, "\"" + path + "\"");
    }
    public void Export(DriveCard c) { SavePdf("drive_" + c.Disk.Tb + "TB_" + Text_.Mask(c.Rec.Serial).Replace("*", ""), new[] { c.Rec }); }
    void ExportAll() {
        // A running job has no result yet, so leave that drive out rather than report it as failed
        var all = cards.Controls.OfType<DriveCard>().ToList();
        var done = all.Where(c => !c.Busy).Select(c => c.Rec).ToList();
        if (done.Count == 0) { Msg.Info(this, "There is nothing to report on yet."); return; }
        if (done.Count < all.Count) Msg.Info(this, "Drives with a job still running are left out of this report.");
        SavePdf("all-drives", done);
    }

    public void Listing(DriveCard c) {
        if (!demo && Smartctl() != null) try { ReadSmart(c); } catch (Exception ex) { Log(c, ex.Message); }
        c.Idle(); if (c.Rec.Tested) using (var w = ListingWindow(c.Rec)) w.ShowDialog(this);
    }

    // Writes the whole story down, then says so plainly, rather than disappearing
    static void Died(string path, Exception ex) {
        string note = "Drive Bosher stopped unexpectedly.";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + Text_.Tool
                + "  " + Environment.OSVersion.VersionString + "  CLR " + Environment.Version + Environment.NewLine
                + (ex == null ? "No detail was given." : ex.ToString()) + Environment.NewLine + Environment.NewLine);
            note += "\n\nWhat happened was written to:\n" + path + "\n\n" + (ex == null ? "" : ex.Message);
        } catch (Exception) { note += ex == null ? "" : "\n\n" + ex.Message; }
        try { Msg.Info(null, note, "Something went wrong"); } catch (Exception) { }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetDefaultDllDirectories(uint flags);

    [STAThread]
    static void Main(string[] args) {
        // Runs as administrator, often from Downloads: never load a DLL that someone left beside the exe
        try { SetDefaultDllDirectories(0x00000800); } catch (Exception) { } // LOAD_LIBRARY_SEARCH_SYSTEM32
        Application.EnableVisualStyles();
        var crashLog = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DriveBosher", "crash.log");
        Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { Died(crashLog, e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Died(crashLog, e.ExceptionObject as Exception); };
        Application.AddMessageFilter(new Wheels()); // the wheel scrolls whatever the pointer is over
        bool demo = args.Contains("--demo");
        Demo_.Bare = args.Contains("--demo-bare"); // no drive plugged in, to check the empty state
        if (args.Contains("--light")) Theme.Dark = false;
        Theme.Scale();
        Motion.Still = args.Contains("--still");
        float scale;
        foreach (var x in args) if (x.StartsWith("--scale=") && float.TryParse(x.Substring(8), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scale) && scale >= .5f && scale <= 4f) Theme.Rescale(scale);
        if (!demo && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true, Verb = "runas" }); }
            catch { Msg.Info(null, "Drive Bosher needs to run as administrator.", "Administrator needed"); }
            return;
        }
        bool first; using (var one = new Mutex(true, "Global\\DriveBosher", out first)) {
            if (!first) { Msg.Info(null, "Drive Bosher is already open.", "Already running"); return; }
            var main = new MainForm(demo);
            int pick;
            foreach (var x in args) if (x.StartsWith("--select=") && int.TryParse(x.Substring(9), out pick)) { var n = pick; main.Shown += delegate { main.BeginInvoke((Action)delegate { var list = main.cards.Controls.OfType<DriveCard>().ToList(); if (n >= 0 && n < list.Count) main.Pick(list[n]); }); }; }
            Func<int, DriveCard> nth = i => main.cards.Controls.OfType<DriveCard>().ElementAt(i);
            if (args.Contains("--demo-toast")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                main.Pick(nth(1));
                main.Detail_.Note.Pop("Erase finished", "Every sector zeroed and read back", Theme.Green, "check"); }); };
            if (args.Contains("--demo-settings")) main.Shown += delegate { main.BeginInvoke((Action)delegate { main.SettingsWindow(); }); };
            if (args.Contains("--demo-check")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                var w = main.CheckWindow(); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-help")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                var w = main.HelpWindow(); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-listing")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.ListingWindow(nth(1).Rec); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-health")) main.Shown += delegate { main.BeginInvoke((Action)delegate { var w = main.HealthWindow(nth(0)); w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            if (args.Contains("--demo-confirm") || args.Contains("--demo-welcome")) main.Shown += delegate { main.BeginInvoke((Action)delegate {
                Btn ok; Segment how; Form w;
                if (args.Contains("--demo-welcome")) w = main.WelcomeWindow();
                else {
                    var sheet = main.ConfirmWindow(nth(0), out ok, out how);
                    foreach (var a in args) if (a.StartsWith("--method=")) { int n; if (int.TryParse(a.Substring(9), out n)) how.Index = Math.Max(0, Math.Min(2, n)); }
                    w = sheet;
                }
                w.StartPosition = FormStartPosition.Manual; w.Location = new Point(0, 0); w.Show(); }); };
            Application.Run(main);
        }
    }
}
