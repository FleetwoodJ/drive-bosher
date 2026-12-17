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
    public string Hidden = "", CheckedDate = "", Link = "", Price = "", Country = "", Extras = "", Mode = "";
    public bool HiddenChecked; // the drive was asked about hidden areas and answered
    // The drive's power-cycle count when it was last erased or checked empty. If it has gone up, the drive has been
    // switched off or unplugged since, and could have been written to somewhere else, so the erase no longer vouches for it.
    public long? EraseCycles; public bool Unplugged;
    public int Passes, Quantity = 1;
    public long Verified; // bytes confirmed to read back as zeros
    public long? HoursFirst, Hours, Cycles, Temp, Reallocated, Pending, Uncorrectable;

    // USB docks can report their own serial for every drive, so the drive's SMART serial is checked too
    public bool IsOtherDrive(Smart s) { return SmartSerial != "" && s.Serial != "" && s.Serial != SmartSerial; }
    public void ForgetResults() {
        TestType = ""; TestResult = "Not run"; TestDate = ""; EraseResult = "Not run"; EraseDate = ""; EraseTime = "";
        SmartSerial = ""; HoursFirst = null;
        Verified = 0; CheckedDate = ""; Hidden = ""; HiddenChecked = false; Mode = ""; Passes = 0;
        EraseCycles = null; Unplugged = false;
    }
    public void Apply(Smart s) {
        if (s.Model != "") Model = s.Model; if (s.Serial != "") Serial = SmartSerial = s.Serial;
        if (s.FormFactor != "") FormFactor = s.FormFactor; if (s.Rpm != null) Rpm = s.Rpm;
        if (Erased && EraseCycles != null && s.Cycles != null && s.Cycles > EraseCycles) Unplugged = true;
        Healthy = s.Healthy; Hours = s.Hours; Cycles = s.Cycles; Temp = s.Temp;
        Reallocated = s.Reallocated; Pending = s.Pending; Uncorrectable = s.Uncorrectable;
        if (HoursFirst == null) HoursFirst = s.Hours;
    }
    public bool Tested { get { return TestResult == "Passed" && Healthy == true && (Pending ?? 0) == 0; } }
    public bool Erased { get { return EraseResult == "Passed"; } }
    // Called when an erase passes or a check finds the drive empty: from here on, a power cycle means it must be checked again
    public void Vouch() { EraseCycles = Cycles; Unplugged = false; }
}

// Whether everything that was ever on the drive has really gone.
// Overwriting reaches every sector Windows can address. It cannot reach a sector the drive has
// retired as bad, or an area hidden from Windows, so those are checked separately.
public static class Safety {
    public const int No = 0, Risk = 1, Clean = 2, Unknown = 3;

    public static int Of(Record r) {
        if (!r.Erased) return No;
        if (r.Mode != Erasure.Purge) {              // the firmware reached the parts overwriting cannot
            if (Solid(r)) return Risk;              // wear levelling keeps old copies an overwrite never touches
            if (r.Hidden != "") return Risk;
            if ((r.Reallocated ?? 0) > 0 || (r.Pending ?? 0) > 0) return Risk;
        }
        if (r.Unplugged) return Unknown;            // switched off since: it may have been used somewhere else
        if (r.Mode == Erasure.Purge) return Clean;
        if (r.Reallocated == null) return Unknown;  // no count of retired sectors, so nothing to say they are none
        return Clean;
    }
    public static bool Solid(Record r) { return r.Rpm == 0 || r.Link == "NVMe"; }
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
                return r.Mode == Erasure.Purge
                    ? "The drive sanitised itself from its own firmware, which reaches retired sectors and hidden areas that overwriting cannot, and the whole drive then read back as zeros. This is what NIST calls Purge."
                    : r.HiddenChecked
                    ? "Every sector that has ever held data was overwritten with zeros and read back. The drive reports no retired sectors and no hidden area, so nothing was left behind."
                    : "Every sector Windows can reach was overwritten with zeros and read back, and the drive reports no retired sectors. It could not be asked about hidden areas, which happens with some USB adapters. Connect it straight to SATA and run Check it is empty to rule them out.";
            case Risk:
                if (Solid(r)) return "This is a solid state drive. It keeps spare copies of old data in flash that overwriting never reaches. If this drive held anything sensitive, destroy it, or use Drive sanitise or the maker's own secure erase.";
                if (r.Hidden != "") return "The drive reports a " + r.Hidden + ", an area hidden from Windows that overwriting cannot reach. If this drive held anything sensitive, destroy it instead of passing it on.";
                return "This drive has retired " + Text_.V((r.Reallocated ?? 0) + (r.Pending ?? 0)) + " sector(s) as bad. Overwriting cannot reach a retired sector, so old data may still sit there. If this drive held anything sensitive, destroy it instead of passing it on.";
            case Unknown:
                if (r.Unplugged) return "This drive was erased" + (r.EraseDate != "" ? " on " + r.EraseDate : "") + ", but it has been unplugged or switched off since, so it could have been used somewhere else. Run Check it is empty to confirm it is still blank.";
                return "The erase passed, but the drive has not reported how many sectors it has retired, so there is no way to say none were left behind. If smartmontools is missing, install it, choose Refresh, then run Check it is empty.";
            default:
                return "Until the drive has been erased and read back, assume everything that was on it is still there.";
        }
    }
}

// The three ways to erase a drive, and what each one honestly is
public static class Erasure {
    public const string Clear = "clear", Clear3 = "clear3", Purge = "purge";
    public static readonly string[] All = { Clear, Clear3, Purge };

    public static string Short(string mode) { return mode == Clear ? "One pass of zeros" : mode == Clear3 ? "Three passes" : "Drive sanitise"; }
    public static string Under(string mode) { return mode == Clear ? "the usual choice" : mode == Clear3 ? "only if asked for" : "the drive does it"; }
    public static string Title(string mode) {
        return mode == Clear ? "ONE PASS OF ZEROS  ·  NIST 800-88 CLEAR"
            : mode == Clear3 ? "THREE PASSES  ·  RANDOM, RANDOM, ZEROS" : "DRIVE SANITISE  ·  NIST 800-88 PURGE";
    }
    public static string What(string mode) {
        return mode == Clear ? "Writes zeros over every sector Windows can reach, then reads the whole drive back to prove every byte is zero."
            : mode == Clear3 ? "Writes random data twice and then zeros, then reads the whole drive back to prove every byte is zero."
            : "Hands the job to the drive's own firmware, which can reach sectors Windows cannot, then reads the whole drive back.";
    }
    // Rough, from about 180 MB/s over SATA. The drive's own sanitise runs nearer an hour per terabyte.
    public static string Long_(string mode, long size) {
        if (size <= 0) return "";
        double write = size / 180e6 / 3600, inside = size / 277e6 / 3600;
        double hours = mode == Clear ? write * 2 : mode == Clear3 ? write * 4 : inside + write;
        return "About " + (hours < 1.5 ? "an hour" : (int)Math.Round(hours) + " hours") + " for this " + (int)Math.Round(size / 1e12) + " TB drive";
    }
    public static string[] Points(string mode, long size) {
        var when = Long_(mode, size);
        if (mode == Clear) return new[] { when, "Cannot reach a sector the drive has retired as bad", "The right choice for a healthy hard drive" };
        if (mode == Clear3) return new[] { when, "No safer than one pass. Only for a contract that demands three", "Cannot reach a sector the drive has retired as bad" };
        return new[] { when, "Reaches retired sectors and hidden areas, which overwriting cannot",
            "Cannot be stopped once started. Needs SATA, or a USB adapter that allows it",
            "Never yet tested on real hardware. Try it on a spare drive first" };
    }
    public static bool Risky(string mode) { return mode == Purge; }
    // What goes on the certificate
    public static string Method(string mode) { return mode == Clear3 ? "Three-pass overwrite" : mode == Purge ? "NIST SP 800-88 Purge (ATA Sanitize)" : "NIST SP 800-88 Clear"; }
    public static string Technique(string mode) {
        return mode == Clear3 ? "Random, random, then zeros, every addressable sector"
            : mode == Purge ? "ATA SANITIZE OVERWRITE run by the drive's own firmware" : "Single pass of zeros, every addressable sector";
    }
    public static string Passes(string mode) { return mode == Clear3 ? "3" : mode == Purge ? "1, inside the drive" : "1"; }
}

public static class Text_ {
    // The name a job goes by in the activity panel, from the marker the log file keeps
    public static string JobName(string job) {
        job = job.Trim();
        if (job == "ERASING") return "Full erase";
        if (job == "VERIFYING") return "Check it is empty";
        if (job == "") return "Job";
        return (job[0] + job.Substring(1).ToLower()).Replace("smart", "SMART");
    }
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

    public const string Version = "1.3";
    public const string Tool = "Drive Bosher " + Version;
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
        bool small = r.FormFactor.StartsWith("2.5");
        int n = Math.Max(1, r.Quantity);
        var one = small ? "Large letter, under 750 g" : "Small parcel, under 1 kg";
        if (n == 1) return one + "  ·  buyer pays" + (small ? "" : "  ·  two in one box: up to 2 kg");
        double kilos = (small ? .12 : .75) * n + .25;
        return one + " each  ·  buyer pays  ·  all " + n + " in one box: about " + kilos.ToString("0.#") + " kg";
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
            new[] { "Quantity available", Math.Max(1, r.Quantity).ToString() },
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
            b.AppendLine("Erased: every addressable sector overwritten, then read back as zeros.");
            b.AppendLine("Certificate of erasure included with the sale.");
        }
        b.AppendLine();
        b.AppendLine("- Capacity: " + r.Tb + "TB");
        if (r.Rpm > 0) b.AppendLine("- Speed: " + r.Rpm + "RPM");
        if (Cmr(r)) b.AppendLine("- Recording: CMR (not SMR)");
        // a reading the drive did not give is left out, rather than printed as a bare dash
        Action<string, long?> fact = (k, v) => { if (v != null) b.AppendLine("- " + k + ": " + V(v)); };
        fact("Power-on hours", r.Hours);
        fact("Power-on count", r.Cycles);
        fact("Reallocated sectors", r.Reallocated);
        fact("Pending sectors", r.Pending);
        fact("Reported uncorrectable errors", r.Uncorrectable);
        if (r.Quantity > 1) {
            b.AppendLine();
            b.AppendLine(r.Quantity + " available. You are buying ONE drive; the price is per drive.");
            b.AppendLine("All " + r.Quantity + " were tested and erased the same way, and have similar hours.");
        }
        if (extras.Trim() != "") { b.AppendLine(); b.AppendLine(extras.Trim()); }
        return b.ToString();
    }
}
