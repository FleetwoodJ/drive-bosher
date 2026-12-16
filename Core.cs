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
    public string Hidden = "", CheckedDate = "", Link = "", Price = "", Country = "", Extras = "";
    public int Passes;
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

// Whether everything that was ever on the drive has really gone.
// Overwriting reaches every sector Windows can address. It cannot reach a sector the drive has
// retired as bad, or an area hidden from Windows, so those are checked separately.
public static class Safety {
    public const int No = 0, Risk = 1, Clean = 2, Unknown = 3;

    public static int Of(Record r) {
        if (!r.Erased) return No;
        if (r.Hidden != "") return Risk;
        if (r.Reallocated == null && r.Healthy == null) return Unknown;
        if ((r.Reallocated ?? 0) > 0 || (r.Pending ?? 0) > 0) return Risk;
        return Clean;
    }
    public static string Head(Record r) {
        switch (Of(r)) {
            case Clean: return "Safe to pass on";
            case Risk: return "Not fully cleared";
            case Unknown: return "Cannot say for certain";
            default: return r.EraseResult == "Failed" ? "Not erased: the erase failed" : "Not erased yet";
        }
    }
    public static string Why(Record r) {
        switch (Of(r)) {
            case Clean:
                return "Every sector that has ever held data was overwritten with zeros and read back. The drive reports no retired sectors and no hidden area, so nothing was left behind.";
            case Risk:
                if (r.Hidden != "") return "The drive reports a " + r.Hidden + ", an area hidden from Windows that overwriting cannot reach. If this drive held anything sensitive, destroy it instead of passing it on.";
                return "This drive has retired " + Text_.V((r.Reallocated ?? 0) + (r.Pending ?? 0)) + " sector(s) as bad. Overwriting cannot reach a retired sector, so old data may still sit there. If this drive held anything sensitive, destroy it instead of passing it on.";
            case Unknown:
                return "The erase passed, but without SMART data there is no way to check whether this drive has retired any sectors. Install smartmontools and press Refresh drives, then run Check it is empty.";
            default:
                return "Until the drive has been erased and read back, assume everything that was on it is still there.";
        }
    }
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

    // Hard drives are normally rated to 60-70 C, so the warnings start well before that
    public static int Warm = 50, Hot = 60;
    public static int TempLevel(long? c) { return c >= Hot ? 2 : c >= Warm ? 1 : 0; }

    public const string Tool = "Drive Bosher 1.0";
    public static string Maker(string model) {
        var m = model.ToUpper();
        if (m.StartsWith("WDC") || m.StartsWith("WD")) return "Western Digital";
        if (m.StartsWith("ST")) return "Seagate";
        if (m.StartsWith("HGST") || m.StartsWith("HUH") || m.StartsWith("HUS")) return "HGST";
        if (m.StartsWith("TOSHIBA") || m.StartsWith("MG") || m.StartsWith("MD")) return "Toshiba";
        if (m.StartsWith("SAMSUNG") || m.StartsWith("MZ")) return "Samsung";
        if (m.Contains("CRUCIAL") || m.StartsWith("CT")) return "Crucial";
        return "Not stated by the drive";
    }
    public static string Kind(Record r) { return r.Rpm == null ? "Not stated" : r.Rpm == 0 ? "Solid state drive (SSD)" : "Hard disk drive (HDD)"; }
    public static string Bus(int bus) { return bus == 7 ? "USB" : bus == 11 ? "SATA" : bus == 17 ? "NVMe" : bus == 8 ? "RAID" : bus == 10 ? "SAS" : "Bus type " + bus; }

    // Hours mean little to a buyer; time does
    public static string Life(long? h) {
        if (h == null) return "";
        double days = h.Value / 24.0;
        if (days < 2) return "about " + h.Value + " hours";
        if (days < 45) return "about " + (int)Math.Round(days) + " days";
        if (days < 400) return "about " + (int)Math.Round(days / 30.4) + " months";
        return "about " + (days / 365.25).ToString("0.#") + " years";
    }
    // Only claimed for the families known to be CMR. Never guessed: WD Red EFAX drives are SMR.
    public static bool Cmr(Record r) {
        var m = r.Model.ToUpper();
        if (m.Contains("EFAX")) return false;
        return Name(r) != "";
    }
    public static bool Nas(Record r) { return Name(r) != ""; }
    // Cache size is not in SMART, so only models that are known get a figure
    public static string Cache(Record r) {
        var m = r.Model.ToUpper().Replace("WDC ", "").Replace(" ", "");
        string[,] known = { { "WD120EFGX", "256 MB" }, { "WD140EFGX", "512 MB" }, { "WD80EFZZ", "256 MB" }, { "WD80EFBX", "256 MB" },
            { "WD60EFZX", "128 MB" }, { "WD40EFZX", "128 MB" }, { "WD101EFBX", "256 MB" }, { "WD60EFPX", "256 MB" }, { "WD80EFPX", "256 MB" },
            { "ST10000NE0008", "256 MB" }, { "ST12000NE0008", "256 MB" }, { "ST8000NE001", "256 MB" }, { "ST8000VN004", "256 MB" },
            { "ST12000VN0008", "256 MB" }, { "ST4000VN008", "64 MB" }, { "ST6000VN001", "256 MB" }, { "ST10000VN000", "256 MB" } };
        for (int i = 0; i < known.GetLength(0); i++) if (m.StartsWith(known[i, 0])) return known[i, 1];
        return "";
    }
    public static string Postage(Record r) {
        var one = r.FormFactor.StartsWith("2.5") ? "Large letter, under 750 g" : "Small parcel, under 1 kg";
        return one + "  ·  buyer pays" + (r.FormFactor.StartsWith("2.5") ? "" : "  ·  two in one box: up to 2 kg");
    }
    // Everything eBay asks for in Item specifics, in its own words
    public static List<string[]> Specifics(Record r) {
        var model = ModelCode(r);
        var list = new List<string[]> {
            new[] { "Brand", Maker(r.Model) == "Not stated by the drive" ? "" : Maker(r.Model) },
            new[] { "Model", model },
            new[] { "MPN", r.Model.Replace("WDC ", "").Trim() },
            new[] { "Storage Capacity", r.Tb + " TB" },
            new[] { "Drive Type", r.Rpm == 0 ? "Internal Solid State Drive (SSD)" : "Internal Hard Disk Drive (HDD)" },
            new[] { "Interface", r.Link == "SATA" || r.Link == "USB" ? "SATA III (6 Gb/s)" : r.Link },
            new[] { "Form Factor", r.FormFactor == "" ? "" : r.FormFactor.StartsWith("3.5") ? "3.5 in" : "2.5 in" },
            new[] { "Rotational Speed", r.Rpm > 0 ? r.Rpm + " RPM" : "" },
            new[] { "Recording Technology", Cmr(r) ? "CMR" : "" },
            new[] { "Cache", Cache(r) },
            new[] { "Condition", "Used" },
            new[] { "Unit Type", "Unit" },
            new[] { "Number of Units", "1" },
            new[] { "Manufacturer Warranty", "None" },
            new[] { "Country of Manufacture", r.Country },
            new[] { "EAN", "Does not apply" } };
        if (r.FormFactor.StartsWith("3.5") || r.FormFactor == "")
            list.Add(new[] { "Item Height / Length / Width", "26 mm / 147 mm / 102 mm" });
        return list;
    }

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
        var parts = new List<string> { name == "" ? r.Model : name, r.Tb + "TB" };
        if (Nas(r)) parts.Add("NAS");
        parts.Add(r.Rpm == 0 ? "SSD" : "Hard Drive");
        if (Cmr(r)) parts.Add("CMR");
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
        b.AppendLine((name == "" ? r.Model : name + " " + r.Tb + "TB" + (Nas(r) ? " NAS hard drive" : "") + " (" + ModelCode(r) + ")" + (Cmr(r) ? ", CMR" : "")) + ".");
        b.AppendLine();
        if (r.Tested) b.AppendLine("Tested and working. " + r.TestType + " SMART test passed.");
        if (r.Hours != null) b.AppendLine("Power-on hours: " + V(r.Hours) + " (" + Life(r.Hours) + ").");
        if (r.Erased) {
            b.AppendLine("Fully erased: zeros written to every addressable sector and read back.");
            b.AppendLine("Certificate of erasure included with the sale.");
        }
        b.AppendLine();
        b.AppendLine("- Capacity: " + r.Tb + "TB");
        if (r.Rpm > 0) b.AppendLine("- Speed: " + r.Rpm + "RPM");
        if (Cmr(r)) b.AppendLine("- Recording: CMR (not SMR)");
        b.AppendLine("- Power-on hours: " + V(r.Hours));
        b.AppendLine("- Power-on count: " + V(r.Cycles));
        b.AppendLine("- Reallocated sectors: " + V(r.Reallocated));
        b.AppendLine("- Pending sectors: " + V(r.Pending));
        b.AppendLine("- Reported uncorrectable errors: " + V(r.Uncorrectable));
        if (extras.Trim() != "") { b.AppendLine(); b.AppendLine(extras.Trim()); }
        return b.ToString();
    }
}
