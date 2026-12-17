// Drive Bosher: CrystalDiskInfo-style health view, read from smartctl -x -j
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public class Health {
    public string Status = "Unknown", Firmware = "", Serial = "", Speed = "", Standard = "", Features = "", Reads = "Not reported", Writes = "Not reported", Rotation = "-", Cycles = "-", Hours = "-", Temp = "-";
    public List<string[]> Attributes = new List<string[]>(); // flag, id, name, current, worst, threshold, raw

    static object Get(object o, params string[] path) {
        foreach (var p in path) { var d = o as IDictionary<string, object>; if (d == null || !d.TryGetValue(p, out o)) return null; }
        return o;
    }
    static IEnumerable<object> Items(object o) { var e = o as IEnumerable; return e == null ? new object[0] : e.Cast<object>(); }
    static long Num(object o) { return o == null ? 0 : Convert.ToInt64(o); }
    static string Bytes(long sectors, long size) { double b = (double)sectors * size; return b >= 1e12 ? (b / 1e12).ToString("0.00") + " TB" : (b / 1e9).ToString("0") + " GB"; }

    public static Health Parse(string json) {
        var j = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
        var h = new Health { Firmware = "" + Get(j, "firmware_version"), Serial = "" + Get(j, "serial_number"), Standard = "" + Get(j, "ata_version", "string") };
        var cur = "" + Get(j, "interface_speed", "current", "string"); var max = "" + Get(j, "interface_speed", "max", "string");
        h.Speed = cur == "" && max == "" ? "-" : "Current " + (cur == "" ? "-" : cur) + "  |  Max " + (max == "" ? "-" : max);
        var rpm = Get(j, "rotation_rate"); if (rpm != null) h.Rotation = Num(rpm) == 0 ? "SSD" : Num(rpm) + " RPM";
        if (Get(j, "power_cycle_count") != null) h.Cycles = Num(Get(j, "power_cycle_count")).ToString("N0");
        if (Get(j, "power_on_time", "hours") != null) h.Hours = Num(Get(j, "power_on_time", "hours")).ToString("N0") + " hours";
        if (Get(j, "temperature", "current") != null) h.Temp = Num(Get(j, "temperature", "current")) + " °C";
        var f = new List<string>();
        if (Get(j, "smart_support", "available") as bool? == true) f.Add("S.M.A.R.T.");
        if (Get(j, "ata_smart_data", "capabilities", "self_tests_supported") as bool? == true) f.Add("Self-test");
        if (Get(j, "ata_smart_data", "capabilities", "error_logging_supported") as bool? == true) f.Add("Error logging");
        if (Get(j, "ata_sct_capabilities") != null) f.Add("SCT");
        if (Get(j, "trim", "supported") as bool? == true) f.Add("TRIM");
        if (Get(j, "ata_apm", "enabled") as bool? == true) f.Add("APM");
        h.Features = f.Count == 0 ? "-" : string.Join(", ", f);

        bool bad = Get(j, "smart_status", "passed") as bool? == false, caution = false;
        long sector = Num(Get(j, "logical_block_size")); if (sector == 0) sector = 512;
        long? read = null, written = null;
        foreach (var a in Items(Get(j, "ata_smart_attributes", "table"))) {
            long id = Num(Get(a, "id")), value = Num(Get(a, "value")), thresh = Num(Get(a, "thresh")), raw = Num(Get(a, "raw", "value"));
            bool failing = thresh > 0 && value <= thresh, warn = (id == 5 || id == 197 || id == 198) && raw > 0;
            bad |= failing; caution |= warn;
            if (id == 241) written = raw; if (id == 242) read = raw;
            h.Attributes.Add(new[] { failing ? "Bad" : warn ? "Caution" : "Good", id.ToString("X2"), ("" + Get(a, "name")).Replace('_', ' '),
                value.ToString(), "" + Get(a, "worst"), thresh.ToString(), raw.ToString("X12") });
        }
        // The drive's own statistics log is more reliable than vendor attributes
        foreach (var page in Items(Get(j, "ata_device_statistics", "pages")))
            foreach (var row in Items(Get(page, "table"))) {
                var name = "" + Get(row, "name"); if (Get(row, "value") == null) continue;
                if (name == "Logical Sectors Written") written = Num(Get(row, "value"));
                if (name == "Logical Sectors Read") read = Num(Get(row, "value"));
            }
        if (read != null) h.Reads = Bytes(read.Value, sector);
        if (written != null) h.Writes = Bytes(written.Value, sector);
        if (Get(j, "smart_status", "passed") != null || h.Attributes.Count > 0) h.Status = bad ? "Bad" : caution ? "Caution" : "Good";
        return h;
    }

    public Form Window(string title, string bus, string letters) {
        var f = new Sheet("Health - " + title, 900, 752);
        Color c = Status == "Good" ? Theme.Green : Status == "Caution" ? Theme.Amber : Status == "Bad" ? Theme.Red : Theme.Dim;
        f.Heading(title, "Drive health, read from SMART", c, Status == "Good" ? "check" : Status == "Unknown" ? "drive" : "warn");
        Action<string, string, int, Color> tile = (k, v, x, col) => f.Controls.Add(new Plate(x, 90, 207, 68, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(.5f, .5f, p.Width - 1.5f, p.Height - 1.5f), 12, Theme.Raised, Theme.Line);
            Theme.Text(g, k.ToUpper(), 11, true, Theme.Dim, new Rectangle(Theme.U(12), Theme.U(11), p.Width - Theme.U(16), Theme.U(18)));
            Theme.Text(g, v, 21, true, col, new Rectangle(Theme.U(10), Theme.U(32), p.Width - Theme.U(14), Theme.U(30)));
        }));
        tile("Overall health", Status, 24, c); tile("Temperature", Temp, 239, Theme.Fg);
        tile("Power-on hours", Hours, 454, Theme.Fg); tile("Power-on count", Cycles, 669, Theme.Fg);
        var masked = Text_.Mask(Serial);
        Func<string, string, int, int, Label> field = (k, v, x, y) => {
            f.Say(k.ToUpper(), x, y, 120, 20, Theme.Dim, 11);
            return f.Say(v, x + 124, y, 300, 20);
        };
        field("Firmware", Firmware, 24, 172); var serial = field("Serial number", masked, 24, 198);
        field("Interface", bus, 24, 224); field("Transfer mode", Speed, 24, 250); field("Drive letter", letters.Trim() == "" ? "None" : letters.Trim(), 24, 276);
        field("Standard", Standard, 454, 172); field("Features", Features, 454, 198); field("Total host reads", Reads, 454, 224);
        field("Total host writes", Writes, 454, 250); field("Rotation rate", Rotation, 454, 276);
        var show = new Check("Show full serial number") { Left = Theme.U(24), Top = Theme.U(302) };
        show.CheckedChanged += delegate { serial.Text = show.Checked ? Serial : masked; };
        f.Controls.Add(show);

        string[] cols = { "STATUS", "ID", "ATTRIBUTE", "CURRENT", "WORST", "THRESHOLD", "RAW VALUE" };
        int[] at = { 16, 86, 136, 440, 526, 606, 700 };
        var rows = Attributes;
        var list = new ScrollList { RowHeight = Theme.U(25), Pad = Theme.U(4), BackColor = Theme.Surface };
        list.SetBounds(Theme.U(26), Theme.U(398), Theme.U(848), Theme.U(25) * 10 + Theme.U(8));
        list.Count = delegate { return rows.Count; };
        list.Row = delegate(Graphics g, int i, Rectangle r) {
            var a = rows[i];
            if (i % 2 == 1) Theme.Box(g, new RectangleF(Theme.U(4), r.Y, r.Width - Theme.U(8), r.Height), 6, Theme.Tint(Theme.Raised, Theme.Surface, .55));
            var mark = a[0] == "Bad" ? Theme.Red : a[0] == "Caution" ? Theme.Amber : Theme.Green;
            for (int k = 0; k < cols.Length; k++) {
                var box = new Rectangle(Theme.U(at[k]) - Theme.U(10), r.Y, Theme.U(k + 1 < at.Length ? at[k + 1] - at[k] : 150) - Theme.U(8), r.Height);
                Theme.Text(g, a[k], 12, k == 0, k == 0 ? mark : k == 2 ? Theme.Fg : Theme.Dim, box, TextFormatFlags.VerticalCenter);
            }
        };
        var frame = new Plate(24, 338, 852, 25 * 10 + 78, Theme.Surface, (g, p) => {
            Theme.Card(g, new Rectangle(0, 0, p.Width - 1, p.Height - 1), 14);
            Theme.Text(g, Theme.Spaced("SMART ATTRIBUTES"), 10.5f, true, Theme.Dim, new Rectangle(Theme.U(14), Theme.U(12), Theme.U(300), Theme.U(16)));
            for (int k = 0; k < cols.Length; k++)
                Theme.Text(g, cols[k], 11, false, Theme.Dim, new Rectangle(Theme.U(at[k]) - Theme.U(8), Theme.U(34), Theme.U(120), Theme.U(16)));
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, Theme.U(14), Theme.U(56), p.Width - Theme.U(14), Theme.U(56));
        });
        f.Controls.Add(list); f.Controls.Add(frame);
        list.BringToFront();
        var close = new Btn("Close", Kind.Primary) { DialogResult = DialogResult.OK };
        f.Footer(close); f.AcceptButton = close; f.CancelButton = close;
        return f;
    }
}
