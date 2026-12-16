// Drive Bosher: light and dark theme, and the controls every window is built from
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Theme {
    public static bool Dark = true;
    public static Color Bg { get { return C(0x0B0F17, 0xF3F5F9); } }
    public static Color Surface { get { return C(0x141A26, 0xFFFFFF); } }
    public static Color Raised { get { return C(0x1C2433, 0xF0F3F8); } }
    public static Color Line { get { return C(0x273144, 0xDFE4EC); } }
    public static Color Fg { get { return C(0xEEF2F8, 0x111827); } }
    public static Color Dim { get { return C(0x93A0B5, 0x5B6577); } }
    public static Color Accent { get { return C(0x4F8CFF, 0x2563EB); } }
    public static Color Purple { get { return C(0xB794FF, 0x7C3AED); } }
    public static Color Green { get { return C(0x3DD68C, 0x0F7B4A); } }
    public static Color Amber { get { return C(0xFFB84D, 0x9A5B00); } }
    public static Color Red { get { return C(0xFF6B6B, 0xC42B2B); } }
    public static Color Danger { get { return C(0xD93D42, 0xC42B2B); } }
    static Color C(int dark, int light) { return Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light)); }
    public static Color Tint(Color c, Color over, double amount) {
        return Color.FromArgb((int)(over.R + (c.R - over.R) * amount), (int)(over.G + (c.G - over.G) * amount), (int)(over.B + (c.B - over.B) * amount));
    }

    public static Font Font(float px, bool bold = false) { return new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }

    public static GraphicsPath Round(RectangleF r, float radius) {
        var p = new GraphicsPath(); float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color? border = null) {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = Round(r, radius)) {
            using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            if (border != null) using (var pen = new Pen(border.Value)) g.DrawPath(pen, p);
        }
    }

    public static void Load(string file) { try { Dark = File.ReadAllText(file).Trim() != "light"; } catch { } }
    public static void Save(string file) { try { File.WriteAllText(file, Dark ? "dark" : "light"); } catch { } }

    // Dark title bar and scroll bars on Windows 10 and 11. Cosmetic, so failure is ignored.
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
    public static void TitleBar(Form f) { try { int on = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch { } }
    public static void ScrollBars(Control c) { try { SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }
}

enum Kind { Secondary, Primary, Danger, Warning }

class Btn : Button {
    public Kind Kind; bool hover, down;
    public Btn(string text, Kind kind = Kind.Secondary, EventHandler click = null) {
        Kind = kind; Text = text; Font = Theme.Font(12.5f, true); Height = 34; Margin = new Padding(0, 0, 8, 0); Cursor = Cursors.Hand;
        Width = TextRenderer.MeasureText(text, Font).Width + 26;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        if (click != null) Click += click;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Bg : Parent.BackColor);
        Color fill = Kind == Kind.Primary ? Theme.Accent : Kind == Kind.Danger ? Theme.Danger : Kind == Kind.Warning ? Theme.Tint(Theme.Amber, Theme.Surface, 0.16) : Theme.Raised;
        Color text = Kind == Kind.Primary || Kind == Kind.Danger ? Color.White : Kind == Kind.Warning ? Theme.Amber : Theme.Fg;
        Color border = Kind == Kind.Secondary ? Theme.Line : Kind == Kind.Warning ? Theme.Tint(Theme.Amber, Theme.Surface, 0.45) : fill;
        if (!Enabled) { fill = Theme.Tint(Theme.Raised, Theme.Surface, 0.45); text = Theme.Tint(Theme.Dim, Theme.Surface, 0.55); border = Theme.Tint(Theme.Line, Theme.Surface, 0.7); }
        else if (down) fill = Theme.Tint(Color.Black, fill, 0.14);
        else if (hover) fill = Theme.Tint(Theme.Dark ? Color.White : Color.Black, fill, 0.08);
        Theme.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8, fill, border);
        if (Focused && ShowFocusCues) using (var p = Theme.Round(new RectangleF(3, 3, Width - 7, Height - 7), 6)) using (var pen = new Pen(text)) { pen.DashStyle = DashStyle.Dot; g.DrawPath(pen, p); }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// A tick box, or an on/off switch for the theme
class Check : CheckBox {
    readonly bool asSwitch;
    public Check(string text, bool toggle = false) {
        asSwitch = toggle; Text = text; Font = Theme.Font(13); Height = 26; Cursor = Cursors.Hand; AutoSize = false;
        Width = TextRenderer.MeasureText(text, Font).Width + (toggle ? 50 : 32);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics; g.Clear(Parent == null ? Theme.Bg : Parent.BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
        int x;
        if (asSwitch) {
            Theme.Box(g, new RectangleF(1, 4, 36, 18), 9, Checked ? Theme.Accent : Theme.Line);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, Checked ? 21 : 3, 6, 14, 14);
            x = 44;
        } else {
            Theme.Box(g, new RectangleF(1, 4, 17, 17), 5, Checked ? Theme.Accent : Theme.Surface, Checked ? Theme.Accent : Theme.Dim);
            if (Checked) using (var pen = new Pen(Color.White, 2.2f)) g.DrawLines(pen, new[] { new PointF(5, 13), new PointF(8.5f, 16.5f), new PointF(14.5f, 9) });
            x = 26;
        }
        if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Dim)) { pen.DashStyle = DashStyle.Dot; g.DrawRectangle(pen, x - 3, 2, Width - x + 1, Height - 5); }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height), Theme.Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

// A text box inside a rounded frame
class Field : Panel {
    public readonly TextBox Box = new TextBox();
    public Field(int x, int y, int width, int height, bool multiline = false) {
        SetBounds(x, y, width, height); BackColor = Theme.Surface; DoubleBuffered = true;
        Box.BorderStyle = BorderStyle.None; Box.BackColor = Theme.Raised; Box.ForeColor = Theme.Fg; Box.Font = Theme.Font(13);
        Box.Multiline = multiline; Box.ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None;
        Box.SetBounds(10, multiline ? 8 : (height - Box.PreferredHeight) / 2, width - 20, multiline ? height - 16 : Box.PreferredHeight);
        Box.HandleCreated += delegate { Theme.ScrollBars(Box); };
        Controls.Add(Box);
    }
    protected override void OnPaint(PaintEventArgs e) { Theme.Box(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8, Theme.Raised, Theme.Line); }
}

// Base window: themed background and title bar, and a heading with a coloured mark
class Sheet : Form {
    public Sheet(string caption, int width, int height) {
        Text = caption; ClientSize = new Size(width, height); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Surface; ForeColor = Theme.Fg; Font = Theme.Font(13); ShowInTaskbar = false;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(this); }

    public void Heading(string title, string subtitle, Color colour, string mark) {
        var p = new Panel { Left = 0, Top = 0, Width = ClientSize.Width, Height = 86, BackColor = Theme.Surface };
        p.Paint += delegate(object s, PaintEventArgs e) {
            Theme.Box(e.Graphics, new RectangleF(24, 22, 42, 42), 12, Theme.Tint(colour, Theme.Surface, 0.18));
            using (var f = Theme.Font(22, true)) TextRenderer.DrawText(e.Graphics, mark, f, new Rectangle(24, 22, 42, 42), colour, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (var f = Theme.Font(18, true)) TextRenderer.DrawText(e.Graphics, title, f, new Point(78, 21), Theme.Fg);
            using (var f = Theme.Font(12.5f)) TextRenderer.DrawText(e.Graphics, subtitle, f, new Point(79, 47), Theme.Dim);
        };
        Controls.Add(p);
    }
    public Label Say(string text, int x, int y, int w, int h, Color? colour = null, float size = 13, bool bold = false) {
        var l = new Label { Text = text, Left = x, Top = y, Width = w, Height = h, ForeColor = colour ?? Theme.Fg, BackColor = Color.Transparent, Font = Theme.Font(size, bold) };
        Controls.Add(l); return l;
    }
    // Right-aligned buttons along the bottom, the last one furthest right
    public void Footer(params Btn[] buttons) {
        int x = ClientSize.Width - 24;
        for (int i = buttons.Length - 1; i >= 0; i--) { x -= buttons[i].Width; buttons[i].Location = new Point(x, ClientSize.Height - 54); Controls.Add(buttons[i]); x -= 8; }
    }

    // Themed replacement for MessageBox
    public static Sheet Message(string text, string title, Color colour, string mark, bool ask) {
        var size = TextRenderer.MeasureText(text, Theme.Font(13), new Size(412, 0), TextFormatFlags.WordBreak);
        var s = new Sheet("Drive Bosher", 460, 86 + size.Height + 92);
        s.Heading(title, "Drive Bosher", colour, mark);
        s.Say(text, 24, 92, 412, size.Height + 12);
        var ok = new Btn(ask ? "Yes" : "OK", Kind.Primary) { DialogResult = ask ? DialogResult.Yes : DialogResult.OK };
        if (ask) { var no = new Btn("No") { DialogResult = DialogResult.No }; s.Footer(no, ok); s.CancelButton = no; }
        else { s.Footer(ok); s.AcceptButton = ok; s.CancelButton = ok; }
        return s;
    }
}

static class Msg {
    public static void Info(IWin32Window owner, string text, string title = "Just so you know") {
        using (var s = Sheet.Message(text, title, Theme.Accent, "i", false)) { if (owner == null) s.StartPosition = FormStartPosition.CenterScreen; s.ShowDialog(owner); }
    }
    public static bool Ask(IWin32Window owner, string text, string title) {
        using (var s = Sheet.Message(text, title, Theme.Amber, "?", true)) return s.ShowDialog(owner) == DialogResult.Yes;
    }
}
