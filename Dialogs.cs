// Drive Bosher: warning, confirmation and listing windows
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

partial class MainForm {
    Sheet ConfirmWindow(DriveCard c, out Btn ok) { Segment ignored; return ConfirmWindow(c, out ok, out ignored); }
    public Sheet ConfirmWindow(DriveCard c, out Btn ok, out Segment how) {
        var d = c.Disk; string word = "ERASE " + (d.Serial.Length > 4 ? d.Serial.Substring(d.Serial.Length - 4) : d.Serial);
        var warn = new List<string>();
        if (d.Letters.Trim() != "") warn.Add("It has drive letters (" + d.Letters.Trim() + "), so it probably holds files.");
        else if (d.Partitions > 0) warn.Add("It has partitions, so it may hold data.");
        if (d.Bus != 7) warn.Add("Not a USB drive. Make sure it is not one of this PC's own disks.");
        if (c.Rec.Rpm == 0 || d.Bus == 17) warn.Add("Looks like an SSD. Overwriting cannot guarantee a full erase.");
        bool looked; string why;
        var hidden = HiddenArea(c, out looked, out why);
        if (hidden != null) warn.Add("The drive reports a " + hidden + ". Sectors hidden from Windows will not be erased.");
        int w = warn.Count * 44;
        var f = new Sheet("Confirm full erase", 520, 636 + w);
        f.Heading("Erase this drive?", "Everything on it is destroyed. This cannot be undone.", Theme.Red, "erase");
        f.Controls.Add(new Plate(24, 94, 472, 80, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 12, Theme.Raised, Theme.Line);
            Theme.Text(g, "Disk " + d.Number + "   " + d.Model, 15, true, Theme.Fg, new Rectangle(Theme.U(16), Theme.U(14), p.Width - Theme.U(24), Theme.U(22)));
            Theme.Text(g, d.Tb + " TB     Serial " + Text_.Mask(d.Serial) + "     " + d.Letters, 12.5f, false, Theme.Dim, new Rectangle(Theme.U(16), Theme.U(46), p.Width - Theme.U(24), Theme.U(20)));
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
        f.Say(Theme.Spaced("ERASE METHOD"), 24, y + 2, 472, 18, Theme.Dim, 10.5f, true);
        var modes = Erasure.All;
        how = new Segment {
            Titles = new[] { Erasure.Short(modes[0]), Erasure.Short(modes[1]), Erasure.Short(modes[2]) },
            Notes = new[] { Erasure.Under(modes[0]), Erasure.Under(modes[1]), Erasure.Under(modes[2]) }
        };
        how.SetBounds(Theme.U(24), Theme.U(y + 24), Theme.U(472), Theme.U(56));
        f.Controls.Add(how);
        // Says in full what the chosen method does, before anything is typed
        var picked = how;
        long size = d.Size;
        f.Controls.Add(new Plate(24, y + 88, 472, 152, Theme.Surface, (g, p) => {
            var mode = modes[Math.Max(0, Math.Min(2, picked.Index))];
            bool risky = Erasure.Risky(mode);
            var mood = risky ? Theme.Amber : Theme.Accent;
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 12, Theme.Tint(mood, Theme.Surface, .09), Theme.Tint(mood, Theme.Line, .5));
            Icons.Draw(g, risky ? "warn" : "shield", new RectangleF(Theme.U(16), Theme.U(15), Theme.U(17), Theme.U(17)), mood);
            Theme.Text(g, Erasure.Title(mode), 11, true, mood, new Rectangle(Theme.U(42), Theme.U(14), p.Width - Theme.U(52), Theme.U(18)));
            Theme.Text(g, Erasure.What(mode), 12, false, Theme.Fg,
                new Rectangle(Theme.U(16), Theme.U(36), p.Width - Theme.U(30), Theme.U(36)), TextFormatFlags.WordBreak);
            var points = Erasure.Points(mode, size);
            for (int i = 0; i < points.Length; i++) {
                int ly = Theme.U(78 + i * 16);
                using (var dot = new SolidBrush(Theme.Dim)) g.FillEllipse(dot, Theme.U(19), ly + Theme.U(6), Theme.U(4), Theme.U(4));
                Theme.Text(g, points[i], 11.5f, false, Theme.Dim, new Rectangle(Theme.U(30), ly, p.Width - Theme.U(44), Theme.U(16)));
            }
        }));
        how.Picked += delegate { f.Invalidate(true); };
        y += 256;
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
    // "" means the user backed out
    string Choose(DriveCard c) {
        Btn ok; Segment how;
        using (var f = ConfirmWindow(c, out ok, out how))
            return f.ShowDialog(this) == DialogResult.OK ? Erasure.All[Math.Max(0, Math.Min(2, how.Index))] : "";
    }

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
        var f = new Sheet("Before you use Drive Bosher", 560, 560);
        f.Heading("This app permanently destroys data", "Read this before you start.", Theme.Red, "warn");
        f.Controls.Add(Listed("Before you start", Theme.Red, new[] { "A full erase cannot be undone or recovered.", "Unplug every drive you do not want to erase.", "Back up anything you need first.",
            "Only erase drives you own or have permission to erase.", "Do not unplug a drive or shut down the PC during a job.", "Drive Bosher comes with no warranty. You use it at your own risk." }, 94));
        f.Controls.Add(Listed("Prerequisites", Theme.Accent, new[] { "Windows 10 or 11, run as administrator", ".NET Framework 4.8 (included in current Windows)",
            "smartmontools, for the SMART tests and the health view", "Erasing works without it; there is a button that installs it" }, 290));
        var agree = new Check("I have read and understood these warnings") { Left = Theme.U(24), Top = Theme.U(446) };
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
        var f = new Sheet("eBay listing", 920, 852);
        f.Heading("eBay listing", "Built from this drive's readings. Edit anything before you copy it.", Theme.Accent, "tag");
        var count = f.Say("TITLE   (" + Text_.Title(r).Length + " of 80)", 24, 100, 400, 20, Theme.Dim, 11, true);
        var title = new Field(24, 122, 872, 42); title.Box.MaxLength = 80;
        f.Say("EXTRAS   (included items, condition)", 24, 176, 500, 20, Theme.Dim, 11, true);
        var extras = new Field(24, 198, 872, 48);
        f.Say(Theme.Spaced("DESCRIPTION"), 24, 262, 300, 20, Theme.Dim, 11, true);
        var desc = new Field(24, 284, 430, 342, true);
        desc.Box.ScrollBars = ScrollBars.Vertical; // the description runs past the box, so show that there is more
        f.Say(Theme.Spaced("ITEM SPECIFICS"), 466, 262, 300, 20, Theme.Dim, 11, true);
        foreach (var c in new Control[] { title, extras, desc }) f.Controls.Add(c);

        var rows = Text_.Specifics(r);
        f.Controls.Add(new Plate(466, 284, 430, 342, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 11, Theme.Raised, Theme.Line);
            for (int i = 0; i < rows.Count; i++) {
                int y = Theme.U(10 + i * 18);
                Theme.Text(g, rows[i][0], 11.5f, false, Theme.Dim, new Rectangle(Theme.U(14), y, Theme.U(185), Theme.U(18)));
                Theme.Text(g, rows[i][1] == "" ? "you fill this in" : rows[i][1], 11.5f, rows[i][1] != "",
                    rows[i][1] == "" ? Theme.Amber : Theme.Fg, new Rectangle(Theme.U(200), y, Theme.U(202), Theme.U(18)));
            }
        }));
        f.Controls.Add(new Plate(24, 642, 872, 54, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 11, Theme.Tint(Theme.Accent, Theme.Surface, .07), Theme.Line);
            Icons.Draw(g, "parcel", new RectangleF(Theme.U(16), Theme.U(18), Theme.U(18), Theme.U(18)), Theme.Accent);
            Theme.Text(g, Theme.Spaced("POSTAGE"), 10.5f, true, Theme.Dim, new Rectangle(Theme.U(44), Theme.U(10), Theme.U(400), Theme.U(18)));
            Theme.Text(g, Text_.Postage(r), 12.5f, true, Theme.Fg, new Rectangle(Theme.U(44), Theme.U(28), Theme.U(700), Theme.U(20)));
        }));

        f.Say("YOUR PRICE", 24, 708, 170, 20, Theme.Dim, 11, true);
        var price = new Field(24, 730, 160, 42); price.Box.Text = r.Price;
        f.Say("COUNTRY OF MANUFACTURE", 208, 708, 250, 20, Theme.Dim, 11, true);
        var country = new Field(208, 730, 240, 42); country.Box.Text = r.Country == "" ? Seen(r) : r.Country; country.Box.MaxLength = 40;
        f.Say("QUANTITY", 472, 708, 120, 20, Theme.Dim, 11, true);
        var many = new Field(472, 730, 80, 42); many.Box.Text = Math.Max(1, r.Quantity).ToString(); many.Box.MaxLength = 2;
        f.Controls.Add(price); f.Controls.Add(country); f.Controls.Add(many);
        var seen = Before(r);
        var hint = f.Say(seen, 568, 742, 328, 20, Theme.Dim, 11.5f);

        Action build = delegate {
            int n; r.Quantity = int.TryParse(many.Box.Text.Trim(), out n) && n >= 1 && n <= 20 ? n : 1;
            r.Country = country.Box.Text.Trim();
            decimal each;
            var money = price.Box.Text.Trim().TrimStart('£');
            hint.Text = r.Quantity > 1 && decimal.TryParse(money, out each)
                ? "All " + r.Quantity + " at that price: £" + (each * r.Quantity).ToString("0.00") : seen;
            rows = Text_.Specifics(r);
            desc.Box.Text = Text_.Description(r, extras.Box.Text).Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            f.Invalidate(true);
        };
        title.Box.TextChanged += delegate { count.Text = "TITLE   (" + title.Box.Text.Length + " of 80)"; };
        extras.Box.TextChanged += delegate { build(); };
        country.Box.TextChanged += delegate { build(); };
        many.Box.TextChanged += delegate { build(); };
        price.Box.TextChanged += delegate { build(); };
        title.Box.Text = Text_.Title(r);
        extras.Box.Text = r.Extras == "" ? "Comes in an anti-static (ESD) bag. Drive only: no cables, screws or box." : r.Extras;

        Action<string> copy = t => { try { if (t != "") Clipboard.SetText(t); } catch (Exception ex) { Msg.Info(f, "Could not copy: " + ex.Message); } };
        Func<string> specifics = delegate {
            var b = new StringBuilder();
            foreach (var row in rows) if (row[1] != "") b.AppendLine(row[0] + ": " + row[1]);
            return b.ToString();
        };
        f.Footer(new Btn("Copy price", Kind.Secondary, delegate { copy(price.Box.Text); }, "tag"),
            new Btn("Copy specifics", Kind.Secondary, delegate { copy(specifics()); }, "list"),
            new Btn("Copy description", Kind.Secondary, delegate { copy(desc.Box.Text); }, "file"),
            new Btn("Copy title", Kind.Primary, delegate { copy(title.Box.Text); }, "check"));
        f.FormClosed += delegate {
            int n;
            r.Price = price.Box.Text.Trim(); r.Country = country.Box.Text.Trim(); r.Extras = extras.Box.Text.Trim();
            r.Quantity = int.TryParse(many.Box.Text.Trim(), out n) && n >= 1 && n <= 20 ? n : 1;
            if (!demo) try { Save(r); } catch { }
        };
        title.Box.Select(0, 0);
        return f;
    }

    // What this model's country was last time, so it only has to be typed once
    string Seen(Record r) {
        foreach (var old in Saved()) if (old.Model == r.Model && old.Country != "") return old.Country;
        return "";
    }
    // What the last one of these was listed at
    string Before(Record r) {
        foreach (var old in Saved())
            if (old.Key != r.Key && old.Price != "" && old.Tb == r.Tb && Text_.Name(old) == Text_.Name(r) && Text_.Name(r) != "")
                return "You listed a " + Text_.Name(old) + " " + old.Tb + "TB at " + old.Price + (old.EraseDate == "" ? "" : " on " + old.EraseDate.Substring(0, Math.Min(6, old.EraseDate.Length)));
        return "";
    }
    // Saved records, newest first
    List<Record> Saved() {
        var all = new List<Record>();
        try {
            foreach (var file in new DirectoryInfo(Path.Combine(root, "Results")).GetFiles("*.json").OrderByDescending(x => x.LastWriteTime).Take(400)) {
                try { var old = new JavaScriptSerializer().Deserialize<Record>(File.ReadAllText(file.FullName)); if (old != null) all.Add(old); } catch { }
            }
        } catch { }
        return all;
    }
}

partial class MainForm {
    public void SettingsWindow() {
        var f = new Sheet("Settings", 520, 742);
        f.Heading("Settings", "These are remembered between sessions.", Theme.Accent, "gear");
        var sound = new Check("Play a sound when a job finishes") { Left = Theme.U(24), Top = Theme.U(104), Checked = prefs.Sound };
        var flash = new Check("Flash the taskbar button when a job finishes") { Left = Theme.U(24), Top = Theme.U(140), Checked = prefs.Flash };
        var hold = new Check("Stop Windows restarting while a job is running") { Left = Theme.U(24), Top = Theme.U(176), Checked = prefs.HoldRestart };
        var heat = new Check("Watch the temperature during an erase") { Left = Theme.U(24), Top = Theme.U(212), Checked = prefs.Heat };
        var updates = new Check("Tell me when a new version is out") { Left = Theme.U(24), Top = Theme.U(330), Checked = prefs.CheckUpdates };
        foreach (var c in new[] { sound, flash, hold, heat, updates }) f.Controls.Add(c);
        f.Say("WARM AT (°C)", 60, 248, 108, 18, Theme.Dim, 11, true);
        var warm = new Field(60, 268, 100, 38); warm.Box.Text = prefs.Warm.ToString();
        f.Say("HOT AT (°C)", 176, 248, 108, 18, Theme.Dim, 11, true);
        var hot = new Field(176, 268, 100, 38); hot.Box.Text = prefs.Hot.ToString();
        f.Controls.Add(warm); f.Controls.Add(hot);
        EventHandler usable = delegate { warm.Enabled = hot.Enabled = heat.Checked; };
        heat.CheckedChanged += usable; usable(null, null);
        var heading = f.Say("", 24, 384, 460, 20, Theme.Dim, 10.5f, true);
        var tone = new Palette { Index = prefs.Tone };
        tone.SetBounds(Theme.U(22), Theme.U(408), Theme.U(44) * Accents.Names.Length, Theme.U(44));
        f.Controls.Add(tone);
        Action name = delegate { heading.Text = Theme.Spaced("ACCENT COLOUR") + "      " + Accents.Names[tone.Index]; };
        name();
        tone.Picked += delegate { Theme.Tone = tone.Index; name(); Restyle(); f.Invalidate(true); };
        f.Say(Theme.Spaced("FOR THE CERTIFICATE"), 24, 476, 440, 20, Theme.Dim, 10.5f, true);
        f.Say("YOUR NAME", 24, 506, 240, 18, Theme.Dim, 11, true);
        var who = new Field(24, 526, 472, 40); who.Box.Text = prefs.Who; who.Box.MaxLength = 60;
        f.Say("ORGANISATION", 24, 578, 240, 18, Theme.Dim, 11, true);
        var org = new Field(24, 598, 472, 40); org.Box.Text = prefs.Org; org.Box.MaxLength = 60;
        f.Controls.Add(who); f.Controls.Add(org);
        f.Say("Printed on the certificate, with a line to sign.", 24, 648, 450, 22, Theme.Dim, 12);
        if (demo) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(0, 0); }
        var save = new Btn("Save", Kind.Primary) { DialogResult = DialogResult.OK };
        var cancel = new Btn("Cancel") { DialogResult = DialogResult.Cancel };
        f.Footer(cancel, save); f.CancelButton = cancel; f.AcceptButton = save;
        int was = prefs.Tone;
        using (f) {
            if (f.ShowDialog(this) != DialogResult.OK) { Theme.Tone = was; Restyle(); return; }
            int w, h;
            prefs.Sound = sound.Checked; prefs.Flash = flash.Checked; prefs.HoldRestart = hold.Checked; prefs.Heat = heat.Checked; prefs.CheckUpdates = updates.Checked;
            if (int.TryParse(warm.Box.Text.Trim(), out w) && w >= 30 && w <= 70) prefs.Warm = w;
            if (int.TryParse(hot.Box.Text.Trim(), out h) && h >= 35 && h <= 80 && h > prefs.Warm) prefs.Hot = h;
            prefs.Who = who.Box.Text.Trim(); prefs.Org = org.Box.Text.Trim(); prefs.Tone = tone.Index;
            Text_.Warm = prefs.Warm; Text_.Hot = prefs.Hot;
            if (!demo) prefs.Save();
            Changed(Current);
        }
    }

    static readonly string[,] HelpText = {
        { "Quick SMART test", "Asks the drive to check itself for a couple of minutes. Nothing is written or changed. A quick way to spot a drive that is already failing." },
        { "Full SMART test", "The same thing, but the drive reads its whole surface. Hours on a big drive. This is the test worth quoting in a listing." },
        { "Full erase", "Removes the partitions, erases the drive with the method you pick, then reads the whole drive back and checks every byte is zero. Hours. It cannot be undone." },
        { "Which erase method", "One pass of zeros is the right choice for a healthy hard drive. Three passes is no safer and takes twice as long, so use it only when a contract asks for it. Drive sanitise hands the job to the drive's own firmware, which also reaches sectors the drive has retired and areas hidden from Windows. It works over direct SATA, and over a USB adapter only if the adapter passes the command through: the app asks first and says if it will not. It cannot be stopped once started, and has not yet been tried on real hardware." },
        { "Check it is empty", "Reads the whole drive and confirms every sector is still zero. Writes nothing. Use it on a drive you erased weeks ago, or one another tool erased, before you let it go." },
        { "Health details", "Everything the drive reports about itself: temperature, hours, and every SMART attribute, like CrystalDiskInfo." },
        { "PDF report", "A one page certificate of what was done to this drive and what it reported. The serial number is printed in full here, and only here, so the drive can be identified. Export all makes one file for every drive, with a summary at the front." },
        { "Write listing", "Builds an eBay title and description from the drive's own readings. It stays greyed out until the drive has passed a SMART test and reports itself healthy." },
        { "Open log", "The full activity log for this drive, as a text file." },
        { "New versions", "When the app opens it asks GitHub whether a newer version has been released. If there is one, it says so next to the version number at the bottom left, and a click opens the download page. Nothing is downloaded or installed for you, and nothing about this PC or its drives is sent. Turn it off in Settings." },
        { "Drives in a USB dock", "Most docks pass SMART through, but some hide it or report the dock's own serial number, so the health view and the verdict may be missing. Erasing works either way. Drive sanitise and the hidden-area check work through a dock only if it passes the drive's own commands through. The app asks first. If the dock will not pass them on, Drive sanitise stops before anything is written and says why, and hidden areas are marked Not checked. A direct SATA connection always works." },
        { "Active and Archive", "Active is what is plugged in now. Archive is every drive you have worked on before, in folders by the day you erased it. Archived drives keep their report, listing and log." },
        { "Remove from archive", "Deletes what this PC saved about a drive: its results and its log. The drive is never touched, and PDFs you have already exported are kept." },
        { "Safe to pass on", "Shown once a drive has been erased. The read-back confirmed every sector is zero, and either the drive reports no retired sectors and no hidden area, or Drive sanitise reached those too. There is nowhere data could be hiding." },
        { "Not fully cleared", "The erase worked, but this drive has retired some sectors as bad, hides an area from Windows, or is an SSD, and it was overwritten rather than sanitised. Overwriting cannot reach those. If the drive held anything sensitive, destroy it rather than pass it on." },
        { "Cannot say for certain", "The erase worked, but the drive did not report how many sectors it has retired, so there is no way to rule them out. This usually means smartmontools is missing or the USB adapter hides SMART. Install smartmontools or connect the drive directly, choose Refresh, then run Check it is empty. It is also shown when an erased drive has been unplugged or switched off since, because it could have been used elsewhere: Check it is empty clears it." },
        { "If the drive held sensitive data", "Overwriting is the right method for a healthy hard drive and this app proves it worked. Overwriting cannot be trusted on an SSD at all: use Drive sanitise where the drive supports it. For a drive that is not fully cleared, or anything you cannot afford to get wrong, destroy the drive." } };

    public Sheet HelpWindow() {
        var f = new Sheet("What the buttons do", 620, 650);
        f.Heading("What the buttons do", "A plain English guide to every action.", Theme.Accent, "help");
        var lines = new List<KeyValuePair<bool, string>>();
        using (var g = CreateGraphics())
            for (int i = 0; i < HelpText.GetLength(0); i++) {
                lines.Add(new KeyValuePair<bool, string>(true, HelpText[i, 0]));
                foreach (var line in Wrap(g, HelpText[i, 1], Theme.U(528), 12.5f)) lines.Add(new KeyValuePair<bool, string>(false, line));
                lines.Add(new KeyValuePair<bool, string>(false, ""));
            }
        var list = new ScrollList { RowHeight = Theme.U(20), BackColor = Theme.Surface };
        list.SetBounds(Theme.U(26), Theme.U(116), Theme.U(568), Theme.U(20) * 22);
        list.Count = delegate { return lines.Count; };
        list.Row = delegate(Graphics g, int i, Rectangle r) {
            var row = lines[i];
            Theme.Text(g, row.Value, row.Key ? 13 : 12.5f, row.Key, row.Key ? Theme.Fg : Theme.Dim,
                new Rectangle(r.X + Theme.U(16), r.Y, r.Width - Theme.U(22), r.Height), TextFormatFlags.VerticalCenter);
        };
        var frame = new Plate(26, 104, 568, 20 * 23, Theme.Surface, (g, p) => Theme.Card(g, new Rectangle(0, 0, p.Width - 1, p.Height - 1), 14));
        f.Controls.Add(list); f.Controls.Add(frame); list.BringToFront();
        var ok = new Btn("Close", Kind.Primary) { DialogResult = DialogResult.OK };
        var check = new Btn("Check this PC", Kind.Secondary, delegate { using (var c = CheckWindow()) c.ShowDialog(this); }, "shield");
        f.Footer(check, ok); f.AcceptButton = ok; f.CancelButton = ok;
        return f;
    }
    // Breaks a paragraph into lines that fit the width
    static List<string> Wrap(Graphics g, string text, int width, float size) {
        var outp = new List<string>(); var line = "";
        foreach (var word in text.Split(' ')) {
            var next = line == "" ? word : line + " " + word;
            if (Theme.Width(g, next, size, false) <= width) { line = next; continue; }
            outp.Add(line); line = word;
        }
        if (line != "") outp.Add(line);
        return outp;
    }
}

partial class MainForm {
    // Everything the app depends on, checked in one go
    public Sheet CheckWindow() {
        var looks = demo
            ? new List<Look> { new Look("Windows", "Demo mode: nothing was really checked", 1) }
            : SelfCheck.Run(root, Smartctl());
        var f = new Sheet("Check this PC", 620, 184 + looks.Count * 46);
        f.Heading("Check this PC", "What the app needs, and whether this PC has it.", Theme.Accent, "shield");
        for (int i = 0; i < looks.Count; i++) {
            var look = looks[i];
            f.Controls.Add(new Plate(24, 104 + i * 46, 572, 40, Theme.Surface, (g, p) => {
                var mood = look.How == 0 ? Theme.Green : look.How == 1 ? Theme.Amber : Theme.Red;
                Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 10, Theme.Tint(mood, Theme.Surface, .07), Theme.Line);
                Icons.Draw(g, look.How == 0 ? "check" : look.How == 1 ? "warn" : "cross", new RectangleF(Theme.U(12), Theme.U(11), Theme.U(17), Theme.U(17)), mood, 2.2f);
                Theme.Text(g, look.What.ToUpper(), 11, true, Theme.Dim, new Rectangle(Theme.U(40), 0, Theme.U(150), p.Height), TextFormatFlags.VerticalCenter);
                Theme.Text(g, look.Found, 12.5f, false, Theme.Fg, new Rectangle(Theme.U(196), 0, p.Width - Theme.U(208), p.Height), TextFormatFlags.VerticalCenter);
            }));
        }
        var copy = new Btn("Copy report", Kind.Secondary, delegate {
            try { Clipboard.SetText(SelfCheck.AsText(looks)); Msg.Info(f, "Copied. Paste it wherever you need it."); }
            catch (Exception ex) { Msg.Info(f, "Could not copy: " + ex.Message); }
        }, "file");
        var ok = new Btn("Close", Kind.Primary) { DialogResult = DialogResult.OK };
        f.Footer(copy, ok); f.AcceptButton = ok; f.CancelButton = ok;
        return f;
    }
}
