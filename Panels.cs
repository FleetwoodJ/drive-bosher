// Drive Bosher: the drive list on the left and the detail view of the selected drive
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// One drive in the list. It also holds that drive's job state.
class DriveCard : Control {
    public Disk Disk; public Record Rec; public readonly MainForm App;
    public volatile bool Busy, Stop, Unstoppable;
    public readonly bool Archived;
    public string Job = "", Stage = "", Note = "", Rate = "", Left_ = "", Finish = "", Amount = "";
    public int Pct, Step = -1; // which of Stages is running
    public string[] Stages = { "Prepare", "Write zeros", "Read back" };
    readonly Tween hover, mark, bar;
    bool selected;
    public int Indent { set { Margin = new Padding(Theme.U(16) + value, 0, 0, Theme.U(4)); Width = Theme.U(248) - value; } }
    public bool Selected {
        get { return selected; }
        set { selected = value; mark.To(value ? 1 : 0); Invalidate(); }
    }

    public DriveCard(MainForm app, Disk d, Record r, bool archived = false) {
        App = app; Disk = d; Rec = r; Archived = archived; Size = Theme.Sz(248, 86); Margin = new Padding(Theme.U(16), 0, 0, Theme.U(4)); Cursor = Cursors.Hand; TabStop = true;
        hover = new Tween(this, 0, .3); mark = new Tween(this, 0, .3); bar = new Tween(this, 0, .18);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Idle();
    }
    public string Title { get { return (Text_.Name(Rec) == "" ? (Disk.Model == "" ? Rec.Model : Disk.Model) : Text_.Name(Rec)) + " " + (Disk.Tb > 0 ? Disk.Tb : Rec.Tb) + "TB"; } }
    public Color Colour {
        get {
            return Stage == "PASSED" ? (Verdict == Safety.Risk ? Theme.Red : Verdict == Safety.Unknown ? Theme.Amber : Theme.Green) : Stage == "FAILED" ? Theme.Red : Stage == "READY" || Stage == "ARCHIVED" ? Theme.Dim
                : Theme.Accent;
        }
    }
    // Once a drive has passed, its colour and badge follow the safety verdict, so a drive that
    // is not fully cleared never shows green
    public int Verdict { get { return Stage == "PASSED" ? Safety.Of(Rec) : Safety.No; } }
    public bool Caution { get { return Verdict == Safety.Risk || Verdict == Safety.Unknown; } }
    public string StageText {
        get {
            return Stage == "" ? "" : Caution ? Safety.Head(Rec) : Stage == "ERASING" ? Erasing : Stage == "VERIFYING" ? "Reading back" : Stage == "READING" ? "Reading SMART"
                : Stage.Contains("SMART") ? (Stage.StartsWith("FULL") ? "Full SMART test" : "Quick SMART test") : Stage[0] + Stage.Substring(1).ToLower();
        }
    }
    // Says what is really being written, so a random pass or the drive's own sanitise is not called zeros
    string Erasing {
        get {
            var now = Step >= 0 && Step < Stages.Length ? Stages[Step] : "";
            return now == "Prepare" ? "Preparing" : now.Contains("random") ? "Writing random data" : now == "Drive sanitise" ? "Sanitising" : "Writing zeros";
        }
    }
    public double Ring { get { return bar.Value; } }

    public void Set(string stage, string note, int percent) {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke((Action)delegate { Set(stage, note, percent); }); return; }
        Stage = stage; Note = note; Pct = Math.Max(0, Math.Min(100, percent));
        bar.To(Pct / 100.0); Invalidate(); App.Changed(this);
    }
    public void Progress(string rate, string left, string finish, string amount, int step) {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke((Action)delegate { Progress(rate, left, finish, amount, step); }); return; }
        Rate = rate; Left_ = left; Finish = finish; Amount = amount; Step = step; Invalidate(); App.Changed(this);
    }
    public void Idle() {
        if (InvokeRequired) { BeginInvoke((Action)Idle); return; }
        bool failed = Rec.TestResult == "Failed" || Rec.EraseResult == "Failed" || Rec.Healthy == false;
        Stage = failed ? "FAILED" : Rec.Tested && Rec.Erased ? "PASSED" : Archived ? "ARCHIVED" : "READY";
        Note = Archived ? "Not plugged in. " + (Rec.EraseDate != "" ? "Last erased " + Rec.EraseDate + "." : Rec.TestDate != "" ? "Last tested " + Rec.TestDate + "." : "No test or erase recorded.")
            : failed ? "Check the results below and the activity log." : Stage == "PASSED" ? "Tested, erased and read back in full." : "Run a test, or erase the drive.";
        Rate = Left_ = Finish = Amount = ""; Step = -1;
        Pct = Stage == "PASSED" ? 100 : 0; bar.To(Stage == "PASSED" ? 1 : 0);
        Invalidate(); App.Changed(this);
    }

    protected override void OnClick(EventArgs e) { Focus(); App.Pick(this); base.OnClick(e); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) App.Pick(this);
        if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) App.Step(this, e.KeyCode == Keys.Down ? 1 : -1);
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseEnter(EventArgs e) { hover.To(1); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover.To(0); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Theme.Side); var U = (Func<float, int>)Theme.U;
        double lit = Math.Max(mark.Value, hover.Value * .55);
        var face = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
        if (lit > .01) Theme.Box(g, face, 13, Theme.Tint(Theme.Raised, Theme.Side, lit), mark.Value > .05 ? Theme.Tint(Theme.Line, Theme.Side, mark.Value) : (Color?)null);
        // the selected drive is marked by a bar growing down the left edge
        if (mark.Value > .01) {
            int h = (int)(U(44) * mark.Value);
            Theme.Box(g, new RectangleF(0, (Height - h) / 2f, U(3), h), 2, Theme.Accent);
        }
        if (Focused && ShowFocusCues) using (var p = Theme.Round(new RectangleF(2, 2, Width - 5, Height - 5), U(11))) using (var pen = new Pen(Theme.Accent) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, p);
        var behind = Theme.Tint(Theme.Raised, Theme.Side, lit);
        Theme.Box(g, new RectangleF(U(14), U(18), U(38), U(38)), 11, Theme.Tint(Colour, behind, .15));
        Icons.Draw(g, "drive", new RectangleF(U(23), U(27), U(20), U(20)), Stage == "READY" ? Theme.Fg : Colour);
        int x = U(60), w = Width - x - U(10);
        Theme.Text(g, Title, 12.5f, true, Theme.Fg, new Rectangle(x, U(13), w, U(19)));
        Theme.Text(g, (Archived ? "Not connected" : "Disk " + Disk.Number) + "   " + Text_.Mask(Rec.Serial), 11.5f, false, Theme.Dim, new Rectangle(x, U(33), w, U(17)));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(Colour)) g.FillEllipse(b, x + U(2), U(58), U(7), U(7));
        Theme.Text(g, (Archived && Stage == "ARCHIVED" ? "Archived" : StageText).ToUpper() + (Busy ? "   " + Pct + "%" : ""), 10.5f, true, Colour, new Rectangle(x + U(13), U(53), w - U(13), U(17)));
        if (Busy) {
            Theme.Box(g, new RectangleF(x, U(74), w - U(4), U(4)), 2, Theme.Line);
            if (bar.Value > .003) Theme.Box(g, new RectangleF(x, U(74), Math.Max(U(4), (float)((w - U(4)) * bar.Value)), U(4)), 2, Colour);
        }
    }
}

class Detail : Panel {
    public DriveCard Card;
    public readonly Btn Quick, Full, Erase, Stop, Health, Report, Listing, ViewLog, Forget, Check;
    public readonly ScrollList Log; public readonly Toast Note = new Toast();
    readonly Tween ring;
    Rectangle hero, activity;
    int extra; // how far the top card grows so the verdict is never cut short
    readonly MainForm app;
    readonly ToolTip tip; Control said; // Windows shows no tooltip on a greyed-out button, so this pane says why instead

    public Detail(MainForm owner, ScrollList log) {
        app = owner; Log = log; DoubleBuffered = true; Dock = DockStyle.Fill; ResizeRedraw = true;
        ring = new Tween(this, 0, .14);
        Erase = new Btn("Full erase", Kind.Danger, delegate { app.Erase(Card); }, "erase");
        Quick = new Btn("Quick SMART test", Kind.Secondary, delegate { app.SelfTest(Card, false); }, "bolt");
        Full = new Btn("Full SMART test", Kind.Secondary, delegate { app.SelfTest(Card, true); }, "pulse");
        Stop = new Btn("Stop", Kind.Secondary, delegate {
            var c = Card; if (c == null) return;
            if (c.Unstoppable) { Msg.Info(app, "A drive sanitise runs inside the drive itself and cannot be called off. It carries on even if the PC is restarted, and the drive stays unusable until it finishes.", "This one cannot be stopped"); return; }
            var why = c.Job == "ERASING" ? "A stopped erase counts as failed."
                : c.Job == "VERIFYING" ? "Nothing has been written. The check ends with no result."
                : c.Job.Contains("SMART") ? "The drive is told to end its self-test, and the test is recorded as incomplete."
                : "Nothing on the drive is changed.";
            if (Msg.Ask(app, why, "Stop this job?")) c.Stop = true;
        }, "stop");
        Health = new Btn("Health details", Kind.Secondary, delegate { app.ShowHealth(Card); }, "heart");
        Report = new Btn("PDF report", Kind.Secondary, delegate { app.Export(Card); }, "file");
        Listing = new Btn("Write listing", Kind.Secondary, delegate { app.Listing(Card); }, "tag");
        ViewLog = new Btn("Open log", Kind.Secondary, delegate { app.OpenLog(Card); }, "list");
        Forget = new Btn("Remove from archive", Kind.Secondary, delegate { app.Forget(Card); }, "cross");
        Check = new Btn("Check it is empty", Kind.Secondary, delegate { app.CheckEmpty(Card); }, "check");
        foreach (var b in new[] { Erase, Quick, Full, Stop }) b.Behind = () => Theme.Surface;
        foreach (var b in new[] { Erase, Quick, Full, Stop, Health, Report, Listing, ViewLog, Forget, Check }) Controls.Add(b);
        tip = new ToolTip { AutoPopDelay = 15000, InitialDelay = 450, ReshowDelay = 200 };
        tip.SetToolTip(Quick, "Ask the drive to check itself, a couple of minutes. Nothing is written.");
        tip.SetToolTip(Full, "Ask the drive to read its whole surface. Hours. Nothing is written.");
        tip.SetToolTip(Erase, "Erase every sector with the method you pick, then read the whole drive back. Hours. Cannot be undone.");
        tip.SetToolTip(Stop, "Stop the job. A stopped erase counts as failed. A drive sanitise cannot be stopped.");
        tip.SetToolTip(Health, "Everything the drive reports about itself, attribute by attribute.");
        tip.SetToolTip(Check, "Read the whole drive and confirm every sector is still zero. Writes nothing.");
        tip.SetToolTip(Report, "A certificate of erasure for this drive, as a PDF.");
        tip.SetToolTip(Listing, "Build an eBay title and description from this drive's readings.");
        tip.SetToolTip(ViewLog, "Open the full activity log for this drive.");
        tip.SetToolTip(Forget, "Delete what this PC saved about this drive. The drive itself is not touched.");
        Controls.Add(log); Controls.Add(Note);
    }

    public void Show_(DriveCard card, bool sweep) {
        Card = card;
        if (sweep) { ring.Set(0); ring.To(card == null ? 0 : card.Ring); }
        Refresh_();
    }
    public void Refresh_() {
        var c = Card; bool has = c != null, busy = has && c.Busy, here = has && !c.Archived;
        foreach (var b in new[] { Erase, Quick, Full }) b.Visible = here && !busy;
        Stop.Visible = busy;
        Health.Visible = here; Check.Visible = here && !busy; Forget.Visible = has && c.Archived;
        foreach (var b in new[] { Report, Listing, ViewLog }) b.Visible = has;
        if (has) { Report.Enabled = !busy; Listing.Enabled = !busy && c.Rec.Tested; ring.To(c.Ring); }
        Arrange(); Invalidate();
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
    string WhyGrey(Control b) {
        var c = Card; if (c == null || !b.Visible || b.Enabled) return null;
        if (c.Busy) return "Wait for the job on this drive to finish.";
        if (b != Listing) return null;
        if (c.Rec.TestResult == "Failed" || c.Rec.Healthy == false) return "This drive failed its SMART check, so it is not offered for sale.";
        if (c.Rec.TestResult == "Passed" && c.Rec.Pending > 0) return "The test passed, but the drive reports pending sectors, so it is not offered for sale.";
        if (c.Rec.TestResult == "Passed") return "The test passed, but the drive's overall SMART health could not be read.";
        return "Run a SMART test first. A listing can be written once the drive has passed one and reports itself healthy.";
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        Control over = null;
        foreach (var b in new Control[] { Report, Listing }) if (b.Bounds.Contains(e.Location) && WhyGrey(b) != null) over = b;
        if (over == said) return;
        said = over;
        if (over == null) tip.Hide(this);
        else tip.Show(WhyGrey(over), this, over.Left, over.Bottom + Theme.U(6), 8000);
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); said = null; tip.Hide(this); }

    void Arrange() {
        if (Erase == null) return;
        var U = (Func<float, int>)Theme.U; int m = U(24), w = Width - 2 * m;
        extra = 0;
        var c = Card;
        if (c != null && !c.Busy && c.Rec.Erased) {
            int tw = w - U(226) - U(22) - U(24);
            int need = TextRenderer.MeasureText(Safety.Why(c.Rec), Theme.Font(11.5f), new Size(Math.Max(1, tw), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            extra = Math.Max(0, need - U(34));
        }
        hero = new Rectangle(m, U(92), w, U(248) + extra);
        int y = hero.Bottom - U(56), x = hero.X + U(226);
        foreach (var b in new[] { Erase, Quick, Full }) { b.Location = new Point(x, y); x += b.Width + U(8); }
        Stop.Location = new Point(hero.X + U(226), y);
        x = m; y = U(576) + extra;
        foreach (var b in new[] { Health, Check, Report, Listing, ViewLog, Forget }) { if (!b.Visible) continue; b.Location = new Point(x, y); x += b.Width + U(8); }
        int top = U(634) + extra, room = Height - top - U(24);
        activity = new Rectangle(m, top, w, Math.Max(0, room));
        Log.Visible = room > U(80) && Log.Count() > 0;
        int rows = Math.Max(0, (activity.Height - U(56)) / Math.Max(1, Log.RowHeight)); // whole rows only, so none is sliced
        Log.SetBounds(activity.X + U(16), activity.Y + U(44), activity.Width - U(28), rows * Log.RowHeight);
        Log.BackColor = Theme.Surface;
    }

    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; var U = (Func<float, int>)Theme.U; int m = U(24), w = Width - 2 * m;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (activity.Height > U(78)) {
            Theme.Card(g, activity);
            Theme.Text(g, Theme.Spaced("ACTIVITY"), 10.5f, true, Theme.Dim, new Rectangle(activity.X + U(16), activity.Y + U(16), U(240), U(16)));
            if (Card != null && !Log.Visible)
                Theme.Text(g, "Nothing yet. Tests and erases on this drive are listed here as they happen.", 12, false, Theme.Dim, new Rectangle(activity.X + U(18), activity.Y + U(46), activity.Width - U(36), U(20)));
        }
        var c = Card;
        if (c == null) { Empty(g, m, w); return; }
        var r = c.Rec;
        Theme.Text(g, c.Title, 25, true, Theme.Fg, new Rectangle(m - U(2), U(24), w - U(64), U(34)));
        var line = (c.Archived ? "Not connected" : "Disk " + c.Disk.Number) + "   ·   " + Text_.Mask(r.Serial) + "   ·   " + (c.Disk.Model == "" ? r.Model : c.Disk.Model) + (c.Disk.Letters.Trim() == "" ? "" : "   ·   " + c.Disk.Letters.Trim());
        Theme.Text(g, line, 12.5f, false, Theme.Dim, new Rectangle(m, U(60), w - U(64), U(20)));
        Hero(g, c);

        int gap = U(12), top = hero.Bottom + U(16), tile = (w - 3 * gap) / 4;
        int level = Text_.TempLevel(r.Temp);
        Tile(g, m, top, tile, "clock", "Power-on hours", Text_.V(r.Hours), Theme.Fg, false);
        Tile(g, m + tile + gap, top, tile, "temp", level == 2 ? "Temperature · hot" : level == 1 ? "Temperature · warm" : "Temperature",
            r.Temp == null ? "—" : r.Temp + " °C", level == 2 ? Theme.Red : level == 1 ? Theme.Amber : Theme.Fg, level > 0);
        Tile(g, m + 2 * (tile + gap), top, tile, "grid", "Reallocated sectors", Text_.V(r.Reallocated), r.Reallocated > 0 ? Theme.Amber : Theme.Fg, r.Reallocated > 0);
        Tile(g, m + 3 * (tile + gap), top, tile, "warn", "Pending sectors", Text_.V(r.Pending), r.Pending > 0 ? Theme.Amber : Theme.Fg, r.Pending > 0);

        int half = (w - gap) / 2, ry = top + U(116);
        Result(g, m, ry, half, "pulse", "SMART self-test", r.TestResult == "Not run" ? "Not run" : (r.TestType + " · " + r.TestResult).Trim(), r.TestDate, r.TestResult);
        Result(g, m + half + gap, ry, w - half - gap, "erase", "Full erase and read-back", r.EraseResult, r.EraseDate + (r.EraseTime == "" ? "" : "   ·   took " + r.EraseTime), r.EraseResult);
    }

    void Empty(Graphics g, int m, int w) {
        var U = (Func<float, int>)Theme.U;
        var box = new Rectangle(m, U(94), w, Math.Max(U(200), (activity.Height > U(78) ? activity.Y - U(16) : Height - U(24)) - U(94)));
        Theme.Card(g, box, 16, true);
        int cy = box.Y + box.Height / 2;
        Theme.Box(g, new RectangleF(box.X + w / 2f - U(38), cy - U(86), U(76), U(76)), 22, Theme.Raised);
        Icons.Draw(g, "plug", new RectangleF(box.X + w / 2f - U(21), cy - U(69), U(42), U(42)), Theme.Dim);
        Theme.Text(g, app.Archived > 0 ? "No drive plugged in" : "No drives to work on", 21, true, Theme.Fg, new Rectangle(box.X, cy, w, U(30)), TextFormatFlags.HorizontalCenter);
        Theme.Text(g, app.Archived > 0 ? "Plug a drive in and choose Refresh. The drives you have already done are under Archive."
            : "Plug a drive in, then choose Refresh. System, boot and in-use disks are never listed.",
            13, false, Theme.Dim, new Rectangle(box.X + U(40), cy + U(34), w - U(80), U(22)), TextFormatFlags.HorizontalCenter);
    }

    void Hero(Graphics g, DriveCard c) {
        var U = (Func<float, int>)Theme.U;
        Theme.Card(g, hero, 16, true);
        int d = U(152);
        var box = new RectangleF(hero.X + U(36), hero.Y + (hero.Height - d) / 2f, d, d);
        float thick = U(13);
        using (var track = new Pen(Theme.Raised, thick)) g.DrawEllipse(track, box);
        double v = c.Busy || c.Stage == "PASSED" || c.Stage == "FAILED" ? ring.Value : 0;
        if (v > .004) {
            float sweep = (float)(359.9 * v);
            using (var glow = new Pen(Color.FromArgb(38, c.Colour), thick * 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(glow, box, -90, sweep);
            using (var brush = new LinearGradientBrush(box, Theme.Tint(c.Colour, Theme.Accent2, .55), c.Colour, 35f))
            using (var pen = new Pen(brush, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, box, -90, sweep);
        }
        var inner = Rectangle.Round(box);
        if (c.Busy) {
            Theme.Text(g, (int)Math.Round(ring.Value * 100) + "%", 34, true, Theme.Fg, new Rectangle(inner.X, inner.Y + U(44), inner.Width, U(44)), TextFormatFlags.HorizontalCenter);
            Theme.Text(g, "complete", 11.5f, false, Theme.Dim, new Rectangle(inner.X, inner.Y + U(88), inner.Width, U(18)), TextFormatFlags.HorizontalCenter);
        } else {
            var icon = c.Caution ? "warn" : c.Stage == "PASSED" ? "check" : c.Stage == "FAILED" ? "cross" : "drive";
            Icons.Draw(g, icon, new RectangleF(box.X + U(50), box.Y + U(50), U(52), U(52)), c.Stage == "READY" ? Theme.Dim : c.Colour, 2.1f);
        }

        int x = hero.X + U(226), w = hero.Right - U(22) - x, y = hero.Y + U(28);
        var head = c.Busy ? (c.Stage == "VERIFYING" ? "Reading back" : c.StageText) : c.Caution ? "Erased" : c.Stage == "PASSED" ? "Passed" : c.Stage == "FAILED" ? "Failed" : c.Archived ? "Archived" : "Ready";
        Theme.Text(g, head.ToUpper(), 27, true, c.Stage == "READY" ? Theme.Fg : c.Colour, new Rectangle(x - U(2), y, w, U(36))); y += U(38);
        if (c.Busy && c.Rate != "") {
            Theme.Text(g, c.Rate + "   ·   " + c.Amount + "   ·   " + c.Left_, 13, false, Theme.Fg, new Rectangle(x, y, w, U(20))); y += U(21);
            Theme.Text(g, c.Finish, 12, false, Theme.Dim, new Rectangle(x, y, w, U(18)));
        } else {
            Theme.Text(g, c.Note, 13, false, Theme.Dim, new Rectangle(x, y, w, U(20))); y += U(22);
            Theme.Text(g, Facts(c), 12, false, Theme.Dim, new Rectangle(x, y, w, U(18)));
        }
        if (c.Step >= 0) Steps(g, x, hero.Y + U(112), Math.Min(w, U(96) * c.Stages.Length), c.Step, c.Stages);
        if (!c.Busy && c.Rec.Erased) {
            int level = Safety.Of(c.Rec), sy = hero.Y + U(140);
            var mood = level == Safety.Clean ? Theme.Green : level == Safety.Risk ? Theme.Red : Theme.Amber;
            Icons.Draw(g, level == Safety.Clean ? "shield" : "warn", new RectangleF(x, sy, U(17), U(17)), mood);
            Theme.Text(g, Safety.Head(c.Rec).ToUpper(), 14, true, mood, new Rectangle(x + U(24), sy - U(3), w - U(24), U(21)));
            Theme.Text(g, Safety.Why(c.Rec), 11.5f, false, Theme.Dim, new Rectangle(x + U(24), sy + U(19), w - U(24), U(34) + extra), TextFormatFlags.WordBreak);
        } else {
            int wy = hero.Bottom - U(56) - U(32);
            var warn = c.Busy ? "Do not unplug this drive or shut down the PC."
                : c.Archived ? "Saved results only. Plug this drive in to test or erase it."
                : "A full erase destroys everything on this drive, for good.";
            Icons.Draw(g, c.Archived ? "plug" : "warn", new RectangleF(x, wy, U(15), U(15)), c.Archived ? Theme.Dim : Theme.Red);
            Theme.Text(g, warn, 12, false, c.Archived ? Theme.Dim : Theme.Red, new Rectangle(x + U(21), wy - U(2), w - U(21), U(20)));
        }
    }

    static string Facts(DriveCard c) {
        var bits = new List<string> { (c.Disk.Tb > 0 ? c.Disk.Tb : c.Rec.Tb) + " TB" };
        if (c.Rec.Rpm > 0) bits.Add(c.Rec.Rpm + " RPM"); else if (c.Rec.Rpm == 0) bits.Add("Solid state");
        if (c.Rec.FormFactor != "") bits.Add(c.Rec.FormFactor);
        if (!c.Archived) bits.Add(c.Disk.Bus == 7 ? "USB" : c.Disk.Bus == 17 ? "NVMe" : c.Disk.Bus == 11 ? "SATA" : "Bus type " + c.Disk.Bus);
        if (c.Rec.Verified > 0) bits.Add("read back " + Text_.Big(c.Rec.Verified) + " of zeros");
        return string.Join("   ·   ", bits.ToArray());
    }

    static void Steps(Graphics g, int x, int y, int w, int step, string[] names) {
        var U = (Func<float, int>)Theme.U;
        int dot = U(17), span = (w - dot) / Math.Max(1, names.Length - 1);
        for (int i = 0; i < names.Length; i++) {
            int cx = x + dot / 2 + i * span, cy = y + dot / 2;
            if (i < names.Length - 1) {
                var done = i < step;
                using (var pen = new Pen(done ? Theme.Green : Theme.Line, U(2))) g.DrawLine(pen, cx + dot / 2 + U(3), cy, cx + span - dot / 2 - U(3), cy);
            }
            var r = new RectangleF(cx - dot / 2f, cy - dot / 2f, dot, dot);
            if (i < step) { Theme.Box(g, r, dot / 2f / Theme.K, Theme.Green); Icons.Draw(g, "check", new RectangleF(r.X + U(3), r.Y + U(3), dot - U(6), dot - U(6)), Theme.Surface, 2.6f); }
            else if (i == step) {
                using (var b = new SolidBrush(Color.FromArgb(55, Theme.Accent))) g.FillEllipse(b, r.X - U(3), r.Y - U(3), dot + U(6), dot + U(6));
                Theme.Box(g, r, dot / 2f / Theme.K, Theme.Accent);
            } else using (var pen = new Pen(Theme.Line, U(2))) g.DrawEllipse(pen, r.X + 1, r.Y + 1, dot - 2, dot - 2);
            var colour = i < step ? Theme.Green : i == step ? Theme.Fg : Theme.Dim;
            Theme.Text(g, names[i], 11, i == step, colour, new Rectangle(cx - span / 2, y + dot + U(5), span, U(16)), TextFormatFlags.HorizontalCenter);
        }
    }

    static void Tile(Graphics g, int x, int y, int w, string icon, string label, string value, Color colour, bool alert) {
        var U = (Func<float, int>)Theme.U; var r = new Rectangle(x, y, w, U(100));
        Theme.Card(g, r, 16);
        if (alert) Theme.Box(g, new RectangleF(x + .5f, y + .5f, w - 1.5f, U(100) - 1.5f), 16, Color.FromArgb(22, colour), colour);
        Icons.Draw(g, icon, new RectangleF(x + U(17), y + U(18), U(16), U(16)), alert ? colour : Theme.Dim, 1.8f);
        Theme.Text(g, label.ToUpper(), 11, true, alert ? colour : Theme.Dim, new Rectangle(x + U(39), y + U(17), w - U(44), U(18)));
        Theme.Text(g, value, 28, true, colour, new Rectangle(x + U(14), y + U(46), w - U(22), U(40)));
    }

    static void Result(Graphics g, int x, int y, int w, string icon, string label, string value, string when, string outcome) {
        var U = (Func<float, int>)Theme.U; var r = new Rectangle(x, y, w, U(88));
        var colour = outcome == "Passed" ? Theme.Green : outcome == "Failed" ? Theme.Red : outcome == "Not run" ? Theme.Dim : Theme.Amber;
        Theme.Card(g, r, 16);
        Theme.Box(g, new RectangleF(x + U(16), y + U(22), U(44), U(44)), 12, Theme.Tint(colour, Theme.Surface, .14));
        Icons.Draw(g, icon, new RectangleF(x + U(28), y + U(33), U(22), U(22)), colour);
        int tx = x + U(76);
        Theme.Text(g, label.ToUpper(), 11, true, Theme.Dim, new Rectangle(tx, y + U(14), w - U(88), U(18)));
        Theme.Text(g, value, 17, true, outcome == "Not run" ? Theme.Fg : colour, new Rectangle(tx - U(1), y + U(33), w - U(88), U(25)));
        Theme.Text(g, when.Trim() == "" ? "No date yet" : when, 11.5f, false, Theme.Dim, new Rectangle(tx, y + U(61), w - U(88), U(18)));
    }
}
