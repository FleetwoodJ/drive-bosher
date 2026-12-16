// Drive Bosher: warning, confirmation and listing windows
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

partial class MainForm {
    Sheet ConfirmWindow(DriveCard c, out Btn ok) {
        var d = c.Disk; string word = "ERASE " + (d.Serial.Length > 4 ? d.Serial.Substring(d.Serial.Length - 4) : d.Serial);
        var warn = new List<string>();
        if (d.Letters.Trim() != "") warn.Add("It has drive letters (" + d.Letters.Trim() + "), so it probably holds files.");
        else if (d.Partitions > 0) warn.Add("It has partitions, so it may hold data.");
        if (d.Bus != 7) warn.Add("Not a USB drive. Make sure it is not one of this PC's own disks.");
        if (c.Rec.Rpm == 0 || d.Bus == 17) warn.Add("Looks like an SSD. Overwriting cannot guarantee a full erase.");
        var hidden = HiddenArea(c);
        if (hidden != null) warn.Add("The drive reports a " + hidden + ". Sectors hidden from Windows will not be erased.");
        int w = warn.Count * 44;
        var f = new Sheet("Confirm full erase", 520, 396 + w);
        f.Heading("Erase this drive?", "Everything on it is destroyed. This cannot be undone.", Theme.Red, "erase");
        f.Controls.Add(new Plate(24, 94, 472, 80, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 12, Theme.Raised, Theme.Line);
            Theme.Text(g, "Disk " + d.Number + "   " + d.Model, 15, true, Theme.Fg, new Rectangle(Theme.U(16), Theme.U(14), p.Width - Theme.U(24), Theme.U(22)));
            Theme.Text(g, d.Tb + " TB     Serial " + d.Serial + "     " + d.Letters, 12.5f, false, Theme.Dim, new Rectangle(Theme.U(16), Theme.U(46), p.Width - Theme.U(24), Theme.U(20)));
        }));
        int y = 184;
        foreach (var line in warn) {
            var text = line;
            f.Controls.Add(new Plate(24, y, 472, 36, Theme.Surface, (g, p) => {
                Theme.Box(g, new RectangleF(0, 0, p.Width - 1, p.Height - 1), 10, Theme.Tint(Theme.Amber, Theme.Surface, .12));
                Icons.Draw(g, "warn", new RectangleF(Theme.U(12), Theme.U(10), Theme.U(16), Theme.U(16)), Theme.Amber);
                Theme.Text(g, text, 12.5f, false, Theme.Amber, new Rectangle(Theme.U(36), 0, p.Width - Theme.U(40), p.Height), TextFormatFlags.VerticalCenter);
            }));
            y += 44;
        }
        var backup = new Check("I have backed up anything I need from this drive") { Left = Theme.U(24), Top = Theme.U(y + 6) };
        f.Controls.Add(backup);
        f.Say("Type  " + word + "  to confirm", 24, y + 44, 472, 20, Theme.Dim);
        var t = new Field(24, y + 68, 472, 42); f.Controls.Add(t);
        var erase = new Btn("Erase drive", Kind.Danger, null, "erase") { DialogResult = DialogResult.OK, Enabled = false };
        erase.Width += Theme.U(4);
        var no = new Btn("Cancel") { DialogResult = DialogResult.Cancel };
        EventHandler check = delegate { erase.Enabled = backup.Checked && t.Box.Text.Trim() == word; };
        t.Box.TextChanged += check; backup.CheckedChanged += check;
        f.Footer(no, erase); f.CancelButton = no; ok = erase;
        return f;
    }
    bool Confirm(DriveCard c) { Btn ok; using (var f = ConfirmWindow(c, out ok)) return f.ShowDialog(this) == DialogResult.OK; }

    static Plate Listed(string title, Color dot, string[] lines, int top) {
        return new Plate(24, top, 512, 46 + lines.Length * 23, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 12, Theme.Raised, Theme.Line);
            Theme.Text(g, title, 13.5f, true, Theme.Fg, new Rectangle(Theme.U(16), Theme.U(12), p.Width - Theme.U(24), Theme.U(20)));
            using (var brush = new SolidBrush(dot))
                for (int i = 0; i < lines.Length; i++) {
                    g.FillEllipse(brush, Theme.U(19), Theme.U(45 + i * 23), Theme.U(6), Theme.U(6));
                    Theme.Text(g, lines[i], 12.5f, false, Theme.Fg, new Rectangle(Theme.U(33), Theme.U(39 + i * 23), p.Width - Theme.U(40), Theme.U(20)));
                }
        });
    }
    Sheet WelcomeWindow() {
        var f = new Sheet("Before you use Drive Bosher", 560, 528);
        f.Heading("This app permanently destroys data", "Read this before you start.", Theme.Red, "warn");
        f.Controls.Add(Listed("Before you start", Theme.Red, new[] { "A full erase cannot be undone or recovered.", "Unplug every drive you do not want to erase.", "Back up anything you need first.",
            "Only erase drives you own or have permission to erase.", "Do not unplug a drive or shut down the PC during a job." }, 94));
        f.Controls.Add(Listed("Prerequisites", Theme.Accent, new[] { "Windows 10 or 11, run as administrator", ".NET Framework 4.8 (included in current Windows)",
            "smartmontools, for SMART tests and health (there is an install button)", "Windows Package Manager and internet access, for that button" }, 267));
        var agree = new Check("I have read and understood these warnings") { Left = Theme.U(24), Top = Theme.U(423) };
        f.Controls.Add(agree);
        var go = new Btn("Continue", Kind.Primary) { DialogResult = DialogResult.OK, Enabled = false };
        var no = new Btn("Exit") { DialogResult = DialogResult.Cancel };
        agree.CheckedChanged += delegate { go.Enabled = agree.Checked; };
        f.Footer(no, go); f.CancelButton = no;
        return f;
    }
    // Shown once on each new install
    bool Welcome() {
        var flag = Path.Combine(root, "accepted-v1.txt");
        if (demo || File.Exists(flag)) return true;
        using (var f = WelcomeWindow()) if (f.ShowDialog(this) != DialogResult.OK) return false;
        File.WriteAllText(flag, DateTime.Now.ToString("s")); return true;
    }

    public Form ListingWindow(Record r) {
        var f = new Sheet("eBay listing", 660, 666);
        f.Heading("eBay listing", "Built from this drive's readings. Edit anything before you copy it.", Theme.Accent, "tag");
        var count = f.Say("Title", 24, 90, 612, 20, Theme.Dim);
        var title = new Field(24, 112, 612, 38); title.Box.MaxLength = 80;
        f.Say("Extras (included items, condition)", 24, 160, 612, 20, Theme.Dim);
        var extras = new Field(24, 182, 612, 54, true); extras.Box.ScrollBars = ScrollBars.None;
        f.Say("Description", 24, 246, 612, 20, Theme.Dim);
        var desc = new Field(24, 268, 612, 248, true);
        f.Say("Your price", 24, 526, 200, 20, Theme.Dim);
        var price = new Field(24, 548, 150, 40);
        foreach (var c in new Control[] { title, extras, desc, price }) f.Controls.Add(c);
        title.Box.TextChanged += delegate { count.Text = "Title  (" + title.Box.Text.Length + " of 80)"; };
        extras.Box.TextChanged += delegate { desc.Box.Text = Text_.Description(r, extras.Box.Text).Replace("\r\n", "\n").Replace("\n", Environment.NewLine); };
        title.Box.Text = Text_.Title(r); extras.Box.Text = "Comes in an anti-static (ESD) bag. Drive only: no cables, screws or box.";
        Action<string> copy = s => { try { if (s != "") Clipboard.SetText(s); } catch (Exception ex) { Msg.Info(f, "Could not copy: " + ex.Message); } };
        f.Footer(new Btn("Copy price", Kind.Secondary, delegate { copy(price.Box.Text); }),
            new Btn("Copy description", Kind.Secondary, delegate { copy(desc.Box.Text); }),
            new Btn("Copy title", Kind.Primary, delegate { copy(title.Box.Text); }));
        title.Box.Select(0, 0);
        return f;
    }
}
