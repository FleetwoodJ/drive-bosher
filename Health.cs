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
        var f = new Sheet("Health - " + title, 900, 690) { BackColor = Theme.Surface };
        Color c = Status == "Good" ? Theme.Green : Status == "Caution" ? Theme.Amber : Status == "Bad" ? Theme.Red : Theme.Dim;
        f.Heading(title, "Drive health, read from SMART", c, Status == "Good" ? "\u2713" : Status == "Unknown" ? "?" : "!");
        Action<string, string, int, Color> tile = (k, v, x, col) => {
            var p = new Panel { Left = x, Top = 90, Width = 207, Height = 66, BackColor = Theme.Surface };
            p.Paint += delegate(object s, PaintEventArgs e) {
                Theme.Box(e.Graphics, new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f), 10, Theme.Raised, Theme.Line);
                using (var small = Theme.Font(12)) TextRenderer.DrawText(e.Graphics, k, small, new Point(11, 9), Theme.Dim);
                using (var big = Theme.Font(21, true)) TextRenderer.DrawText(e.Graphics, v, big, new Point(9, 30), col);
            };
            f.Controls.Add(p);
        };
        tile("Overall health", Status, 24, c); tile("Temperature", Temp, 239, Theme.Fg);
        tile("Power on hours", Hours, 454, Theme.Fg); tile("Power on count", Cycles, 669, Theme.Fg);
        var masked = Text_.Mask(Serial);
        Func<string, string, int, int, Label> field = (k, v, x, y) => {
            f.Say(k, x, y, 120, 20, Theme.Dim);
            return f.Say(v, x + 124, y, 300, 20);
        };
        field("Firmware", Firmware, 24, 172); var serial = field("Serial number", masked, 24, 198);
        field("Interface", bus, 24, 224); field("Transfer mode", Speed, 24, 250); field("Drive letter", letters.Trim() == "" ? "None" : letters.Trim(), 24, 276);
        field("Standard", Standard, 454, 172); field("Features", Features, 454, 198); field("Total host reads", Reads, 454, 224);
        field("Total host writes", Writes, 454, 250); field("Rotation rate", Rotation, 454, 276);
        var show = new Check("Show full serial number") { Left = 24, Top = 302 };
        show.CheckedChanged += delegate { serial.Text = show.Checked ? Serial : masked; };
        f.Controls.Add(show);

        var grid = new DataGridView { Left = 24, Top = 338, Width = 852, Height = 328, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            EnableHeadersVisualStyles = false, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 32, BackgroundColor = Theme.Surface, GridColor = Theme.Line, MultiSelect = false };
        grid.RowTemplate.Height = 26;
        var cell = grid.DefaultCellStyle; cell.BackColor = cell.SelectionBackColor = Theme.Surface; cell.ForeColor = cell.SelectionForeColor = Theme.Fg; cell.Font = Theme.Font(12.5f);
        var header = grid.ColumnHeadersDefaultCellStyle; header.BackColor = header.SelectionBackColor = Theme.Raised; header.ForeColor = header.SelectionForeColor = Theme.Dim; header.Font = Theme.Font(12, true);
        string[] cols = { "Status", "ID", "Attribute", "Current", "Worst", "Threshold", "Raw value" }; int[] widths = { 80, 50, 300, 80, 70, 90, 160 };
        for (int i = 0; i < cols.Length; i++) grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = cols[i], Width = widths[i], SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (var a in Attributes) {
            var row = grid.Rows[grid.Rows.Add((object[])a)];
            var col = a[0] == "Bad" ? Theme.Red : a[0] == "Caution" ? Theme.Amber : Theme.Green;
            row.Cells[0].Style.ForeColor = row.Cells[0].Style.SelectionForeColor = col;
        }
        grid.HandleCreated += delegate { Theme.ScrollBars(grid); };
        grid.DataBindingComplete += delegate { grid.ClearSelection(); };
        f.Controls.Add(grid); return f;
    }
}
