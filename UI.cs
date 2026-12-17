// Drive Bosher: design system - theme, motion, icons and the controls every window is built from
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Theme {
    public static bool Dark = true;
    public static float K = 1f; // display scale: 1.0 at 100%, 1.5 at 150%
    public static int U(float v) { return (int)Math.Round(v * K); }
    public static Size Sz(int w, int h) { return new Size(U(w), U(h)); }

    public static Color Bg { get { return C(0x0A0C11, 0xF4F6F9); } }
    public static Color Side { get { return C(0x0E1117, 0xFFFFFF); } }
    public static Color Surface { get { return C(0x141922, 0xFFFFFF); } }
    public static Color Raised { get { return C(0x1C222E, 0xF1F4F8); } }
    public static Color Line { get { return C(0x242B38, 0xE3E7EE); } }
    public static Color Fg { get { return C(0xF3F5F9, 0x0D1526); } }
    public static Color Dim { get { return C(0x8995A9, 0x637087); } }
    public static int Tone; // which of Accents.All is in use
    public static Color Accent { get { return C(Accents.All[Tone, 0], Accents.All[Tone, 1]); } }
    public static Color Accent2 { get { return C(Accents.All[Tone, 2], Accents.All[Tone, 3]); } }
    public static Color Green { get { return C(0x34D399, 0x0C7A52); } }
    public static Color Amber { get { return C(0xFBBF4C, 0x925A08); } }
    public static Color Red { get { return C(0xFB7185, 0xBE2639); } }
    public static Color Danger { get { return C(0xD9364E, 0xC2283D); } }
    static Color C(int dark, int light) { return Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light)); }
    // Black or white, whichever can actually be read on this colour
    public static Color On(Color fill) {
        double light = (0.299 * fill.R + 0.587 * fill.G + 0.114 * fill.B) / 255;
        return light > 0.6 ? Color.FromArgb(0x10, 0x14, 0x1C) : Color.White;
    }
    public static Color Tint(Color c, Color over, double a) {
        a = Math.Max(0, Math.Min(1, a));
        return Color.FromArgb((int)(over.R + (c.R - over.R) * a), (int)(over.G + (c.G - over.G) * a), (int)(over.B + (c.B - over.B) * a));
    }

    static readonly Dictionary<long, Font> fonts = new Dictionary<long, Font>();
    // Painting asks for the same handful of fonts many times a second, so they are made once and kept
    public static Font Font(float px, bool bold = false) {
        long key = (long)Math.Round(px * 100) * 2 + (bold ? 1 : 0);
        Font f;
        if (fonts.TryGetValue(key, out f)) return f;
        f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", px * K, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        fonts[key] = f; return f;
    }
    // The cache is keyed on size, so a scale change has to clear it
    public static void Rescale(float scale) {
        K = scale;
        foreach (var f in fonts.Values) f.Dispose();
        fonts.Clear();
    }
    public static void Text(Graphics g, string s, float px, bool bold, Color colour, Rectangle r, TextFormatFlags flags = TextFormatFlags.Left) {
        TextRenderer.DrawText(g, s, Font(px, bold), r, colour, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    public static int Width(Graphics g, string s, float px, bool bold) {
        return TextRenderer.MeasureText(g, s, Font(px, bold), new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix).Width;
    }
    // Letter spacing for the small capital labels, which GDI cannot do on its own
    public static string Spaced(string s) { return string.Join("\u2009", s.ToCharArray().Select(c => c.ToString()).ToArray()); }

    public static GraphicsPath Round(RectangleF r, float radius) {
        var p = new GraphicsPath(); float d = Math.Max(1, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color? border = null) {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = Round(r, radius * K)) {
            using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            if (border != null) using (var pen = new Pen(border.Value)) g.DrawPath(pen, p);
        }
    }
    // A raised panel: soft shadow in light mode, a hairline edge in dark mode
    public static void Card(Graphics g, Rectangle r, float radius = 16, bool lift = false) {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!Dark) for (int i = 5; i > 0; i--) Box(g, new RectangleF(r.X - i + 1, r.Y + 2, r.Width + 2 * i - 2, r.Height + i - 1), radius + i, Color.FromArgb(lift ? 8 : 6, 15, 26, 48));
        var face = new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1.5f, r.Height - 1.5f);
        using (var p = Round(face, radius * K)) {
            if (lift) using (var b = new LinearGradientBrush(new RectangleF(face.X, face.Y - 1, face.Width, face.Height + 2), Tint(Dark ? Color.White : Accent, Surface, Dark ? .035 : .022), Surface, 90f)) g.FillPath(b, p);
            else using (var b = new SolidBrush(Surface)) g.FillPath(b, p);
            using (var pen = new Pen(Line)) g.DrawPath(pen, p);
        }
    }

    public static void Load(string file) { try { Dark = File.ReadAllText(file).Trim() != "light"; } catch { } }
    public static void Save(string file) { try { File.WriteAllText(file, Dark ? "dark" : "light"); } catch { } }

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    public static void Scale() {
        try { SetProcessDPIAware(); } catch { }
        try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) K = Math.Max(1f, Math.Min(2.5f, g.DpiX / 96f)); } catch { }
    }

    // Title bar and scroll bars to match, on Windows 10 and 11. Cosmetic, so failure is ignored.
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
    static int Ref(Color c) { return c.R | c.G << 8 | c.B << 16; }
    public static void TitleBar(Form f, Color caption) {
        try {
            int dark = Dark ? 1 : 0, back = Ref(caption), text = Ref(Fg), edge = Ref(Line);
            DwmSetWindowAttribute(f.Handle, 20, ref dark, 4); DwmSetWindowAttribute(f.Handle, 35, ref back, 4);
            DwmSetWindowAttribute(f.Handle, 36, ref text, 4); DwmSetWindowAttribute(f.Handle, 34, ref edge, 4);
        } catch { }
    }
    public static void ScrollBars(Control c) { try { SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }
}

// One shared ticker drives every animation, and stops as soon as nothing is moving
static class Motion {
    static readonly List<Func<bool>> jobs = new List<Func<bool>>();
    static Timer timer;
    public static bool Still; // set for tests and screenshots, so values jump straight to their target
    public static void Run(Func<bool> step) {
        if (Still) { while (step()) { } return; }
        jobs.Add(step);
        if (timer == null) {
            timer = new Timer { Interval = 16 };
            timer.Tick += delegate {
                for (int i = jobs.Count - 1; i >= 0; i--) {
                    bool more; try { more = jobs[i](); } catch { more = false; }
                    if (!more && i < jobs.Count) jobs.RemoveAt(i);
                }
                if (jobs.Count == 0) timer.Stop();
            };
        }
        if (!timer.Enabled) timer.Start();
    }
}

// A value that eases towards its target and repaints the control that shows it
class Tween {
    public double Value; double target; readonly Control owner; readonly double speed; bool running;
    public Tween(Control owner, double start = 0, double speed = .2) { this.owner = owner; Value = target = start; this.speed = speed; }
    public void Set(double v) { Value = target = v; }
    public void To(double t) {
        if (target == t) return;
        target = t;
        if (running) return;
        running = true;
        Motion.Run(delegate {
            if (owner != null && owner.IsDisposed) { running = false; return false; }
            Value += (target - Value) * speed;
            if (Math.Abs(target - Value) < .0015) { Value = target; running = false; }
            if (owner != null) owner.Invalidate();
            return running;
        });
    }
}

// Line icons drawn on a 24 x 24 grid, so they stay sharp at any scale
static class Icons {
    public static void Draw(Graphics g, string name, RectangleF r, Color c, float weight = 1.9f) {
        var state = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(r.X, r.Y); g.ScaleTransform(r.Width / 24f, r.Height / 24f);
        using (var p = new Pen(c, weight) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) using (var b = new SolidBrush(c)) {
            Action<float[]> line = v => { var pts = new PointF[v.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(v[2 * i], v[2 * i + 1]); g.DrawLines(p, pts); };
            Action<float, float, float> ring = (x, y, rad) => g.DrawEllipse(p, x - rad, y - rad, 2 * rad, 2 * rad);
            Action<float, float, float, float, float> box = (x, y, w, h, rad) => { using (var path = Theme.Round(new RectangleF(x, y, w, h), rad)) g.DrawPath(p, path); };
            switch (name) {
                case "drive": box(3, 4, 18, 16, 3); line(new float[] { 3, 14, 21, 14 }); g.FillEllipse(b, 6, 16, 2.4f, 2.4f); line(new float[] { 12, 17, 17, 17 }); break;
                case "bolt": line(new float[] { 13, 3, 5, 14, 11, 14, 10, 21, 19, 10, 13, 10, 13, 3 }); break;
                case "pulse": line(new float[] { 3, 12, 7, 12, 10, 5, 14, 19, 17, 12, 21, 12 }); break;
                case "erase": line(new float[] { 4, 7, 20, 7 }); line(new float[] { 9, 7, 9, 4, 15, 4, 15, 7 }); line(new float[] { 6, 7, 7, 20, 17, 20, 18, 7 }); line(new float[] { 10, 11, 10, 16 }); line(new float[] { 14, 11, 14, 16 }); break;
                case "stop": box(6, 6, 12, 12, 2.5f); break;
                case "heart": using (var path = new GraphicsPath()) { path.AddBezier(12, 20, 2, 14, 2, 5, 8, 5); path.AddBezier(8, 5, 10, 5, 11.5f, 6.5f, 12, 8); path.AddBezier(12, 8, 12.5f, 6.5f, 14, 5, 16, 5); path.AddBezier(16, 5, 22, 5, 22, 14, 12, 20); g.DrawPath(p, path); } break;
                case "file": line(new float[] { 14, 3, 6, 3, 6, 21, 18, 21, 18, 7, 14, 3, 14, 7, 18, 7 }); line(new float[] { 9, 13, 15, 13 }); line(new float[] { 9, 17, 15, 17 }); break;
                case "tag": line(new float[] { 3, 12, 3, 4, 11, 4, 21, 14, 13, 21, 3, 12 }); ring(7.5f, 8.5f, 1.2f); break;
                case "list": line(new float[] { 9, 6, 20, 6 }); line(new float[] { 9, 12, 20, 12 }); line(new float[] { 9, 18, 20, 18 }); g.FillEllipse(b, 3, 5, 2.4f, 2.4f); g.FillEllipse(b, 3, 11, 2.4f, 2.4f); g.FillEllipse(b, 3, 17, 2.4f, 2.4f); break;
                case "refresh": g.DrawArc(p, 4, 4, 16, 16, -35, 295); line(new float[] { 19.4f, 2.6f, 18.8f, 7.6f, 13.8f, 7 }); break;
                case "parcel": line(new float[] { 12, 3, 20, 7.5f, 20, 16.5f, 12, 21, 4, 16.5f, 4, 7.5f, 12, 3 }); line(new float[] { 4, 7.5f, 12, 12, 20, 7.5f }); line(new float[] { 12, 12, 12, 21 }); break;
                case "download": line(new float[] { 12, 4, 12, 15 }); line(new float[] { 7, 11, 12, 16, 17, 11 }); line(new float[] { 5, 20, 19, 20 }); break;
                case "sun": ring(12, 12, 4.2f); for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(p, 12 + 7f * (float)Math.Cos(a), 12 + 7f * (float)Math.Sin(a), 12 + 9.2f * (float)Math.Cos(a), 12 + 9.2f * (float)Math.Sin(a)); } break;
                case "moon": using (var path = new GraphicsPath()) { path.AddArc(4, 4, 16, 16, 35, 270); path.AddBezier(12.1f, 4.1f, 8, 11, 13, 18, 19.1f, 15.5f); g.DrawPath(p, path); } break;
                case "clock": ring(12, 12, 8.5f); line(new float[] { 12, 7, 12, 12, 15.5f, 14 }); break;
                case "temp": box(9.5f, 3, 5, 12, 2.5f); ring(12, 17, 4); line(new float[] { 12, 10, 12, 15 }); break;
                case "grid": box(4, 4, 7, 7, 1.5f); box(13, 4, 7, 7, 1.5f); box(4, 13, 7, 7, 1.5f); box(13, 13, 7, 7, 1.5f); break;
                case "warn": line(new float[] { 12, 4, 21, 20, 3, 20, 12, 4 }); line(new float[] { 12, 10, 12, 14 }); g.FillEllipse(b, 11, 16, 2, 2); break;
                case "check": line(new float[] { 5, 12.5f, 10, 17.5f, 19, 7 }); break;
                case "cross": line(new float[] { 6.5f, 6.5f, 17.5f, 17.5f }); line(new float[] { 17.5f, 6.5f, 6.5f, 17.5f }); break;
                case "shield": line(new float[] { 12, 3, 20, 6.5f, 20, 12, 12, 21, 4, 12, 4, 6.5f, 12, 3 }); line(new float[] { 8.5f, 11.8f, 11, 14.3f, 15.5f, 9.2f }); break;
                case "zeroed": ring(12, 12, 8.2f); line(new float[] { 6.3f, 17.7f, 17.7f, 6.3f }); break;
                case "gear":
                    ring(12, 12, 3.4f); ring(12, 12, 7.4f);
                    for (int i = 0; i < 6; i++) { double a = i * Math.PI / 3; g.DrawLine(p, 12 + 7.4f * (float)Math.Cos(a), 12 + 7.4f * (float)Math.Sin(a), 12 + 10f * (float)Math.Cos(a), 12 + 10f * (float)Math.Sin(a)); }
                    break;
                case "help":
                    ring(12, 12, 8.8f);
                    g.DrawArc(p, 8.4f, 6, 7.2f, 6.6f, 160, 230); line(new float[] { 12, 12.6f, 12, 15 }); g.FillEllipse(b, 11, 17, 2, 2);
                    break;
                case "plug": line(new float[] { 9, 3, 9, 8 }); line(new float[] { 15, 3, 15, 8 }); line(new float[] { 6, 8, 18, 8, 18, 12, 12, 17, 6, 12, 6, 8 }); line(new float[] { 12, 17, 12, 21 }); break;
            }
        }
        g.Restore(state);
    }
}

static class Accents {
    // Green, amber and red already mean passed, warning and failed, so no tone here goes near them
    public static readonly string[] Names = { "Indigo", "Teal", "Magenta", "Graphite" };
    // dark fill, light fill, dark highlight, light highlight: each tone needs both themes to stay readable
    public static readonly int[,] All = {
        { 0x7C7CFF, 0x4338CA, 0xA8A4FF, 0x7C7CFF },
        { 0x2FD2C2, 0x0F766E, 0x7BE6DB, 0x2FD2C2 },
        { 0xE27BE0, 0x9D2693, 0xF0AEEF, 0xE27BE0 },
        { 0xDCE2EC, 0x2B3140, 0xFFFFFF, 0x4A5365 } };
}

// A row of colours to pick the accent from
class Palette : Control {
    public int Index;
    public event EventHandler Picked;
    int over = -1;
    public Palette() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand; TabStop = true;
    }
    int Step { get { return Height; } }
    int At(int x) { int n = x / Math.Max(1, Step); return n >= 0 && n < Accents.Names.Length ? n : -1; }
    protected override void OnMouseMove(MouseEventArgs e) { var n = At(e.X); if (n != over) { over = n; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { over = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) {
        Focus(); var n = At(e.X);
        if (n >= 0) { Index = n; Invalidate(); if (Picked != null) Picked(this, EventArgs.Empty); }
        base.OnMouseDown(e);
    }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) {
            Index = Math.Max(0, Math.Min(Accents.Names.Length - 1, Index + (e.KeyCode == Keys.Right ? 1 : -1)));
            Invalidate(); if (Picked != null) Picked(this, EventArgs.Empty);
        }
        base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Surface : Parent.BackColor);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int d = Height - Theme.U(10);
        for (int i = 0; i < Accents.Names.Length; i++) {
            int x = i * Step + Theme.U(5), y = Theme.U(5);
            var shade = Color.FromArgb(unchecked((int)0xFF000000) | Accents.All[i, Theme.Dark ? 0 : 1]);
            using (var b = new SolidBrush(shade)) g.FillEllipse(b, x, y, d, d);
            if (i == Index) using (var pen = new Pen(Theme.Fg, Theme.U(2))) g.DrawEllipse(pen, x - Theme.U(4), y - Theme.U(4), d + Theme.U(8), d + Theme.U(8));
            else if (i == over) using (var pen = new Pen(Theme.Line, Theme.U(2))) g.DrawEllipse(pen, x - Theme.U(4), y - Theme.U(4), d + Theme.U(8), d + Theme.U(8));
        }
        if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Dim) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawRectangle(pen, 0, 0, Step * Accents.Names.Length - 1, Height - 1);
    }
}

enum Kind { Secondary, Primary, Danger, Warning, Ghost }

class Btn : Button {
    public Kind Kind; public string Icon; public Func<Color> Behind;
    readonly Tween hover; bool down;
    public Btn(string text, Kind kind = Kind.Secondary, EventHandler click = null, string icon = null) {
        Kind = kind; Text = text; Icon = icon; Font = Theme.Font(13, true); Margin = new Padding(0, 0, Theme.U(8), 0); Cursor = Cursors.Hand;
        hover = new Tween(this, 0, .3);
        int w = text == "" ? Theme.U(42) : TextRenderer.MeasureText(text, Font).Width + Theme.U(icon == null ? 32 : 54);
        Size = new Size(w, Theme.U(42));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        if (click != null) Click += click;
    }
    protected override void OnMouseEnter(EventArgs e) { hover.To(1); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { down = false; hover.To(0); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) hover.Set(0); Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; var behind = Behind != null ? Behind() : Parent == null ? Theme.Bg : Parent.BackColor; g.Clear(behind);
        bool solid = Kind == Kind.Primary || Kind == Kind.Danger;
        Color fill = Kind == Kind.Primary ? Theme.Accent : Kind == Kind.Danger ? Theme.Danger : Kind == Kind.Warning ? Theme.Tint(Theme.Amber, behind, .13) : Kind == Kind.Ghost ? behind : Theme.Raised;
        Color text = solid ? Theme.On(fill) : Kind == Kind.Warning ? Theme.Amber : Theme.Fg;
        Color border = Kind == Kind.Secondary ? Theme.Line : Kind == Kind.Warning ? Theme.Tint(Theme.Amber, behind, .34) : Kind == Kind.Ghost ? behind : fill;
        if (!Enabled) { fill = Theme.Tint(Theme.Raised, behind, .5); text = Theme.Tint(Theme.Dim, behind, .45); border = Kind == Kind.Secondary ? Theme.Tint(Theme.Line, behind, .5) : fill; }
        else {
            var lift = Theme.Tint(Theme.Dark ? Color.White : Color.Black, fill, solid ? .13 : .07);
            fill = Theme.Tint(lift, fill, hover.Value);
            if (Kind == Kind.Ghost || Kind == Kind.Secondary) border = Theme.Tint(Theme.Tint(text, Theme.Line, .25), Kind == Kind.Ghost ? behind : Theme.Line, hover.Value);
            if (down) fill = Theme.Tint(Color.Black, fill, .12);
        }
        var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
        Theme.Box(g, r, 10, fill, border);
        if (Focused && ShowFocusCues) using (var p = Theme.Round(new RectangleF(3.5f, 3.5f, Width - 8, Height - 8), 8 * Theme.K)) using (var pen = new Pen(text) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, p);
        int icon = Theme.U(17), gap = Theme.U(9);
        int tw = Text == "" ? 0 : TextRenderer.MeasureText(g, Text, Font).Width;
        int total = tw + (Icon == null ? 0 : icon + (Text == "" ? 0 : gap)), x = (Width - total) / 2;
        if (Icon != null) { Icons.Draw(g, Icon, new RectangleF(x, (Height - icon) / 2f, icon, icon), text); x += icon + gap; }
        if (Text != "") TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, tw + 2, Height), text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }
}

class Check : CheckBox {
    readonly Tween tick;
    public Check(string text) {
        Text = text; Font = Theme.Font(13); Cursor = Cursors.Hand; AutoSize = false;
        tick = new Tween(this, 0, .35);
        Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.U(38), Theme.U(28));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        CheckedChanged += delegate { tick.To(Checked ? 1 : 0); };
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Bg : Parent.BackColor);
        int s = Theme.U(19), y = (Height - s) / 2; double t = tick.Value;
        Theme.Box(g, new RectangleF(1, y, s, s), 6, Theme.Tint(Theme.Accent, Theme.Surface, t), Theme.Tint(Theme.Accent, Theme.Dim, t));
        if (t > .05) Icons.Draw(g, "check", new RectangleF(2, y + 1, (s - 2) * (float)t, s - 2), Theme.On(Theme.Accent), 2.2f);
        var r = new Rectangle(s + Theme.U(10), 0, Width - s - Theme.U(10), Height);
        if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Dim) { DashStyle = DashStyle.Dot }) g.DrawRectangle(pen, r.X - 3, 2, r.Width + 1, Height - 5);
        TextRenderer.DrawText(g, Text, Font, r, Theme.Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }
}

// A text box inside a rounded frame. Sizes are given at 100% scale.
class Field : Panel {
    public readonly TextBox Box = new TextBox();
    readonly Tween focus;
    public Field(int x, int y, int width, int height, bool multiline = false) {
        SetBounds(Theme.U(x), Theme.U(y), Theme.U(width), Theme.U(height)); BackColor = Theme.Surface; DoubleBuffered = true;
        focus = new Tween(this, 0, .3);
        Box.BorderStyle = BorderStyle.None; Box.BackColor = Theme.Raised; Box.ForeColor = Theme.Fg; Box.Font = Theme.Font(13);
        Box.Multiline = multiline; Box.WordWrap = true; Box.ScrollBars = ScrollBars.None;
        Box.SetBounds(Theme.U(13), multiline ? Theme.U(10) : (Height - Box.PreferredHeight) / 2, Width - Theme.U(26), multiline ? Height - Theme.U(20) : Box.PreferredHeight);
        Box.HandleCreated += delegate { Theme.ScrollBars(Box); };
        Box.GotFocus += delegate { focus.To(1); }; Box.LostFocus += delegate { focus.To(0); };
        Controls.Add(Box);
    }
    protected override void OnPaint(PaintEventArgs e) {
        Theme.Box(e.Graphics, new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), 10, Theme.Raised, Theme.Tint(Theme.Accent, Theme.Line, focus.Value));
    }
}

// A panel that paints a card, position and size given at 100% scale
class Plate : Panel {
    public Plate(int x, int y, int w, int h, Color behind, Action<Graphics, Plate> paint) {
        SetBounds(Theme.U(x), Theme.U(y), Theme.U(w), Theme.U(h)); BackColor = behind; DoubleBuffered = true;
        Paint += delegate(object s, PaintEventArgs e) { paint(e.Graphics, this); };
    }
}

// Owner-drawn scrolling list with a slim scrollbar of its own, so every list matches
class ScrollList : Control, IWheel {
    public Func<int> Count = delegate { return 0; };
    public Action<Graphics, int, Rectangle> Row;
    public int RowHeight = 22, Pad;
    public bool Stick; // follow new rows at the bottom
    int offset, span; bool dragging, overBar; int grabbedAt, grabbedOffset;
    public ScrollList() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        TabStop = true;
    }
    int Total { get { return Count() * RowHeight + Pad * 2; } }
    int Max { get { return Math.Max(0, Total - Height); } }
    int BarX { get { return Width - Theme.U(9); } }
    public void Changed() {
        bool wasEnd = offset >= span - RowHeight; span = Max;
        if (Stick && wasEnd) offset = span;
        offset = Math.Max(0, Math.Min(span, offset)); Invalidate();
    }
    void Scroll(int by) { int was = offset; offset = Math.Max(0, Math.Min(Max, offset + by)); if (was != offset) Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Changed(); }
    public void Wheel(int delta) { Scroll(-delta * RowHeight * 3 / 120); }
    protected override void OnMouseWheel(MouseEventArgs e) { Wheel(e.Delta); base.OnMouseWheel(e); }
    protected override void OnMouseDown(MouseEventArgs e) {
        Focus();
        if (Max > 0 && e.X >= BarX - Theme.U(4)) { dragging = true; grabbedAt = e.Y; grabbedOffset = offset; }
        base.OnMouseDown(e);
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        bool over = Max > 0 && e.X >= BarX - Theme.U(4);
        if (over != overBar) { overBar = over; Invalidate(); }
        if (dragging) {
            int track = Height - Theme.U(8), thumb = Math.Max(Theme.U(28), track * Height / Math.Max(1, Total));
            int room = Math.Max(1, track - thumb);
            offset = Math.Max(0, Math.Min(Max, grabbedOffset + (e.Y - grabbedAt) * Max / room)); Invalidate();
        }
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) { dragging = false; base.OnMouseUp(e); }
    protected override void OnMouseLeave(EventArgs e) { if (overBar) { overBar = false; Invalidate(); } base.OnMouseLeave(e); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.PageUp || k == Keys.PageDown || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Up) Scroll(-RowHeight); else if (e.KeyCode == Keys.Down) Scroll(RowHeight);
        else if (e.KeyCode == Keys.PageUp) Scroll(-Height + RowHeight); else if (e.KeyCode == Keys.PageDown) Scroll(Height - RowHeight);
        else if (e.KeyCode == Keys.Home) Scroll(-Total); else if (e.KeyCode == Keys.End) Scroll(Total);
        base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(BackColor);
        int n = Count(), first = Math.Max(0, (offset - Pad) / RowHeight), last = Math.Min(n - 1, (offset + Height - Pad) / RowHeight);
        for (int i = first; i <= last; i++) {
            var r = new Rectangle(0, Pad + i * RowHeight - offset, Width - (Max > 0 ? Theme.U(14) : Theme.U(4)), RowHeight);
            if (Row != null) Row(g, i, r);
        }
        if (Max > 0) {
            int track = Height - Theme.U(8), thumb = Math.Max(Theme.U(28), track * Height / Math.Max(1, Total));
            int y = Theme.U(4) + (track - thumb) * offset / Math.Max(1, Max);
            Theme.Box(g, new RectangleF(BarX, y, Theme.U(5), thumb), 3, dragging || overBar ? Theme.Dim : Theme.Line);
        }
    }
}

// Base window for dialogs: themed background, matching title bar and a heading with an icon
class Sheet : Form {
    public Sheet(string caption, int width, int height) {
        Text = caption; ClientSize = Theme.Sz(width, height); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Surface; ForeColor = Theme.Fg; Font = Theme.Font(13); ShowInTaskbar = false; ShowIcon = false;
        KeyPreview = true;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(this, Theme.Surface); }

    public void Heading(string title, string subtitle, Color colour, string icon) {
        Controls.Add(new Plate(0, 0, (int)Math.Round(ClientSize.Width / Theme.K), 92, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(Theme.U(24), Theme.U(22), Theme.U(48), Theme.U(48)), 12, Theme.Tint(colour, Theme.Surface, .15));
            Icons.Draw(g, icon, new RectangleF(Theme.U(36), Theme.U(35), Theme.U(24), Theme.U(24)), colour);
            Theme.Text(g, title, 19.5f, true, Theme.Fg, new Rectangle(Theme.U(84), Theme.U(22), p.Width - Theme.U(94), Theme.U(27)));
            Theme.Text(g, subtitle, 12.5f, false, Theme.Dim, new Rectangle(Theme.U(85), Theme.U(50), p.Width - Theme.U(94), Theme.U(20)));
        }));
    }
    public Label Say(string text, int x, int y, int w, int h, Color? colour = null, float size = 13, bool bold = false) {
        var l = new Label { Text = text, Left = Theme.U(x), Top = Theme.U(y), Width = Theme.U(w), Height = Theme.U(h), ForeColor = colour ?? Theme.Fg, BackColor = Color.Transparent, Font = Theme.Font(size, bold), UseMnemonic = false };
        Controls.Add(l); return l;
    }
    // Right-aligned buttons along the bottom, the last one furthest right
    public void Footer(params Btn[] buttons) {
        int x = ClientSize.Width - Theme.U(24);
        for (int i = buttons.Length - 1; i >= 0; i--) { x -= buttons[i].Width; buttons[i].Location = new Point(x, ClientSize.Height - Theme.U(62)); Controls.Add(buttons[i]); x -= Theme.U(8); }
    }

    // Themed replacement for MessageBox
    public static Sheet Message(string text, string title, Color colour, string icon, bool ask) {
        int h = (int)Math.Ceiling(TextRenderer.MeasureText(text, Theme.Font(13), new Size(Theme.U(404), 0), TextFormatFlags.WordBreak).Height / Theme.K);
        var s = new Sheet("Drive Bosher", 460, 92 + Math.Max(24, h) + 104);
        s.Heading(title, "Drive Bosher", colour, icon);
        s.Say(text, 24, 98, 404, h + 14);
        var ok = new Btn(ask ? "Yes" : "OK", Kind.Primary) { DialogResult = ask ? DialogResult.Yes : DialogResult.OK };
        if (ask) { var no = new Btn("No") { DialogResult = DialogResult.No }; s.Footer(no, ok); s.CancelButton = no; s.AcceptButton = ok; }
        else { s.Footer(ok); s.AcceptButton = ok; s.CancelButton = ok; }
        return s;
    }
}

static class Msg {
    public static void Info(IWin32Window owner, string text, string title = "Just so you know") {
        using (var s = Sheet.Message(text, title, Theme.Accent, "drive", false)) { if (owner == null) s.StartPosition = FormStartPosition.CenterScreen; s.ShowDialog(owner); }
    }
    public static bool Ask(IWin32Window owner, string text, string title) {
        using (var s = Sheet.Message(text, title, Theme.Amber, "warn", true)) return s.ShowDialog(owner) == DialogResult.Yes;
    }
}

// A small card that slides in when a job finishes, and goes away on its own
class Toast : Control {
    string title = "", body = ""; string icon = "check"; Color colour;
    readonly Tween slide; readonly Timer life = new Timer { Interval = 9000 };
    public Toast() {
        colour = Theme.Green; slide = new Tween(this, 0, .22);
        Size = Theme.Sz(352, 78); Cursor = Cursors.Hand; Visible = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        life.Tick += delegate { life.Stop(); Hide_(); };
    }
    public void Pop(string heading, string text, Color c, string symbol) {
        title = heading; body = text; colour = c; icon = symbol;
        Visible = true; BringToFront(); slide.Set(0); slide.To(1); Place();
        life.Stop(); life.Start();
        Motion.Run(delegate { Place(); return slide.Value < .999; });
        Invalidate();
    }
    public void Hide_() { slide.To(0); Motion.Run(delegate { Place(); if (slide.Value < .01) Visible = false; return slide.Value > .005; }); }
    protected override void OnClick(EventArgs e) { life.Stop(); Hide_(); base.OnClick(e); }
    void Place() {
        if (Parent == null) return;
        int travel = Theme.U(26);
        Location = new Point(Parent.ClientSize.Width - Width - Theme.U(28), Parent.ClientSize.Height - Height - Theme.U(24) + (int)Math.Round((1 - slide.Value) * travel));
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Bg : Parent.BackColor);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Theme.Card(g, r, 14, true);
        Theme.Box(g, new RectangleF(Theme.U(16), Theme.U(19), Theme.U(40), Theme.U(40)), 12, Theme.Tint(colour, Theme.Surface, .16));
        Icons.Draw(g, icon, new RectangleF(Theme.U(25), Theme.U(28), Theme.U(22), Theme.U(22)), colour);
        Theme.Text(g, title, 14, true, Theme.Fg, new Rectangle(Theme.U(68), Theme.U(18), Width - Theme.U(84), Theme.U(21)));
        Theme.Text(g, body, 12, false, Theme.Dim, new Rectangle(Theme.U(68), Theme.U(40), Width - Theme.U(84), Theme.U(20)));
    }
    protected override void Dispose(bool disposing) { if (disposing) life.Dispose(); base.Dispose(disposing); }
}

// A heading in the drive list. The archive one folds away.
class Group : Control {
    public string Label = ""; public int N; public bool Foldable, Open = true, Warn; public int Indent;
    public Action Toggle, Remove;
    readonly Tween turn, hover;
    public Group(string label, bool foldable) {
        Label = label; Foldable = foldable; Size = Theme.Sz(248, 34); Margin = new Padding(Theme.U(16), Theme.U(16), 0, Theme.U(4));
        turn = new Tween(this, 1, .3); hover = new Tween(this, 0, .3);
        Cursor = foldable ? Cursors.Hand : Cursors.Default; TabStop = foldable;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
    }
    void Flip() { if (!Foldable) return; Open = !Open; turn.To(Open ? 1 : 0); if (Toggle != null) Toggle(); Invalidate(); }
    Rectangle CrossBox { get { return new Rectangle(Width - Theme.U(48), (Height - Theme.U(22)) / 2, Theme.U(22), Theme.U(22)); } }
    protected override void OnMouseClick(MouseEventArgs e) {
        Focus();
        if (Remove != null && CrossBox.Contains(e.Location)) { Remove(); return; }
        if (Foldable) Flip();
        base.OnMouseClick(e);
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        var over = Remove != null && CrossBox.Contains(e.Location);
        if (over != onCross) { onCross = over; Invalidate(); }
        base.OnMouseMove(e);
    }
    bool onCross;
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) Flip(); base.OnKeyDown(e); }
    protected override void OnMouseEnter(EventArgs e) { if (Foldable) hover.To(1); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover.To(0); onCross = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Theme.Side); var U = (Func<float, int>)Theme.U;
        var colour = Theme.Tint(Theme.Fg, Theme.Dim, hover.Value);
        Theme.Text(g, Foldable && Indent > 0 ? Label : Theme.Spaced(Label), Indent > 0 ? 12f : 10.5f, true, colour, new Rectangle(U(13) + Indent, 0, Width - U(70) - Indent, Height), TextFormatFlags.VerticalCenter);
        var count = N.ToString();
        int w = Theme.Width(g, count, 10.5f, true) + U(14);
        int cx = Width - U(16) - (Foldable ? U(22) : 0) - (Remove != null ? U(26) : 0) - w;
        // an amber dot marks a day that holds a drive which did not finish clean
        if (Warn) {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Amber)) g.FillEllipse(b, cx - U(14), (Height - U(7)) / 2f, U(7), U(7));
        }
        Theme.Box(g, new RectangleF(cx, (Height - U(18)) / 2f, w, U(18)), 9, Theme.Raised);
        Theme.Text(g, count, 10.5f, true, Theme.Dim, new Rectangle(cx, 0, w, Height), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (Remove != null && (hover.Value > .5 || onCross)) {
            var box = CrossBox;
            if (onCross) Theme.Box(g, box, 6, Theme.Tint(Theme.Red, Theme.Side, .16));
            Icons.Draw(g, "cross", new RectangleF(box.X + U(5), box.Y + U(5), U(12), U(12)), onCross ? Theme.Red : Theme.Dim, 2.2f);
        }
        if (Foldable) {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var state = g.Save();
            g.TranslateTransform(Width - U(22), Height / 2f);
            g.RotateTransform((float)(turn.Value * 90 - 90));
            using (var pen = new Pen(colour, U(1.7f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(-U(4), -U(2.5f)), new PointF(0, U(2.5f)), new PointF(U(4), -U(2.5f)) });
            g.Restore(state);
        }
        if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Accent) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
    }
}

// Anything that scrolls. The filter below sends the wheel to whichever one is under the pointer.
interface IWheel { void Wheel(int delta); }

class Wheels : IMessageFilter {
    public bool PreFilterMessage(ref Message m) {
        if (m.Msg != 0x020A) return false; // WM_MOUSEWHEEL
        int l = unchecked((int)(long)m.LParam);
        var at = new Point(unchecked((short)(l & 0xFFFF)), unchecked((short)((l >> 16) & 0xFFFF)));
        int delta = unchecked((short)((long)m.WParam >> 16));
        try {
        foreach (Form f in Application.OpenForms) {
            if (!f.Visible || !f.Bounds.Contains(at)) continue;
            Control c = f, below;
            while ((below = c.GetChildAtPoint(c.PointToClient(at))) != null && below != c) c = below;
            while (c != null && !(c is IWheel)) c = c.Parent;
            if (c == null) continue;
            ((IWheel)c).Wheel(delta);
            return true;
        }
        } catch (Exception) { } // a form closing mid-scroll is not worth a crash
        return false;
    }
}

// Holds one tall control and scrolls it, with a scrollbar drawn in the app's own style
class Scroller : Panel, IWheel {
    Control inner; int offset, step = 40;
    bool dragging, onBar; int grabbedAt, grabbedOffset;
    public Scroller() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    public void Hold(Control c, int rowStep) {
        inner = c; step = rowStep; Controls.Add(c);
        c.SizeChanged += delegate { Lay(); };
        Lay();
    }
    int Max { get { return inner == null ? 0 : Math.Max(0, inner.Height - Height); } }
    int BarX { get { return Width - Theme.U(10); } }
    void Lay() {
        if (inner == null) return;
        offset = Math.Max(0, Math.Min(Max, offset));
        inner.Location = new Point(0, -offset);
        Invalidate();
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Lay(); }
    public void Wheel(int delta) { offset -= delta * step * 2 / 120; Lay(); }
    protected override void OnMouseDown(MouseEventArgs e) {
        if (Max > 0 && e.X >= BarX - Theme.U(4)) { dragging = true; grabbedAt = e.Y; grabbedOffset = offset; }
        base.OnMouseDown(e);
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        bool over = Max > 0 && e.X >= BarX - Theme.U(4);
        if (over != onBar) { onBar = over; Invalidate(); }
        if (dragging && inner != null) {
            int track = Height - Theme.U(8), thumb = Math.Max(Theme.U(30), track * Height / Math.Max(1, inner.Height));
            offset = grabbedOffset + (e.Y - grabbedAt) * Max / Math.Max(1, track - thumb);
            Lay();
        }
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) { dragging = false; base.OnMouseUp(e); }
    protected override void OnMouseLeave(EventArgs e) { if (onBar) { onBar = false; Invalidate(); } base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(BackColor);
        if (Max <= 0 || inner == null) return;
        int track = Height - Theme.U(8), thumb = Math.Max(Theme.U(30), track * Height / inner.Height);
        int y = Theme.U(4) + (track - thumb) * offset / Math.Max(1, Max);
        Theme.Box(g, new RectangleF(BarX, y, Theme.U(5), thumb), 3, dragging || onBar ? Theme.Dim : Theme.Line);
    }
}

// What the user has chosen, kept in a small text file next to the results
class Prefs {
    public bool Dark = true, Sound = true, Flash = true, Heat = true, HoldRestart = true, CheckUpdates = true;
    public int Warm = 50, Hot = 60, Tone;
    public string Who = "", Org = "";
    string file;
    public static Prefs Load(string path) {
        var p = new Prefs { file = path };
        try {
            foreach (var line in File.ReadAllLines(path)) {
                var bits = line.Split('=');
                if (bits.Length != 2) continue;
                var v = bits[1].Trim();
                switch (bits[0].Trim()) {
                    case "theme": p.Dark = v != "light"; break;
                    case "sound": p.Sound = v == "on"; break;
                    case "flash": p.Flash = v == "on"; break;
                    case "heat": p.Heat = v == "on"; break;
                    case "restart": p.HoldRestart = v == "hold"; break;
                    case "warm": p.Warm = Number(v, 50, 30, 70); break;
                    case "hot": p.Hot = Number(v, 60, 35, 80); break;
                    case "who": p.Who = Clean(v); break;
                    case "org": p.Org = Clean(v); break;
                    case "updates": p.CheckUpdates = v == "on"; break;
                    case "tone": p.Tone = Number(v, 0, 0, Accents.Names.Length - 1); break;
                }
            }
        } catch { }
        if (p.Hot <= p.Warm) p.Hot = Math.Min(80, p.Warm + 5);
        Theme.Dark = p.Dark; Theme.Tone = p.Tone;
        return p;
    }
    // Newlines and equals signs would break the file back open as different settings
    static string Clean(string s) {
        var t = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('=', ' ').Trim();
        return t.Length > 60 ? t.Substring(0, 60) : t;
    }
    static int Number(string s, int fallback, int low, int high) {
        int n;
        return int.TryParse(s, out n) && n >= low && n <= high ? n : fallback;
    }
    public void Save() {
        Dark = Theme.Dark;
        try {
            File.WriteAllText(file, "theme=" + (Dark ? "dark" : "light") + "\nsound=" + (Sound ? "on" : "off") + "\nflash=" + (Flash ? "on" : "off")
                + "\nheat=" + (Heat ? "on" : "off") + "\nrestart=" + (HoldRestart ? "hold" : "allow") + "\nwarm=" + Warm + "\nhot=" + Hot
                + "\nwho=" + Clean(Who) + "\norg=" + Clean(Org) + "\ntone=" + Tone + "\nupdates=" + (CheckUpdates ? "on" : "off") + "\n");
        } catch { }
    }
}

// A row of choices where exactly one is picked
class Segment : Control {
    public string[] Titles = new string[0], Notes = new string[0];
    public int Index;
    public event EventHandler Picked;
    int over = -1;
    public Segment() {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand; TabStop = true;
    }
    int At(int x) { return Titles.Length == 0 ? -1 : Math.Max(0, Math.Min(Titles.Length - 1, x * Titles.Length / Math.Max(1, Width))); }
    protected override void OnMouseMove(MouseEventArgs e) { var n = At(e.X); if (n != over) { over = n; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { over = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); Index = At(e.X); Invalidate(); if (Picked != null) Picked(this, EventArgs.Empty); base.OnMouseDown(e); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right) {
            Index = Math.Max(0, Math.Min(Titles.Length - 1, Index + (e.KeyCode == Keys.Right ? 1 : -1)));
            Invalidate(); if (Picked != null) Picked(this, EventArgs.Empty);
        }
        base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Surface : Parent.BackColor);
        Theme.Box(g, new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), 10, Theme.Raised, Theme.Line);
        int each = Width / Math.Max(1, Titles.Length);
        for (int i = 0; i < Titles.Length; i++) {
            var box = new Rectangle(i * each + Theme.U(4), Theme.U(4), each - Theme.U(8), Height - Theme.U(8));
            bool on = i == Index;
            if (on) Theme.Box(g, box, 8, Theme.Tint(Theme.Accent, Theme.Raised, .2), Theme.Accent);
            else if (i == over) Theme.Box(g, box, 8, Theme.Tint(Theme.Fg, Theme.Raised, .05));
            Theme.Text(g, Titles[i], 12.5f, true, on ? Theme.Accent : Theme.Fg,
                new Rectangle(box.X, box.Y + Theme.U(7), box.Width, Theme.U(18)), TextFormatFlags.HorizontalCenter);
            if (i < Notes.Length) Theme.Text(g, Notes[i], 11, false, Theme.Dim,
                new Rectangle(box.X + Theme.U(4), box.Y + Theme.U(25), box.Width - Theme.U(8), Theme.U(16)), TextFormatFlags.HorizontalCenter);
        }
        if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Dim) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawRectangle(pen, 2, 2, Width - 5, Height - 5);
    }
}

// A quiet line or two in the drive list: the empty state, and the tally under the archive
class Note_ : Control {
    public string Head = "", Body = "", Glyph = "";
    public Note_(string head, string body, string glyph) {
        Head = head; Body = body; Glyph = glyph;
        Size = Theme.Sz(248, body == "" ? 34 : 56); Margin = new Padding(Theme.U(16), Theme.U(2), 0, Theme.U(8));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Theme.Side); var U = (Func<float, int>)Theme.U;
        Theme.Box(g, new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), 11, Theme.Side, Theme.Line);
        int x = U(14);
        if (Glyph != "") { g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; Icons.Draw(g, Glyph, new RectangleF(x, (Height - U(16)) / 2f, U(16), U(16)), Theme.Dim, 1.8f); x += U(24); }
        if (Body == "") Theme.Text(g, Head, 11.5f, false, Theme.Dim, new Rectangle(x, 0, Width - x - U(12), Height), TextFormatFlags.VerticalCenter);
        else {
            Theme.Text(g, Head, 12f, true, Theme.Fg, new Rectangle(x, U(10), Width - x - U(12), U(18)));
            Theme.Text(g, Body, 11.5f, false, Theme.Dim, new Rectangle(x, U(29), Width - x - U(12), U(18)));
        }
    }
}
