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
        if (r.Erased && Safety.Of(r) == Safety.Risk) return "NOT FULLY CLEARED";
        if (r.Erased && Safety.Of(r) == Safety.Unknown) return "NOT CONFIRMED"; // the app says Cannot say for certain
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
    // The summary covers drives erased in different ways, so it names no one method
    static void Footer(Page p, int number, int of, double y) {
        Footer(p, number, of, y, "Each drive's own page names the method used. Every erase ends with a full read-back to confirm every byte is zero.",
            "Overwriting cannot reach sectors a drive has retired, an area hidden from Windows, or the spare flash in an SSD. Drive sanitize can.");
    }
    static void Footer(Page p, int number, int of, double y, string method, string limits) {
        // Wrapped to the box, which grows downwards for each extra line
        double room = Page.W - 2 * Page.M - 28;
        var how = Wrap(method, room, 8.5f); var limit = Wrap(limits, room, 8.5f);
        int extra = how.Count + limit.Count - 2;
        y = Math.Max(112 + 11 * extra, Math.Min(y, Page.H - 300));
        p.Fill(Page.M, y - 8 - 11 * extra, Page.W - 2 * Page.M, 64 + 11 * extra, Paper);
        double at = y + 40;
        p.Text(Page.M + 14, at, "METHOD", 7.5f, true, Grey); at -= 14;
        foreach (var line in how) { p.Text(Page.M + 14, at, line, 8.5f, false, Ink); at -= 11; }
        at -= 3;
        p.Text(Page.M + 14, at, "LIMITS", 7.5f, true, Grey); at -= 14;
        foreach (var line in limit) { p.Text(Page.M + 14, at, line, 8.5f, false, Ink); at -= 11; }
        p.Rule(Page.M, 92, Page.W - 2 * Page.M, Faint);
        p.Text(Page.M, 78, "Drive Bosher  ·  generated " + DateTime.Now.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture), 8, false, Grey);
        p.Right(Page.W - Page.M, 78, "Page " + number + " of " + of, 8, false, Grey);
        p.Text(Page.M, 62, "Issued by the operator named above using " + Text_.Tool + ". Drive Bosher is not an independently certified erasure tool.", 8, false, Grey);
    }

    // A fingerprint of what the certificate says, so a changed copy can be told from the original
    public static string Fingerprint(Record r) {
        var text = string.Join("|", new[] { r.Model, r.Serial, r.Size.ToString(), r.TestType, r.TestResult, r.TestDate,
            r.EraseResult, r.EraseDate, r.EraseTime, r.Mode, r.Verified.ToString(), r.CheckedDate, r.Hidden, r.HiddenChecked ? "asked" : "not asked",
            Text_.V(r.Reallocated), Text_.V(r.Pending), Text_.V(r.Hours), Verdict(r) });
        using (var sha = System.Security.Cryptography.SHA256.Create()) {
            var sum = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            var hex = new StringBuilder();
            for (int i = 0; i < 16; i++) hex.Append(sum[i].ToString("x2"));
            return hex.ToString();
        }
    }
    public static string Number_(Record r) {
        var mark = Fingerprint(r).Substring(0, 6).ToUpper();
        DateTime when;
        var day = DateTime.TryParse(r.EraseDate, out when) ? when : DateTime.Now;
        return "DB-" + day.ToString("yyyyMMdd") + "-" + mark;
    }

    static Page Drive(Record r, int number, int of, string who, string org) {
        var p = new Page();
        var verdict = Verdict(r);
        Header(p, r.Erased ? Number_(r) : "Not erased");
        double y = Page.H - 118;
        p.Text(Page.M, y, r.Erased ? "Certificate of Erasure" : "Drive report", 22, true, Ink);
        p.Text(Page.M, y - 19, (Text_.Name(r) == "" ? r.Model : Text_.Name(r) + " " + r.Tb + "TB") + "   ·   serial " + r.Serial, 10.5f, false, Grey);
        p.Badge(Page.W - Page.M - (Page.Width(verdict, 11, true) + 20), y - 4, verdict, Colour(verdict), White, 11);
        y -= 48;

        double colL = Page.M, colR = Page.M + 262, colW = 237, top = y;
        Func<double, double, string, double> section = (x, at, title) => {
            p.Text(x, at, title, 7.5f, true, Grey);
            at -= 7; p.Rule(x, at, colW, Ink); return at - 17;
        };
        Func<double, double, string, string, string, double> row = (x, at, k, v, rgb) => {
            p.Text(x, at, k, 8.5f, false, Grey);
            var val = v == "" ? "Not recorded" : v;
            if (Page.Width(val, 8.5f, true) > colW - 84) p.Text(x, at - 11, val, 8.5f, true, rgb);
            else p.Right(x + colW, at, val, 8.5f, true, rgb);
            at -= Page.Width(val, 8.5f, true) > colW - 84 ? 20 : 8;
            p.Rule(x, at, colW, Faint); return at - 14;
        };
        double a = section(colL, top, "DEVICE");
        a = row(colL, a, "Manufacturer", Text_.Maker(r.Model), Ink);
        a = row(colL, a, "Model", r.Model, Ink);
        a = row(colL, a, "Serial number", r.Serial, Ink);
        a = row(colL, a, "Capacity", r.Tb + " TB" + (r.Size > 0 ? "  (" + r.Size.ToString("N0") + " bytes)" : ""), Ink);
        a = row(colL, a, "Media type", Text_.Kind(r), Ink);
        a = row(colL, a, "Interface", r.Link, Ink);
        a -= 12;
        a = section(colL, a, "DRIVE HEALTH WHEN FINISHED");
        a = row(colL, a, "SMART overall", r.Healthy == null ? "Not read" : r.Healthy.Value ? "Passed" : "FAILED", r.Healthy == false ? Red : r.Healthy == true ? Green : Ink);
        a = row(colL, a, "Retired (reallocated) sectors", Dash(Text_.V(r.Reallocated)), r.Reallocated > 0 ? Red : Green);
        a = row(colL, a, "Pending sectors", Dash(Text_.V(r.Pending)), r.Pending > 0 ? Red : Green);
        a = row(colL, a, "Hidden area (HPA or DCO)", r.Hidden != "" ? r.Hidden + " found" : r.HiddenChecked ? "None found" : "Not checked", r.Hidden != "" ? Red : r.HiddenChecked ? Green : Amber);
        a = row(colL, a, "Power-on hours", Dash(Text_.V(r.Hours)), Ink);

        double b = section(colR, top, "ERASURE");
        var mode = r.Mode == "" ? (r.Passes == 3 ? Erasure.Clear3 : Erasure.Clear) : r.Mode;
        bool three = mode == Erasure.Clear3;
        b = row(colR, b, "Method", Erasure.Method(mode), Ink);
        b = row(colR, b, "Technique", Erasure.Technique(mode), Ink);
        b = row(colR, b, "Write passes", r.Erased ? Erasure.Passes(mode) : "0", Ink);
        b = row(colR, b, "Verification", r.Erased ? "Total: every sector read back" : "Not done", r.Erased ? Green : Ink);
        b = row(colR, b, "Bytes confirmed zero", r.Verified > 0 ? r.Verified.ToString("N0") : "None", r.Verified > 0 ? Green : Ink);
        b = row(colR, b, "Started", r.EraseDate, Ink);
        b = row(colR, b, "Time taken", r.EraseTime, Ink);
        b = row(colR, b, "Status", r.EraseResult == "Passed" ? "Completed" : r.EraseResult, r.EraseResult == "Passed" ? Green : r.EraseResult == "Failed" ? Red : Ink);
        b = row(colR, b, "Re-checked since", r.CheckedDate == "" ? "Not since the erase" : r.CheckedDate, Ink);
        b -= 12;
        b = section(colR, b, "TEST AND TOOL");
        b = row(colR, b, "SMART self-test", r.TestResult == "Not run" ? "Not run" : (r.TestType + " · " + r.TestResult).Trim(), r.TestResult == "Passed" ? Green : r.TestResult == "Failed" ? Red : Ink);
        b = row(colR, b, "Test date", r.TestDate, Ink);
        b = row(colR, b, "Tool used", Text_.Tool, Ink);
        b = row(colR, b, "Digital identifier", Fingerprint(r), Ink);

        y = Math.Min(a, b) - 10;
        // The plain answer to the only question that matters
        int level = Safety.Of(r);
        var mood = level == Safety.Clean ? Green : level == Safety.Risk ? Red : Amber;
        var lines = Wrap(Safety.Why(r), 440, 9);
        double boxH = 34 + lines.Count * 12;
        p.Fill(Page.M, y - boxH + 14, Page.W - 2 * Page.M, boxH, level == Safety.Clean ? "0.93 0.97 0.94" : level == Safety.Risk ? "0.99 0.93 0.93" : "0.99 0.96 0.90");
        p.Text(Page.M + 14, y, Safety.Head(r).ToUpper(), 11, true, mood);
        for (int i = 0; i < lines.Count; i++) p.Text(Page.M + 14, y - 16 - i * 12, lines[i], 9, false, Ink);
        y -= boxH + 10;

        // Somewhere to sign, because a certificate that nobody stands behind is worth nothing
        p.Text(Page.M, y, r.Erased ? "ERASED BY" : "CHECKED BY", 7.5f, true, Grey);
        p.Text(Page.M, y - 16, who == "" ? "" : who, 10, true, Ink);
        p.Rule(Page.M, y - 22, 190, Ink);
        p.Text(Page.M, y - 34, "Name and signature", 7.5f, false, Grey);
        p.Text(Page.M + 262, y, "ORGANISATION", 7.5f, true, Grey);
        p.Text(Page.M + 262, y - 16, org == "" ? "" : org, 10, true, Ink);
        p.Rule(Page.M + 262, y - 22, 190, Ink);
        p.Text(Page.M + 262, y - 34, "Date  " + (r.EraseDate == "" ? "" : r.EraseDate), 7.5f, false, Grey);
        Footer(p, number, of, y - 112, mode == Erasure.Purge
            ? "The drive's own firmware overwrote every sector it holds, including any it has retired, then a full read-back confirmed every byte is zero."
            : three ? "Three write passes over every addressable sector (random, random, zeros), then a full read-back to confirm every byte is zero."
            : "One pass of zeros to every addressable sector, then a full read-back to confirm every byte is zero.",
            mode == Erasure.Purge
            ? "Relies on the drive's firmware doing what it reports. The read-back can only check the sectors Windows can address."
            : "Sectors the drive has retired cannot be reached this way, nor can an area hidden from Windows. Overwriting cannot sanitise an SSD.");
        return p;
    }

    static List<string> Wrap(string text, double width, float size) {
        var outp = new List<string>(); var line = "";
        foreach (var word in text.Split(' ')) {
            var next = line == "" ? word : line + " " + word;
            if (Page.Width(next, size, false) <= width) { line = next; continue; }
            outp.Add(line); line = word;
        }
        if (line != "") outp.Add(line);
        return outp;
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
        int listed = 0;
        foreach (var r in records) {
            if (y < 208) { p.Text(Page.M + 2, y, "and " + (records.Count - listed) + " more, each on its own page", 9.5f, false, Grey); y -= 28; break; }
            listed++;
            var verdict = Verdict(r);
            p.Text(Page.M + 2, y, (Text_.Name(r) == "" ? r.Model : Text_.Name(r) + " " + r.Tb + "TB"), 9.5f, true, Ink);
            p.Text(Page.M + 232, y, r.Serial, 9.5f, false, Grey);
            p.Text(Page.M + 322, y, r.EraseDate == "" ? "Not erased" : r.EraseDate, 9.5f, false, Grey);
            p.Right(Page.W - Page.M - 2, y, verdict, 9.5f, true, Colour(verdict));
            y -= 10; p.Rule(Page.M, y, Page.W - 2 * Page.M, Faint); y -= 18;
        }
        Footer(p, 1, of, y - 50);
        return p;
    }

    public static void Write(string path, IList<Record> records) { Write(path, records, "", ""); }
    public static void Write(string path, IList<Record> records, string who, string org) {
        if (records.Count == 0) throw new InvalidOperationException("There are no drives to report on.");
        var pages = new List<Page>();
        int of = records.Count + (records.Count > 1 ? 1 : 0);
        if (records.Count > 1) pages.Add(Summary(records, of));
        for (int i = 0; i < records.Count; i++) pages.Add(Drive(records[i], pages.Count + 1, of, who, org));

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
