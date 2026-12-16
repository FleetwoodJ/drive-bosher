// Drive Bosher: data, SMART, listing and report logic
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

public class Disk {
    public int Number; public string Model = "", Serial = "", Letters = "", Why = "";
    public long Size; public int Bus;
    public int Tb { get { return (int)Math.Round(Size / 1e12); } }
}

public class Smart {
    public string Model = "", Serial = "", FormFactor = "";
    public bool? Healthy;
    public long? Hours, Cycles, Temp, Reallocated, Pending, Uncorrectable, Rpm;
    public int? TestStatus; public int TestRemaining;

    static object Get(object o, params string[] path) {
        foreach (var p in path) { var d = o as IDictionary<string, object>; if (d == null || !d.TryGetValue(p, out o)) return null; }
        return o;
    }
    static long? Num(object o) { return o == null ? (long?)null : Convert.ToInt64(o); }

    public static Smart Parse(string json) {
        var j = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
        var s = new Smart {
            Model = "" + Get(j, "model_name"), Serial = "" + Get(j, "serial_number"), FormFactor = "" + Get(j, "form_factor", "name"),
            Healthy = Get(j, "smart_status", "passed") as bool?, Hours = Num(Get(j, "power_on_time", "hours")),
            Cycles = Num(Get(j, "power_cycle_count")), Temp = Num(Get(j, "temperature", "current")), Rpm = Num(Get(j, "rotation_rate")) };
        var st = Num(Get(j, "ata_smart_data", "self_test", "status", "value"));
        if (st != null) s.TestStatus = (int)st;
        s.TestRemaining = (int)(Num(Get(j, "ata_smart_data", "self_test", "status", "remaining_percent")) ?? 0);
        var table = Get(j, "ata_smart_attributes", "table") as IEnumerable;
        if (table != null) foreach (var a in table) {
            var id = Num(Get(a, "id")); var raw = Num(Get(a, "raw", "value"));
            if (id == 5) s.Reallocated = raw; if (id == 197) s.Pending = raw; if (id == 187) s.Uncorrectable = raw;
        }
        return s;
    }
}

public class Record {
    public string Key = "", Model = "", Serial = "", FormFactor = "";
    public int Tb; public long Size; public long? Rpm;
    public string TestType = "", TestResult = "Not run", TestDate = "";
    public string EraseResult = "Not run", EraseDate = "", EraseTime = "";
    public bool? Healthy;
    public long? HoursFirst, Hours, Cycles, Temp, Reallocated, Pending, Uncorrectable;

    public void Apply(Smart s) {
        if (s.Model != "") Model = s.Model; if (s.Serial != "") Serial = s.Serial;
        if (s.FormFactor != "") FormFactor = s.FormFactor; if (s.Rpm != null) Rpm = s.Rpm;
        Healthy = s.Healthy; Hours = s.Hours; Cycles = s.Cycles; Temp = s.Temp;
        Reallocated = s.Reallocated; Pending = s.Pending; Uncorrectable = s.Uncorrectable;
        if (HoursFirst == null) HoursFirst = s.Hours;
    }
    public bool Tested { get { return TestResult == "Passed" && Healthy == true && (Pending ?? 0) == 0; } }
    public bool Erased { get { return EraseResult == "Passed"; } }
}

public static class Text_ {
    public static string Mask(string serial) { return serial.Length < 4 ? "****" : "****" + serial.Substring(serial.Length - 4); }
    public static string V(long? n) { return n == null ? "-" : n.Value.ToString("N0"); }

    public static string Name(Record r) {
        string m = r.Model.ToUpper();
        if (m.StartsWith("ST") && m.Contains("000NE")) return "Seagate IronWolf Pro";
        if (m.StartsWith("ST") && m.Contains("000VN")) return "Seagate IronWolf";
        if (m.Contains("EFGX") || m.Contains("EFBX") || m.Contains("EFZZ") || m.Contains("EFPX") || m.Contains("EFZX")) return "WD Red Plus";
        return "";
    }
    static string ModelCode(Record r) { return r.Model.Replace("WDC ", "").Split('-')[0].Trim(); }

    public static string Title(Record r) {
        string name = Name(r);
        var parts = new List<string> { name == "" ? r.Model : name, r.Tb + "TB", r.Rpm == 0 ? "SSD" : "Hard Drive" };
        if (name != "") parts.Add(ModelCode(r));
        if (r.FormFactor.StartsWith("3.5")) parts.Add("3.5\"");
        if (r.FormFactor.StartsWith("2.5")) parts.Add("2.5\"");
        parts.Add("SATA");
        if (r.Rpm > 0) parts.Add(r.Rpm + "RPM");
        if (r.Tested) parts.Add("Tested");
        var t = "";
        foreach (var p in parts) if ((t + " " + p).Trim().Length <= 80) t = (t + " " + p).Trim();
        return t;
    }

    public static string Description(Record r, string extras) {
        var b = new StringBuilder();
        var name = Name(r);
        b.AppendLine((name == "" ? r.Model : name + " " + r.Tb + "TB (" + ModelCode(r) + ")") + ".");
        b.AppendLine();
        if (r.Tested) b.AppendLine("Tested and working. " + r.TestType + " SMART test passed.");
        if (r.Erased) b.AppendLine("Fully erased: zeros written to every addressable sector and read back.");
        b.AppendLine();
        b.AppendLine("- Capacity: " + r.Tb + "TB");
        if (r.Rpm > 0) b.AppendLine("- Speed: " + r.Rpm + "RPM");
        b.AppendLine("- Power-on hours: " + V(r.Hours));
        b.AppendLine("- Power-on count: " + V(r.Cycles));
        b.AppendLine("- Reallocated sectors: " + V(r.Reallocated));
        b.AppendLine("- Pending sectors: " + V(r.Pending));
        b.AppendLine("- Reported uncorrectable errors: " + V(r.Uncorrectable));
        if (extras.Trim() != "") { b.AppendLine(); b.AppendLine(extras.Trim()); }
        return b.ToString();
    }

    static List<string[]> Rows(Record r) {
        return new List<string[]> {
            new[] { "SMART test", r.TestType + " " + r.TestResult }, new[] { "Test date", r.TestDate },
            new[] { "Full erase and read-back", r.EraseResult }, new[] { "Erase date", r.EraseDate }, new[] { "Erase duration", r.EraseTime },
            new[] { "SMART health", r.Healthy == null ? "-" : r.Healthy.Value ? "Passed" : "FAILED" },
            new[] { "Power-on hours", V(r.HoursFirst) + " at first reading, " + V(r.Hours) + " latest" },
            new[] { "Reallocated sectors", V(r.Reallocated) }, new[] { "Pending sectors", V(r.Pending) }, new[] { "Uncorrectable errors", V(r.Uncorrectable) } };
    }
    static string Esc(string s) { return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }

    public static string Html(Record r) {
        var b = new StringBuilder("<!doctype html><meta charset='utf-8'><title>Drive report</title><style>body{font-family:Segoe UI,sans-serif;margin:40px;color:#17202e}table{border-collapse:collapse;width:100%}td{padding:9px 0;border-bottom:1px solid #ddd}td+td{text-align:right;font-weight:600}</style>");
        b.Append("<h1>Drive Bosher report</h1><p>" + Esc(r.Model) + ", " + r.Tb + " TB, serial " + Esc(Mask(r.Serial)) + "</p><table>");
        foreach (var row in Rows(r)) b.Append("<tr><td>" + Esc(row[0]) + "</td><td>" + Esc(row[1]) + "</td></tr>");
        return b.Append("</table>").ToString();
    }

    public static void Png(Record r, string path) {
        using (var bmp = new Bitmap(1200, 900)) using (var g = Graphics.FromImage(bmp))
        using (var big = new Font("Segoe UI", 34, FontStyle.Bold, GraphicsUnit.Pixel)) using (var f = new Font("Segoe UI", 24, GraphicsUnit.Pixel)) {
            g.Clear(Color.White); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.DrawString((Name(r) == "" ? r.Model : Name(r) + " " + r.Tb + "TB"), big, Brushes.Black, 60, 50);
            g.DrawString(r.Model + "   serial " + Mask(r.Serial), f, Brushes.DimGray, 62, 105);
            int y = 190;
            foreach (var row in Rows(r)) {
                g.DrawString(row[0], f, Brushes.DimGray, 62, y);
                g.DrawString(row[1], f, Brushes.Black, new RectangleF(540, y, 600, 40), new StringFormat { Alignment = StringAlignment.Far });
                g.DrawLine(Pens.Gainsboro, 60, y + 46, 1140, y + 46); y += 64;
            }
            bmp.Save(path, ImageFormat.Png);
        }
    }

    static string Q(string s) { if (s.Length > 0 && "=+-@".IndexOf(s[0]) >= 0 && s != "-") s = "'" + s; return "\"" + s.Replace("\"", "\"\"") + "\""; }
    public static string Csv(IEnumerable<Record> records) {
        var b = new StringBuilder("Model,Serial,TB,SMART test,Test result,Erase result,Health,Hours,Reallocated,Pending,Uncorrectable\r\n");
        foreach (var r in records) b.Append(string.Join(",", new[] { r.Model, Mask(r.Serial), r.Tb.ToString(), r.TestType, r.TestResult, r.EraseResult,
            r.Healthy == null ? "-" : r.Healthy.Value ? "Passed" : "Failed", "" + r.Hours, "" + r.Reallocated, "" + r.Pending, "" + r.Uncorrectable }.Select(Q)) + "\r\n");
        return b.ToString();
    }
}
