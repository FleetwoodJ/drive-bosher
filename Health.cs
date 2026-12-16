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
        var f = new Form { Text = "Health - " + title, ClientSize = new Size(880, 660), MinimumSize = new Size(700, 500), StartPosition = FormStartPosition.CenterParent, BackColor = Ui.Bg, ForeColor = Ui.Fg, Font = new Font("Segoe UI", 9f) };
        var head = new Panel { Dock = DockStyle.Top, Height = 290 };
        Color c = Status == "Good" ? Ui.Green : Status == "Caution" ? Ui.Amber : Status == "Bad" ? Ui.Red : Ui.Dim;
        head.Controls.Add(new Label { Text = title, Left = 16, Top = 10, AutoSize = true, Font = new Font("Segoe UI", 14f, FontStyle.Bold) });
        Action<string, string, int, Color> tile = (k, v, x, col) => {
            var p = new Panel { Left = x, Top = 46, Width = 200, Height = 62, BackColor = Ui.Card };
            p.Controls.Add(new Label { Text = k, Left = 10, Top = 6, AutoSize = true, ForeColor = Ui.Dim });
            p.Controls.Add(new Label { Text = v, Left = 10, Top = 27, AutoSize = true, ForeColor = col, Font = new Font("Segoe UI", 15f, FontStyle.Bold) });
            head.Controls.Add(p);
        };
        tile("Overall health status", Status, 16, c); tile("Temperature", Temp, 228, Ui.Fg);
        tile("Power on hours", Hours, 440, Ui.Fg); tile("Power on count", Cycles, 652, Ui.Fg);
        var masked = Text_.Mask(Serial);
        TextBox serialBox = null;
        Func<string, string, int, int, TextBox> field = (k, v, x, y) => {
            head.Controls.Add(new Label { Text = k, Left = x, Top = y, Width = 110, ForeColor = Ui.Dim });
            var t = new TextBox { Text = v, Left = x + 115, Top = y - 2, Width = 305, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Ui.Card, ForeColor = Ui.Fg };
            head.Controls.Add(t); return t;
        };
        field("Firmware", Firmware, 16, 124); serialBox = field("Serial number", masked, 16, 152);
        field("Interface", bus, 16, 180); field("Transfer mode", Speed, 16, 208); field("Drive letter", letters.Trim() == "" ? "None" : letters.Trim(), 16, 236);
        field("Standard", Standard, 444, 124); field("Features", Features, 444, 152); field("Total host reads", Reads, 444, 180);
        field("Total host writes", Writes, 444, 208); field("Rotation rate", Rotation, 444, 236);
        var show = new CheckBox { Text = "Show full serial number", Left = 131, Top = 262, AutoSize = true };
        show.CheckedChanged += delegate { serialBox.Text = show.Checked ? Serial : masked; };
        head.Controls.Add(show);
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BackColor = Ui.Card, ForeColor = Ui.Fg };
        string[] cols = { "Status", "ID", "Attribute", "Current", "Worst", "Threshold", "Raw value" }; int[] widths = { 70, 45, 320, 70, 70, 80, 150 };
        for (int i = 0; i < cols.Length; i++) list.Columns.Add(cols[i], widths[i]);
        foreach (var a in Attributes) {
            var it = new ListViewItem(a);
            if (a[0] != "Good") it.ForeColor = a[0] == "Bad" ? Ui.Red : Ui.Amber;
            list.Items.Add(it);
        }
        f.Controls.Add(list); f.Controls.Add(head); return f;
    }
}
