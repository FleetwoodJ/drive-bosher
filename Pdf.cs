// Drive Bosher: PDF reports, written directly with no outside library
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

class Page {
    public readonly StringBuilder S = new StringBuilder();
    public const float W = 595, H = 842, M = 48;
    // Helvetica and Helvetica-Bold character widths, so text can be centred and right-aligned
    static readonly int[] Plain = { 278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584 };
    static readonly int[] Bold = { 278,333,474,556,556,889,722,238,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,333,333,584,584,584,611,
        975,722,722,722,722,667,611,778,722,278,556,722,611,833,722,778,667,778,722,667,611,722,667,944,667,667,611,333,278,333,584,556,
        333,556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,611,611,389,556,333,611,556,778,556,556,500,389,280,389,584 };
    public static float Width(string s, float size, bool bold) {
        float total = 0;
        foreach (var c in s) {
            int w = c == '\u00b7' ? 278 : c == '\u00b0' ? 400 : c >= 32 && c <= 126 ? (bold ? Bold : Plain)[c - 32] : 556;
            total += w * size / 1000f;
        }
        return total;
    }
    static string N(double d) { return d.ToString("0.##", CultureInfo.InvariantCulture); }
    static string Esc(string s) {
        var b = new StringBuilder();
        foreach (var c in s) { if (c == '(' || c == ')' || c == '\\') b.Append('\\'); b.Append(c < 32 || c > 255 ? '?' : c); }
        return b.ToString();
    }
    public void Fill(double x, double y, double w, double h, string rgb) { S.Append(rgb + " rg " + N(x) + " " + N(y) + " " + N(w) + " " + N(h) + " re f\n"); }
    // A circle from four bezier curves
    public void Circle(double cx, double cy, double r, string rgb, double line = 0) {
        const double k = 0.5523;
        S.Append(rgb + (line > 0 ? " RG " + N(line) + " w " : " rg "));
        S.Append(N(cx + r) + " " + N(cy) + " m ");
        S.Append(N(cx + r) + " " + N(cy + r * k) + " " + N(cx + r * k) + " " + N(cy + r) + " " + N(cx) + " " + N(cy + r) + " c ");
        S.Append(N(cx - r * k) + " " + N(cy + r) + " " + N(cx - r) + " " + N(cy + r * k) + " " + N(cx - r) + " " + N(cy) + " c ");
        S.Append(N(cx - r) + " " + N(cy - r * k) + " " + N(cx - r * k) + " " + N(cy - r) + " " + N(cx) + " " + N(cy - r) + " c ");
        S.Append(N(cx + r * k) + " " + N(cy - r) + " " + N(cx + r) + " " + N(cy - r * k) + " " + N(cx + r) + " " + N(cy) + " c ");
        S.Append(line > 0 ? "S\n" : "f\n");
    }
    public void Rule(double x, double y, double w, string rgb) { Fill(x, y, w, .7, rgb); }
    public void Text(double x, double y, string t, float size, bool bold, string rgb) {
        S.Append("BT " + rgb + " rg /" + (bold ? "F2" : "F1") + " " + N(size) + " Tf " + N(x) + " " + N(y) + " Td (" + Esc(t) + ") Tj ET\n");
    }
    public void Right(double right, double y, string t, float size, bool bold, string rgb) { Text(right - Width(t, size, bold), y, t, size, bold, rgb); }
    public void Middle(double centre, double y, string t, float size, bool bold, string rgb) { Text(centre - Width(t, size, bold) / 2, y, t, size, bold, rgb); }
    // A coloured label with the text inside it
    public void Badge(double x, double y, string t, string fill, string ink, float size = 11) {
        double w = Width(t, size, true) + 20;
        Fill(x, y, w, size + 11, fill);
        Text(x + 10, y + 7, t, size, true, ink);
    }
}

public static class Pdf {
    const string Ink = "0.07 0.09 0.13", Grey = "0.42 0.46 0.53", Faint = "0.87 0.89 0.92", Paper = "0.97 0.98 0.99",
        Green = "0.05 0.45 0.30", Red = "0.70 0.13 0.20", Amber = "0.58 0.37 0.02", Navy = "0.05 0.07 0.10", White = "1 1 1";

    public static string Verdict(Record r) {
        if (r.EraseResult == "Failed" || r.TestResult == "Failed" || r.Healthy == false || (r.Pending ?? 0) > 0) return "FAIL";
        if (r.Erased && r.Tested) return "PASS";
        return r.Erased ? "ERASED, NOT TESTED" : "NOT ERASED";
    }
    static string Dash(string v) { return v == "—" ? "Not read" : v; }
    static string Colour(string verdict) { return verdict == "PASS" ? Green : verdict == "FAIL" ? Red : Amber; }

    static void Header(Page p, string right) {
        p.Fill(0, Page.H - 78, Page.W, 78, Navy);
        p.Fill(Page.M, Page.H - 56, 30, 30, "0.25 0.42 0.95");
        p.Circle(Page.M + 15, Page.H - 41, 8.5, White, 1.8);
        p.Circle(Page.M + 15, Page.H - 41, 2.6, White);
        p.Text(Page.M + 42, Page.H - 40, "Drive Bosher", 17, true, White);
        p.Text(Page.M + 43, Page.H - 55, "Drive erasure report", 9, false, "0.62 0.67 0.74");
        p.Right(Page.W - Page.M, Page.H - 40, right, 9, false, "0.62 0.67 0.74");
    }
    static void Footer(Page p, int number, int of, double y) {
        y = Math.Max(112, Math.Min(y, Page.H - 300));
        p.Fill(Page.M, y - 4, Page.W - 2 * Page.M, 60, Paper);
        p.Text(Page.M + 14, y + 40, "METHOD", 7.5f, true, Grey);
        p.Text(Page.M + 14, y + 26, "One pass of zeros to every addressable sector, then a full read-back to confirm every byte is zero.", 8.5f, false, Ink);
        p.Text(Page.M + 14, y + 12, "LIMITS", 7.5f, true, Grey);
        p.Text(Page.M + 14, y - 2 + 0, "Sectors the drive has remapped cannot be reached this way, and overwriting cannot guarantee a solid state drive.", 8.5f, false, Ink);
        p.Rule(Page.M, 92, Page.W - 2 * Page.M, Faint);
        p.Text(Page.M, 78, "Drive Bosher  ·  generated " + DateTime.Now.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture), 8, false, Grey);
        p.Right(Page.W - Page.M, 78, "Page " + number + " of " + of, 8, false, Grey);
        p.Text(Page.M, 62, "This is a record of what this program did. It is not a certified erasure.", 8, false, Grey);
    }

    static Page Drive(Record r, int number, int of) {
        var p = new Page();
        Header(p, Text_.Mask(r.Serial));
        var verdict = Verdict(r);
        double y = Page.H - 120;
        p.Badge(Page.M, y, verdict, Colour(verdict), White, 11);
        p.Text(Page.M, y - 34, (Text_.Name(r) == "" ? r.Model : Text_.Name(r) + " " + r.Tb + "TB"), 21, true, Ink);
        p.Text(Page.M, y - 52, r.Model + "   ·   serial " + Text_.Mask(r.Serial) + "   ·   " + r.Tb + " TB", 10, false, Grey);
        y -= 86;

        Action<string> section = title => {
            p.Text(Page.M, y, title, 8, true, Grey);
            y -= 8; p.Rule(Page.M, y, Page.W - 2 * Page.M, Ink); y -= 20;
        };
        Action<string, string, string> row = (k, v, rgb) => {
            p.Text(Page.M + 2, y, k, 9.5f, false, Grey);
            p.Right(Page.W - Page.M - 2, y, v == "" ? "Not recorded" : v, 9.5f, true, rgb);
            y -= 9; p.Rule(Page.M, y, Page.W - 2 * Page.M, Faint); y -= 16;
        };
        section("WHAT WAS DONE");
        row("SMART self-test", r.TestResult == "Not run" ? "Not run" : (r.TestType + " · " + r.TestResult).Trim(), r.TestResult == "Passed" ? Green : r.TestResult == "Failed" ? Red : Ink);
        row("Test started", r.TestDate, Ink);
        row("Full erase and read-back", r.EraseResult, r.EraseResult == "Passed" ? Green : r.EraseResult == "Failed" ? Red : Ink);
        row("Erase started", r.EraseDate, Ink);
        row("Time taken", r.EraseTime, Ink);
        row("Read back as zeros", r.Verified > 0 ? r.Verified.ToString("N0") + " bytes  (" + Text_.Big(r.Verified) + ")" : "Nothing yet", r.Verified > 0 ? Green : Ink);
        y -= 10;
        section("DRIVE READINGS AT THE END");
        row("Overall SMART health", r.Healthy == null ? "Not read" : r.Healthy.Value ? "Passed" : "FAILED", r.Healthy == false ? Red : r.Healthy == true ? Green : Ink);
        row("Power-on hours", r.Hours != r.HoursFirst ? Text_.V(r.HoursFirst) + " at the start, " + Text_.V(r.Hours) + " now" : Dash(Text_.V(r.Hours)), Ink);
        row("Power-on count", Dash(Text_.V(r.Cycles)), Ink);
        row("Reallocated sectors", Dash(Text_.V(r.Reallocated)), r.Reallocated > 0 ? Amber : Ink);
        row("Pending sectors", Dash(Text_.V(r.Pending)), r.Pending > 0 ? Red : Ink);
        row("Reported uncorrectable errors", Dash(Text_.V(r.Uncorrectable)), r.Uncorrectable > 0 ? Amber : Ink);
        Footer(p, number, of, y - 50);
        return p;
    }

    static Page Summary(IList<Record> records, int of) {
        var p = new Page();
        Header(p, records.Count + " drives");
        double y = Page.H - 120;
        p.Text(Page.M, y, "Summary", 21, true, Ink);
        p.Text(Page.M, y - 18, "One page follows for each drive.", 10, false, Grey);
        y -= 48;
        p.Text(Page.M + 2, y, "DRIVE", 7.5f, true, Grey);
        p.Text(Page.M + 232, y, "SERIAL", 7.5f, true, Grey);
        p.Text(Page.M + 322, y, "ERASED", 7.5f, true, Grey);
        p.Right(Page.W - Page.M - 2, y, "RESULT", 7.5f, true, Grey);
        y -= 8; p.Rule(Page.M, y, Page.W - 2 * Page.M, Ink); y -= 18;
        foreach (var r in records) {
            if (y < 190) break;
            var verdict = Verdict(r);
            p.Text(Page.M + 2, y, (Text_.Name(r) == "" ? r.Model : Text_.Name(r) + " " + r.Tb + "TB"), 9.5f, true, Ink);
            p.Text(Page.M + 232, y, Text_.Mask(r.Serial), 9.5f, false, Grey);
            p.Text(Page.M + 322, y, r.EraseDate == "" ? "Not erased" : r.EraseDate, 9.5f, false, Grey);
            p.Right(Page.W - Page.M - 2, y, verdict, 9.5f, true, Colour(verdict));
            y -= 10; p.Rule(Page.M, y, Page.W - 2 * Page.M, Faint); y -= 18;
        }
        Footer(p, 1, of, y - 50);
        return p;
    }

    public static void Write(string path, IList<Record> records) {
        if (records.Count == 0) throw new InvalidOperationException("There are no drives to report on.");
        var pages = new List<Page>();
        int of = records.Count + (records.Count > 1 ? 1 : 0);
        if (records.Count > 1) pages.Add(Summary(records, of));
        for (int i = 0; i < records.Count; i++) pages.Add(Drive(records[i], pages.Count + 1, of));

        var latin = Encoding.GetEncoding(28591);
        var objects = new List<string> {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count " + pages.Count + " /Kids [" + string.Join(" ", pages.Select((x, i) => (5 + i * 2) + " 0 R").ToArray()) + "] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>" };
        for (int i = 0; i < pages.Count; i++) {
            var body = pages[i].S.ToString();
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
