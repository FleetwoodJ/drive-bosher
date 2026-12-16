// Drive Bosher: PDF report writer (A4, one page per drive, no external tools)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

public static class Pdf {
    static string N(double d) { return d.ToString("0.##", CultureInfo.InvariantCulture); }
    static string Esc(string s) {
        var b = new StringBuilder();
        foreach (var c in s) { if (c == '(' || c == ')' || c == '\\') b.Append('\\'); b.Append(c < 32 || c > 255 ? '?' : c); }
        return b.ToString();
    }

    public static string Verdict(Record r) {
        if (r.EraseResult == "Failed" || r.TestResult == "Failed" || r.Healthy == false || (r.Pending ?? 0) > 0) return "FAIL";
        if (r.Erased && r.Tested) return "PASS";
        return r.Erased ? "ERASED, NOT TESTED" : "NOT ERASED";
    }

    static string Page(Record r) {
        var s = new StringBuilder();
        Action<double, double, double, double, string> rect = (x, top, w, h, rgb) => s.Append(rgb + " rg " + N(x) + " " + N(top) + " " + N(w) + " " + N(h) + " re f\n");
        Action<double, double, string, int, bool, string> text = (x, top, t, size, bold, rgb) =>
            s.Append("BT " + rgb + " rg /" + (bold ? "F2" : "F1") + " " + size + " Tf " + N(x) + " " + N(top) + " Td (" + Esc(t) + ") Tj ET\n");
        const string white = "1 1 1", black = "0.09 0.13 0.18", grey = "0.36 0.39 0.45", line = "0.87 0.89 0.92", navy = "0.055 0.075 0.106";

        rect(0, 762, 595, 80, navy);
        text(48, 804, "Drive Bosher", 22, true, white);
        text(48, 782, "Drive erasure report", 11, false, "0.7 0.75 0.82");
        var verdict = Verdict(r);
        rect(48, 700, 499, 40, verdict == "PASS" ? "0.08 0.42 0.26" : verdict == "FAIL" ? "0.63 0.15 0.11" : "0.48 0.3 0");
        text(64, 714, verdict, 16, true, white);

        double y = 668;
        Action<string> section = title => { text(48, y, title, 13, true, black); y -= 10; rect(48, y, 499, 1.2, black); y -= 18; };
        Action<string, string> row = (k, v) => { text(48, y, k, 10, false, grey); text(250, y, v == "" ? "-" : v, 10, true, black); y -= 8; rect(48, y, 499, 0.6, line); y -= 15; };

        section("Drive");
        row("Model", r.Model); row("Serial number (masked)", Text_.Mask(r.Serial)); row("Capacity", r.Tb + " TB");
        y -= 8; section("Results");
        row("SMART self-test", (r.TestType + " " + r.TestResult).Trim()); row("Test started", r.TestDate);
        row("Full erase and read-back", r.EraseResult); row("Erase started", r.EraseDate); row("Erase duration", r.EraseTime);
        y -= 8; section("SMART readings");
        row("Overall health", r.Healthy == null ? "-" : r.Healthy.Value ? "Passed" : "FAILED");
        row("Power-on hours (first / latest)", Text_.V(r.HoursFirst) + " / " + Text_.V(r.Hours));
        row("Power-on count", Text_.V(r.Cycles)); row("Reallocated sectors", Text_.V(r.Reallocated));
        row("Pending sectors", Text_.V(r.Pending)); row("Uncorrectable errors", Text_.V(r.Uncorrectable));

        text(48, 74, "Erase method: one pass of zeros to every addressable sector, then a full read-back.", 9, false, grey);
        text(48, 61, "Spare and remapped sectors cannot be reached this way. This is not a certified erasure.", 9, false, grey);
        text(48, 40, "Generated " + DateTime.Now.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture), 8, false, grey);
        return s.ToString();
    }

    public static void Write(string path, IList<Record> records) {
        if (records.Count == 0) throw new InvalidOperationException("There are no drives to report on.");
        var latin = Encoding.GetEncoding(28591);
        var objects = new List<string> {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count " + records.Count + " /Kids [" + string.Join(" ", records.Select((r, i) => (5 + i * 2) + " 0 R")) + "] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>" };
        for (int i = 0; i < records.Count; i++) {
            var body = Page(records[i]);
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " + (6 + i * 2) + " 0 R >>");
            objects.Add("<< /Length " + latin.GetByteCount(body) + " >>\nstream\n" + body + "endstream");
        }
        using (var f = File.Create(path)) {
            Action<string> put = t => { var b = latin.GetBytes(t); f.Write(b, 0, b.Length); };
            var offsets = new List<long>();
            put("%PDF-1.4\n");
            for (int i = 0; i < objects.Count; i++) { offsets.Add(f.Position); put((i + 1) + " 0 obj\n" + objects[i] + "\nendobj\n"); }
            long xref = f.Position;
            put("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
            foreach (var o in offsets) put(o.ToString("0000000000") + " 00000 n \n");
            put("trailer\n<< /Size " + (objects.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        }
    }
}
