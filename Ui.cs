// Drive Bosher: design system - theme, scaling, icons and the controls every window is built from
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Theme {
    public static bool Dark = true;
    public static float K = 1f; // display scale: 1.0 at 100%, 1.5 at 150%
    public static int U(float v) { return (int)Math.Round(v * K); }
    public static Size Sz(int w, int h) { return new Size(U(w), U(h)); }

    public static Color Bg { get { return C(0x0A0C10, 0xF5F6F8); } }
    public static Color Side { get { return C(0x0F1218, 0xFFFFFF); } }
    public static Color Surface { get { return C(0x13171F, 0xFFFFFF); } }
    public static Color Raised { get { return C(0x1B212C, 0xF1F3F7); } }
    public static Color Line { get { return C(0x232A36, 0xE4E7ED); } }
    public static Color Fg { get { return C(0xF2F4F8, 0x0F172A); } }
    public static Color Dim { get { return C(0x8A94A7, 0x667085); } }
    public static Color Accent { get { return C(0x5B8CFF, 0x2F5FE0); } }
    public static Color Purple { get { return C(0xA98BFF, 0x6D3FD9); } }
    public static Color Green { get { return C(0x34D399, 0x0E7C55); } }
    public static Color Amber { get { return C(0xFBBF4C, 0x98600A); } }
    public static Color Red { get { return C(0xFB7185, 0xC0283D); } }
    public static Color Danger { get { return C(0xD9364E, 0xC4283F); } }
    static Color C(int dark, int light) { return Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light)); }
    public static Color Tint(Color c, Color over, double a) {
        return Color.FromArgb((int)(over.R + (c.R - over.R) * a), (int)(over.G + (c.G - over.G) * a), (int)(over.B + (c.B - over.B) * a));
    }

    public static Font Font(float px, bool bold = false) { return new Font(bold ? "Segoe UI Semibold" : "Segoe UI", px * K, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
    public static void Text(Graphics g, string s, float px, bool bold, Color colour, Rectangle r, TextFormatFlags flags = TextFormatFlags.Left) {
        using (var f = Font(px, bold)) TextRenderer.DrawText(g, s, f, r, colour, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    public static GraphicsPath Round(RectangleF r, float radius) {
        var p = new GraphicsPath(); float d = radius * 2;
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
    public static void Card(Graphics g, Rectangle r, float radius = 16) {
        if (!Dark) for (int i = 4; i > 0; i--) Box(g, new RectangleF(r.X - i + 1, r.Y + 2, r.Width + 2 * i - 2, r.Height + i - 1), radius + i, Color.FromArgb(7, 16, 24, 40));
        Box(g, new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1.5f, r.Height - 1.5f), radius, Surface, Line);
    }

    public static void Load(string file) { try { Dark = File.ReadAllText(file).Trim() != "light"; } catch { } }
    public static void Save(string file) { try { File.WriteAllText(file, Dark ? "dark" : "light"); } catch { } }

    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    public static void Scale() {
        try { SetProcessDPIAware(); } catch { }
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) K = Math.Max(1f, Math.Min(2.5f, g.DpiX / 96f));
    }

    // Title bar and scroll bars to match, on Windows 10 and 11. Cosmetic, so failure is ignored.
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
    static void Attribute(IntPtr h, int id, int value) { DwmSetWindowAttribute(h, id, ref value, 4); }
    static int Ref(Color c) { return c.R | c.G << 8 | c.B << 16; }
    public static void TitleBar(Form f, Color caption) { try { Attribute(f.Handle, 20, Dark ? 1 : 0); Attribute(f.Handle, 35, Ref(caption)); Attribute(f.Handle, 36, Ref(Fg)); } catch { } }
    public static void ScrollBars(Control c) { try { SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }
}

// Line icons drawn on a 24 x 24 grid, so they stay sharp at any scale
static class Icons {
    public static void Draw(Graphics g, string name, RectangleF r, Color c) {
        var state = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(r.X, r.Y); g.ScaleTransform(r.Width / 24f, r.Height / 24f);
        using (var p = new Pen(c, 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) using (var b = new SolidBrush(c)) {
            Action<float[]> line = v => { var pts = new PointF[v.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(v[2 * i], v[2 * i + 1]); g.DrawLines(p, pts); };
            Action<float, float, float> ring = (x, y, rad) => g.DrawEllipse(p, x - rad, y - rad, 2 * rad, 2 * rad);
            Action<float, float, float, float, float> box = (x, y, w, h, rad) => { using (var path = Theme.Round(new RectangleF(x, y, w, h), rad)) g.DrawPath(p, path); };
            switch (name) {
                case "drive": box(3, 4, 18, 16, 3); line(new float[] { 3, 14, 21, 14 }); g.FillEllipse(b, 6, 16, 2.4f, 2.4f); line(new float[] { 12, 17, 17, 17 }); break;
                case "bolt": line(new float[] { 13, 3, 5, 14, 11, 14, 10, 21, 19, 10, 13, 10, 13, 3 }); break;
                case "pulse": line(new float[] { 3, 12, 7, 12, 10, 5, 14, 19, 17, 12, 21, 12 }); break;
                case "erase": line(new float[] { 4, 7, 20, 7 }); line(new float[] { 9, 7, 9, 4, 15, 4, 15, 7 }); line(new float[] { 6, 7, 7, 20, 17, 20, 18, 7 }); line(new float[] { 10, 11, 10, 16 }); line(new float[] { 14, 11, 14, 16 }); break;
                case "stop": box(6, 6, 12, 12, 2); break;
                case "heart": using (var path = new GraphicsPath()) { path.AddBezier(12, 20, 2, 14, 2, 5, 8, 5); path.AddBezier(8, 5, 10, 5, 11.5f, 6.5f, 12, 8); path.AddBezier(12, 8, 12.5f, 6.5f, 14, 5, 16, 5); path.AddBezier(16, 5, 22, 5, 22, 14, 12, 20); g.DrawPath(p, path); } break;
                case "file": line(new float[] { 14, 3, 6, 3, 6, 21, 18, 21, 18, 7, 14, 3, 14, 7, 18, 7 }); line(new float[] { 9, 13, 15, 13 }); line(new float[] { 9, 17, 15, 17 }); break;
                case "tag": line(new float[] { 3, 12, 3, 4, 11, 4, 21, 14, 13, 21, 3, 12 }); ring(7.5f, 8.5f, 1.2f); break;
                case "list": line(new float[] { 9, 6, 20, 6 }); line(new float[] { 9, 12, 20, 12 }); line(new float[] { 9, 18, 20, 18 }); g.FillEllipse(b, 3, 5, 2.4f, 2.4f); g.FillEllipse(b, 3, 11, 2.4f, 2.4f); g.FillEllipse(b, 3, 17, 2.4f, 2.4f); break;
                case "refresh": g.DrawArc(p, 4, 4, 16, 16, -40, 300); line(new float[] { 19, 3, 18.5f, 7.5f, 14, 7 }); break;
                case "download": line(new float[] { 12, 4, 12, 15 }); line(new float[] { 7, 11, 12, 16, 17, 11 }); line(new float[] { 5, 20, 19, 20 }); break;
                case "sun": ring(12, 12, 4); for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(p, 12 + 7 * (float)Math.Cos(a), 12 + 7 * (float)Math.Sin(a), 12 + 9 * (float)Math.Cos(a), 12 + 9 * (float)Math.Sin(a)); } break;
                case "moon": using (var path = new GraphicsPath()) { path.AddArc(4, 4, 16, 16, 30, 270); path.AddBezier(12, 4, 8, 11, 13, 18, 18.9f, 16); g.DrawPath(p, path); } break;
                case "clock": ring(12, 12, 8.5f); line(new float[] { 12, 7, 12, 12, 15.5f, 14 }); break;
                case "temp": box(10, 3, 4, 13, 2); ring(12, 17, 4); line(new float[] { 12, 10, 12, 15 }); break;
                case "grid": box(4, 4, 7, 7, 1.5f); box(13, 4, 7, 7, 1.5f); box(4, 13, 7, 7, 1.5f); box(13, 13, 7, 7, 1.5f); break;
                case "warn": line(new float[] { 12, 4, 21, 20, 3, 20, 12, 4 }); line(new float[] { 12, 10, 12, 14 }); g.FillEllipse(b, 11, 16, 2, 2); break;
                case "check": line(new float[] { 5, 12.5f, 10, 17.5f, 19, 7 }); break;
                case "cross": line(new float[] { 6, 6, 18, 18 }); line(new float[] { 18, 6, 6, 18 }); break;
            }
        }
        g.Restore(state);
    }
}

enum Kind { Secondary, Primary, Danger, Warning, Ghost }

class Btn : Button {
    public Kind Kind; public string Icon; public Func<Color> Behind; bool hover, down;
    public Btn(string text, Kind kind = Kind.Secondary, EventHandler click = null, string icon = null) {
        Kind = kind; Text = text; Icon = icon; Font = Theme.Font(13, true); Margin = new Padding(0, 0, Theme.U(8), 0); Cursor = Cursors.Hand;
        int w = text == "" ? Theme.U(40) : TextRenderer.MeasureText(text, Font).Width + Theme.U(icon == null ? 30 : 52);
        Size = new Size(w, Theme.U(40));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        if (click != null) Click += click;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; var behind = Behind != null ? Behind() : Parent == null ? Theme.Bg : Parent.BackColor; g.Clear(behind);
        bool solid = Kind == Kind.Primary || Kind == Kind.Danger;
        Color fill = Kind == Kind.Primary ? Theme.Accent : Kind == Kind.Danger ? Theme.Danger : Kind == Kind.Warning ? Theme.Tint(Theme.Amber, behind, .14) : Kind == Kind.Ghost ? behind : Theme.Raised;
        Color text = solid ? Color.White : Kind == Kind.Warning ? Theme.Amber : Theme.Fg;
        Color border = Kind == Kind.Secondary ? Theme.Line : Kind == Kind.Warning ? Theme.Tint(Theme.Amber, behind, .35) : fill;
        if (!Enabled) { fill = Theme.Tint(Theme.Raised, behind, .5); text = Theme.Tint(Theme.Dim, behind, .5); border = fill; }
        else if (down) fill = Theme.Tint(Color.Black, fill, .14);
        else if (hover) { fill = Theme.Tint(Theme.Dark ? Color.White : Color.Black, fill, solid ? .10 : .06); if (Kind == Kind.Ghost) border = fill; }
        var r = new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f);
        Theme.Box(g, r, 10, fill, border);
        if (Focused && ShowFocusCues) using (var p = Theme.Round(new RectangleF(3, 3, Width - 7, Height - 7), Theme.U(8))) using (var pen = new Pen(text)) { pen.DashStyle = DashStyle.Dot; g.DrawPath(pen, p); }
        int icon = Theme.U(17), gap = Theme.U(8);
        int tw = Text == "" ? 0 : TextRenderer.MeasureText(g, Text, Font).Width;
        int total = tw + (Icon == null ? 0 : icon + (Text == "" ? 0 : gap)), x = (Width - total) / 2;
        if (Icon != null) { Icons.Draw(g, Icon, new RectangleF(x, (Height - icon) / 2f, icon, icon), text); x += icon + gap; }
        if (Text != "") TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, tw + 2, Height), text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

class Check : CheckBox {
    public Check(string text) {
        Text = text; Font = Theme.Font(13); Cursor = Cursors.Hand; AutoSize = false;
        Size = new Size(TextRenderer.MeasureText(text, Font).Width + Theme.U(36), Theme.U(26));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Bg : Parent.BackColor);
        int s = Theme.U(18), y = (Height - s) / 2;
        Theme.Box(g, new RectangleF(1, y, s, s), 5, Checked ? Theme.Accent : Theme.Surface, Checked ? Theme.Accent : Theme.Dim);
        if (Checked) Icons.Draw(g, "check", new RectangleF(2, y + 1, s - 2, s - 2), Color.White);
        var r = new Rectangle(s + Theme.U(9), 0, Width - s - Theme.U(9), Height);
        if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Dim)) { pen.DashStyle = DashStyle.Dot; g.DrawRectangle(pen, r.X - 3, 2, r.Width + 1, Height - 5); }
        TextRenderer.DrawText(g, Text, Font, r, Theme.Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

// A text box inside a rounded frame. Sizes are given at 100% scale.
class Field : Panel {
    public readonly TextBox Box = new TextBox();
    public Field(int x, int y, int width, int height, bool multiline = false) {
        SetBounds(Theme.U(x), Theme.U(y), Theme.U(width), Theme.U(height)); BackColor = Theme.Surface; DoubleBuffered = true;
        Box.BorderStyle = BorderStyle.None; Box.BackColor = Theme.Raised; Box.ForeColor = Theme.Fg; Box.Font = Theme.Font(13);
        Box.Multiline = multiline; Box.ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None;
        Box.SetBounds(Theme.U(12), multiline ? Theme.U(9) : (Height - Box.PreferredHeight) / 2, Width - Theme.U(24), multiline ? Height - Theme.U(18) : Box.PreferredHeight);
        Box.HandleCreated += delegate { Theme.ScrollBars(Box); };
        Controls.Add(Box);
    }
    protected override void OnPaint(PaintEventArgs e) { Theme.Box(e.Graphics, new RectangleF(.5f, .5f, Width - 1.5f, Height - 1.5f), 10, Theme.Raised, Theme.Line); }
}

// A panel that paints a card, position and size given at 100% scale
class Plate : Panel {
    public Plate(int x, int y, int w, int h, Color behind, Action<Graphics, Plate> paint) {
        SetBounds(Theme.U(x), Theme.U(y), Theme.U(w), Theme.U(h)); BackColor = behind; DoubleBuffered = true;
        Paint += delegate(object s, PaintEventArgs e) { paint(e.Graphics, this); };
    }
}

// Base window for dialogs: themed background, matching title bar and a heading with an icon
class Sheet : Form {
    public Sheet(string caption, int width, int height) {
        Text = caption; ClientSize = Theme.Sz(width, height); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Surface; ForeColor = Theme.Fg; Font = Theme.Font(13); ShowInTaskbar = false; ShowIcon = false;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(this, Theme.Surface); }

    public void Heading(string title, string subtitle, Color colour, string icon) {
        Controls.Add(new Plate(0, 0, (int)(ClientSize.Width / Theme.K), 88, Theme.Surface, (g, p) => {
            Theme.Box(g, new RectangleF(Theme.U(24), Theme.U(22), Theme.U(46), Theme.U(46)), 14, Theme.Tint(colour, Theme.Surface, .16));
            Icons.Draw(g, icon, new RectangleF(Theme.U(35), Theme.U(33), Theme.U(24), Theme.U(24)), colour);
            Theme.Text(g, title, 19, true, Theme.Fg, new Rectangle(Theme.U(82), Theme.U(21), p.Width - Theme.U(90), Theme.U(26)));
            Theme.Text(g, subtitle, 12.5f, false, Theme.Dim, new Rectangle(Theme.U(83), Theme.U(49), p.Width - Theme.U(90), Theme.U(20)));
        }));
    }
    public Label Say(string text, int x, int y, int w, int h, Color? colour = null, float size = 13, bool bold = false) {
        var l = new Label { Text = text, Left = Theme.U(x), Top = Theme.U(y), Width = Theme.U(w), Height = Theme.U(h), ForeColor = colour ?? Theme.Fg, BackColor = Color.Transparent, Font = Theme.Font(size, bold), UseMnemonic = false };
        Controls.Add(l); return l;
    }
    // Right-aligned buttons along the bottom, the last one furthest right
    public void Footer(params Btn[] buttons) {
        int x = ClientSize.Width - Theme.U(24);
        for (int i = buttons.Length - 1; i >= 0; i--) { x -= buttons[i].Width; buttons[i].Location = new Point(x, ClientSize.Height - Theme.U(60)); Controls.Add(buttons[i]); x -= Theme.U(8); }
    }

    // Themed replacement for MessageBox
    public static Sheet Message(string text, string title, Color colour, string icon, bool ask) {
        int h; using (var f = Theme.Font(13)) h = (int)Math.Ceiling(TextRenderer.MeasureText(text, f, new Size(Theme.U(412), 0), TextFormatFlags.WordBreak).Height / Theme.K);
        var s = new Sheet("Drive Bosher", 460, 88 + h + 100);
        s.Heading(title, "Drive Bosher", colour, icon);
        s.Say(text, 24, 94, 412, h + 12);
        var ok = new Btn(ask ? "Yes" : "OK", Kind.Primary) { DialogResult = ask ? DialogResult.Yes : DialogResult.OK };
        if (ask) { var no = new Btn("No") { DialogResult = DialogResult.No }; s.Footer(no, ok); s.CancelButton = no; }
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
