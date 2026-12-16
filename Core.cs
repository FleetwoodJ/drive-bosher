// Drive Bosher: data, SMART, listing and report logic
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

public class Disk {
    public int Number; public string Model = "", Serial = "", Letters = "", Why = "";
    public long Size; public int Bus, Partitions;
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
    public string Key = "", Model = "", Serial = "", SmartSerial = "", FormFactor = "";
    public int Tb; public long Size; public long? Rpm;
    public string TestType = "", TestResult = "Not run", TestDate = "";
    public string EraseResult = "Not run", EraseDate = "", EraseTime = "";
    public bool? Healthy;
    public long Verified; // bytes confirmed to read back as zeros
    public long? HoursFirst, Hours, Cycles, Temp, Reallocated, Pending, Uncorrectable;

    // USB docks can report their own serial for every drive, so the drive's SMART serial is checked too
    public bool IsOtherDrive(Smart s) { return SmartSerial != "" && s.Serial != "" && s.Serial != SmartSerial; }
    public void ForgetResults() {
        TestType = ""; TestResult = "Not run"; TestDate = ""; EraseResult = "Not run"; EraseDate = ""; EraseTime = "";
        SmartSerial = ""; HoursFirst = null;
    }
    public void Apply(Smart s) {
        if (s.Model != "") Model = s.Model; if (s.Serial != "") Serial = SmartSerial = s.Serial;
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

    public static string Big(long b) {
        return b >= 1000L * 1000 * 1000 * 1000 ? (b / 1e12).ToString("0.00") + " TB"
            : b >= 1000L * 1000 * 1000 ? (b / 1e9).ToString("0.0") + " GB" : (b / 1e6).ToString("0") + " MB";
    }
    public static string Span(TimeSpan t) {
        return t.TotalDays >= 1 ? (int)t.TotalDays + " d " + t.Hours + " h" : t.TotalHours >= 1 ? (int)t.TotalHours + " h " + t.Minutes + " m" : Math.Max(1, (int)t.TotalMinutes) + " m";
    }
    public static string Finish(DateTime when) {
        var days = (when.Date - DateTime.Now.Date).TotalDays;
        return "finishes about " + when.ToString("HH:mm") + (days < 1 ? "" : days < 2 ? " tomorrow" : when.ToString(" on d MMM"));
    }

    // Hard drives are normally rated to 60-70 C; warn well before that
    public static int TempLevel(long? c) { return c >= 60 ? 2 : c >= 50 ? 1 : 0; }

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
}
