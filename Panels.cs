// Drive Bosher: the drive list on the left and the detail view of the selected drive
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// One drive in the list. It also holds that drive's job state.
class DriveCard : Control {
    public Disk Disk; public Record Rec; public readonly MainForm App;
    public volatile bool Busy, Stop; public string Stage = "", Note = ""; public int Pct;
    bool selected, hover;
    public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

    public DriveCard(MainForm app, Disk d, Record r) {
        App = app; Disk = d; Rec = r; Size = Theme.Sz(256, 84); Margin = new Padding(Theme.U(14), 0, 0, Theme.U(6)); Cursor = Cursors.Hand; TabStop = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Idle();
    }
    public string Title { get { return (Text_.Name(Rec) == "" ? Disk.Model : Text_.Name(Rec)) + " " + Disk.Tb + "TB"; } }
    public Color Colour { get { return Stage == "PASSED" ? Theme.Green : Stage == "FAILED" ? Theme.Red : Stage == "READY" ? Theme.Dim : Stage.Contains("SMART") || Stage == "READING" ? Theme.Purple : Theme.Accent; } }
    public string StageText { get { return Stage == "" ? "" : Stage.Contains("SMART") ? (Stage.StartsWith("FULL") ? "Full SMART test" : "Quick SMART test") : Stage[0] + Stage.Substring(1).ToLower(); } }

    public void Set(string stage, string note, int percent) {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke((Action)delegate { Set(stage, note, percent); }); return; }
        Stage = stage; Note = note; Pct = Math.Max(0, Math.Min(100, percent)); Invalidate(); App.Changed(this);
    }
    public void Idle() {
        if (InvokeRequired) { BeginInvoke((Action)Idle); return; }
        bool failed = Rec.TestResult == "Failed" || Rec.EraseResult == "Failed" || Rec.Healthy == false;
        Stage = failed ? "FAILED" : Rec.Tested && Rec.Erased ? "PASSED" : "READY";
        Note = failed ? "Check the results below and the log." : Stage == "PASSED" ? "Tested, erased and read back." : "Choose a test, or erase the drive.";
        Pct = Stage == "PASSED" ? 100 : 0; Invalidate(); App.Changed(this);
    }

    protected override void OnClick(EventArgs e) { Focus(); App.Pick(this); base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) App.Pick(this); base.OnKeyDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Theme.Side); var U = (Func<float, int>)Theme.U;
        if (selected || hover) Theme.Box(g, new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), 12, selected ? Theme.Raised : Theme.Tint(Theme.Raised, Theme.Side, .5), selected ? Theme.Line : (Color?)null);
        if (Focused && ShowFocusCues) using (var p = Theme.Round(new RectangleF(2, 2, Width - 5, Height - 5), U(10))) using (var pen = new Pen(Theme.Accent)) g.DrawPath(pen, p);
        Theme.Box(g, new RectangleF(U(12), U(16), U(40), U(40)), 11, Theme.Tint(Colour, selected ? Theme.Raised : Theme.Side, .15));
        Icons.Draw(g, "drive", new RectangleF(U(21), U(25), U(22), U(22)), Stage == "READY" ? Theme.Fg : Colour);
        int x = U(62), w = Width - x - U(8);
        Theme.Text(g, Title, 13, true, Theme.Fg, new Rectangle(x, U(12), w, U(19)));
        Theme.Text(g, "Disk " + Disk.Number + "  ·  " + Text_.Mask(Rec.Serial), 11.5f, false, Theme.Dim, new Rectangle(x, U(32), w, U(17)));
        using (var b = new SolidBrush(Colour)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(b, x + U(2), U(57), U(7), U(7)); }
        Theme.Text(g, StageText + (Busy ? "  " + Pct + "%" : ""), 11.5f, true, Colour, new Rectangle(x + U(12), U(52), w - U(12), U(17)));
        if (Busy) {
            Theme.Box(g, new RectangleF(x, U(73), w - U(4), U(4)), 2, Theme.Line);
            if (Pct > 0) Theme.Box(g, new RectangleF(x, U(73), Math.Max(U(4), (w - U(4)) * Pct / 100f), U(4)), 2, Colour);
        }
    }
}

class Detail : Panel {
    public DriveCard Card; public readonly Btn Quick, Full, Erase, Stop, Health, Report, Listing, ViewLog; public readonly TextBox Log;
    Rectangle hero, activity;

    public Detail(MainForm app, TextBox log) {
        Log = log; DoubleBuffered = true; Dock = DockStyle.Fill; ResizeRedraw = true;
        Erase = new Btn("Full erase", Kind.Danger, delegate { app.Erase(Card); }, "erase");
        Quick = new Btn("Quick SMART test", Kind.Secondary, delegate { app.SelfTest(Card, false); }, "bolt");
        Full = new Btn("Full SMART test", Kind.Secondary, delegate { app.SelfTest(Card, true); }, "pulse");
        Stop = new Btn("Stop", Kind.Secondary, delegate { var c = Card; if (Msg.Ask(app, "A stopped erase counts as failed.", "Stop this job?")) c.Stop = true; }, "stop");
        foreach (var b in new[] { Erase, Quick, Full, Stop }) { b.Behind = () => Theme.Surface; Controls.Add(b); }
        Health = new Btn("Health details", Kind.Secondary, delegate { app.ShowHealth(Card); }, "heart");
        Report = new Btn("PDF report", Kind.Secondary, delegate { app.Export(Card); }, "file");
        Listing = new Btn("Write listing", Kind.Secondary, delegate { app.Listing(Card); }, "tag");
        ViewLog = new Btn("Open log", Kind.Secondary, delegate { app.OpenLog(Card); }, "list");
        foreach (var b in new[] { Health, Report, Listing, ViewLog }) Controls.Add(b);
        Controls.Add(log);
    }

    public void Update_() {
        var c = Card; bool has = c != null, busy = has && c.Busy;
        foreach (var b in new[] { Erase, Quick, Full }) b.Visible = has && !busy;
        Stop.Visible = busy;
        foreach (var b in new[] { Health, Report, Listing, ViewLog }) b.Visible = has;
        if (has) { Report.Enabled = !busy; Listing.Enabled = !busy && c.Rec.Tested; }
        Arrange(); Invalidate(true);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
    void Arrange() {
        if (Erase == null) return;
        var U = (Func<float, int>)Theme.U; int m = U(28), w = Width - 2 * m;
        hero = new Rectangle(m, U(92), w, U(204));
        int x = hero.X + U(208), y = hero.Bottom - U(62);
        foreach (var b in new[] { Erase, Quick, Full }) { b.Location = new Point(x, y); x += b.Width + U(10); }
        Stop.Location = new Point(hero.X + U(208), y);
        x = m; y = U(524);
        foreach (var b in new[] { Health, Report, Listing, ViewLog }) { b.Location = new Point(x, y); x += b.Width + U(10); }
        activity = new Rectangle(m, U(580), w, Math.Max(0, Height - U(580) - U(22)));
        Log.Visible = activity.Height > U(64);
        Log.SetBounds(activity.X + U(18), activity.Y + U(40), activity.Width - U(26), Math.Max(0, activity.Height - U(48)));
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e); var g = e.Graphics; var U = (Func<float, int>)Theme.U; int m = U(28), w = Width - 2 * m;
        if (activity.Height > U(64)) { Theme.Card(g, activity); Theme.Text(g, "Activity", 12.5f, true, Theme.Fg, new Rectangle(activity.X + U(18), activity.Y + U(13), U(200), U(20))); }
        var c = Card;
        if (c == null) {
            Theme.Card(g, new Rectangle(m, U(92), w, U(420)));
            Icons.Draw(g, "drive", new RectangleF(Width / 2f - U(32), U(220), U(64), U(64)), Theme.Dim);
            Theme.Text(g, "No drives to work on", 20, true, Theme.Fg, new Rectangle(m, U(304), w, U(30)), TextFormatFlags.HorizontalCenter);
            Theme.Text(g, "Plug in a drive, then choose Refresh. System and in-use disks are never listed.", 13, false, Theme.Dim, new Rectangle(m, U(338), w, U(22)), TextFormatFlags.HorizontalCenter);
            return;
        }
        var r = c.Rec;
        Theme.Text(g, c.Title, 25, true, Theme.Fg, new Rectangle(m - U(3), U(22), w - U(60), U(34)));
        Theme.Text(g, "Disk " + c.Disk.Number + "   ·   " + Text_.Mask(r.Serial) + "   ·   " + c.Disk.Model + (c.Disk.Letters.Trim() == "" ? "" : "   ·   " + c.Disk.Letters.Trim()), 12.5f, false, Theme.Dim, new Rectangle(m, U(58), w, U(20)));

        // Hero: a ring showing progress or the outcome
        Theme.Card(g, hero);
        var ring = new RectangleF(hero.X + U(34), hero.Y + U(32), U(140), U(140));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var track = new Pen(Theme.Raised, U(12))) g.DrawEllipse(track, ring);
        float sweep = c.Busy ? 3.6f * c.Pct : c.Stage == "READY" ? 0 : 360;
        if (sweep > 0) using (var arc = new Pen(c.Colour, U(12)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(arc, ring, -90, sweep);
        var inner = Rectangle.Round(ring);
        if (c.Busy) {
            Theme.Text(g, c.Pct + "%", 32, true, Theme.Fg, new Rectangle(inner.X, inner.Y + U(40), inner.Width, U(42)), TextFormatFlags.HorizontalCenter);
            Theme.Text(g, "complete", 12, false, Theme.Dim, new Rectangle(inner.X, inner.Y + U(84), inner.Width, U(20)), TextFormatFlags.HorizontalCenter);
        } else {
            var icon = c.Stage == "PASSED" ? "check" : c.Stage == "FAILED" ? "cross" : "drive";
            Icons.Draw(g, icon, new RectangleF(ring.X + U(44), ring.Y + U(44), U(52), U(52)), c.Stage == "READY" ? Theme.Dim : c.Colour);
        }
        int tx = hero.X + U(208), tw = hero.Right - tx - U(20);
        var head = c.Busy ? (c.Stage == "ERASING" ? "Writing zeros" : c.Stage == "VERIFYING" ? "Reading back" : c.StageText) : c.Stage == "PASSED" ? "Passed" : c.Stage == "FAILED" ? "Failed" : "Ready";
        Theme.Text(g, head, 27, true, c.Stage == "READY" ? Theme.Fg : c.Colour, new Rectangle(tx - U(3), hero.Y + U(34), tw, U(38)));
        Theme.Text(g, c.Note, 13.5f, false, Theme.Dim, new Rectangle(tx, hero.Y + U(76), tw, U(22)));
        Icons.Draw(g, "warn", new RectangleF(tx, hero.Y + U(108), U(15), U(15)), Theme.Red);
        Theme.Text(g, c.Busy ? "Do not unplug this drive or shut down the PC." : "Full erase permanently destroys everything on this drive.", 12, false, Theme.Red, new Rectangle(tx + U(20), hero.Y + U(106), tw - U(20), U(20)));

        // Readings
        int gap = U(12), top = U(308), tileW = (w - 3 * gap) / 4;
        int level = Text_.TempLevel(r.Temp);
        Tile(g, m, top, tileW, "clock", "Power-on hours", Text_.V(r.Hours), Theme.Fg, false);
        Tile(g, m + tileW + gap, top, tileW, "temp", level == 2 ? "Temperature: hot" : level == 1 ? "Temperature: warm" : "Temperature", r.Temp == null ? "-" : r.Temp + " °C", level == 2 ? Theme.Red : level == 1 ? Theme.Amber : Theme.Fg, level > 0);
        Tile(g, m + 2 * (tileW + gap), top, tileW, "grid", "Reallocated sectors", Text_.V(r.Reallocated), r.Reallocated > 0 ? Theme.Amber : Theme.Fg, r.Reallocated > 0);
        Tile(g, m + 3 * (tileW + gap), top, tileW, "warn", "Pending sectors", Text_.V(r.Pending), r.Pending > 0 ? Theme.Amber : Theme.Fg, r.Pending > 0);
        // Results
        int half = (w - gap) / 2;
        Result(g, m, U(420), half, "pulse", "SMART self-test", r.TestResult == "Not run" ? "Not run" : (r.TestType + " · " + r.TestResult).Trim(), r.TestDate, r.TestResult);
        Result(g, m + half + gap, U(420), w - half - gap, "erase", "Full erase and read-back", r.EraseResult, r.EraseDate + (r.EraseTime == "" ? "" : "  ·  took " + r.EraseTime), r.EraseResult);
    }
    static void Tile(Graphics g, int x, int y, int w, string icon, string label, string value, Color colour, bool alert) {
        var U = (Func<float, int>)Theme.U; var r = new Rectangle(x, y, w, U(100));
        Theme.Card(g, r, 14);
        if (alert) Theme.Box(g, new RectangleF(x + .5f, y + .5f, w - 1.5f, U(100) - 1.5f), 14, Color.FromArgb(24, colour), colour);
        Icons.Draw(g, icon, new RectangleF(x + U(16), y + U(17), U(17), U(17)), alert ? colour : Theme.Dim);
        Theme.Text(g, label, 12, false, alert ? colour : Theme.Dim, new Rectangle(x + U(39), y + U(16), w - U(44), U(20)));
        Theme.Text(g, value, 27, true, colour, new Rectangle(x + U(13), y + U(47), w - U(20), U(38)));
    }
    static void Result(Graphics g, int x, int y, int w, string icon, string label, string value, string when, string outcome) {
        var U = (Func<float, int>)Theme.U; var r = new Rectangle(x, y, w, U(88));
        var colour = outcome == "Passed" ? Theme.Green : outcome == "Failed" ? Theme.Red : outcome == "Not run" ? Theme.Dim : Theme.Amber;
        Theme.Card(g, r, 14);
        Theme.Box(g, new RectangleF(x + U(16), y + U(22), U(44), U(44)), 12, Theme.Tint(colour, Theme.Surface, .15));
        Icons.Draw(g, icon, new RectangleF(x + U(27), y + U(33), U(22), U(22)), colour);
        int tx = x + U(74);
        Theme.Text(g, label, 12, false, Theme.Dim, new Rectangle(tx, y + U(13), w - U(84), U(18)));
        Theme.Text(g, value, 17, true, outcome == "Not run" ? Theme.Fg : colour, new Rectangle(tx - U(2), y + U(33), w - U(84), U(25)));
        Theme.Text(g, when == "" ? "No date yet" : when, 11.5f, false, Theme.Dim, new Rectangle(tx, y + U(62), w - U(84), U(18)));
    }
}
