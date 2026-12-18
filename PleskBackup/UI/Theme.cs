using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PleskBackup.UI;

enum ButtonKind { Normal, Primary, Danger }

/// Colors, icons and the styled controls shared by all pages.
static class Theme
{
    static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    public static readonly Color Side = C(0x1E293B), SideSelected = C(0x334155), SideText = C(0xCBD5E1);
    public static readonly Color Page = C(0xF1F5F9), Border = C(0xD9E0E9), Header = C(0xF8FAFC);
    public static readonly Color Text = C(0x1E293B), Muted = C(0x64748B), Accent = C(0x2563EB), Selection = C(0xDBEAFE);
    public static readonly Color Green = C(0x15803D), Red = C(0xB91C1C), Orange = C(0xB45309);
    static readonly Color GreenBack = C(0xDCFCE7), RedBack = C(0xFEE2E2), OrangeBack = C(0xFEF3C7), GrayBack = C(0xE2E8F0), BlueBack = C(0xDBEAFE);

    public static readonly float Dpi = GetDpi();
    static float GetDpi() { using var g = Graphics.FromHwnd(IntPtr.Zero); return g.DpiX / 96f; }
    public static int Px(int v) => (int)Math.Round(v * Dpi);

    public static Font Font(float size = 10f, bool bold = false) => new(bold ? "Segoe UI Semibold" : "Segoe UI", size);

    /// Colors of a state text, chosen by its first character (✔ ✖ ⚠ … ○). Null for ordinary text.
    public static (Color fore, Color back)? StateColors(string text) => string.IsNullOrEmpty(text) ? null : text[0] switch
    {
        '✔' => (Green, GreenBack),
        '✖' => (Red, RedBack),
        '⚠' => (Orange, OrangeBack),
        '…' => (Accent, BlueBack),
        '○' => (Muted, GrayBack),
        _ => null
    };

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// An icon of the Windows icon font as a picture.
    public static Bitmap Glyph(string glyph, Color color, int size = 16)
    {
        int px = Px(size);
        var bmp = new Bitmap(px, px);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe MDL2 Assets", px * 0.94f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, font, brush, new RectangleF(0, 0, px, px), format);
        return bmp;
    }

    public static Button Button(string text, string glyph, EventHandler click, ButtonKind kind = ButtonKind.Normal)
    {
        var b = new Button { AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(6, 2, 6, 2), Margin = new Padding(0, 0, 8, 6), Cursor = Cursors.Hand };
        if (click != null) b.Click += click;
        Style(b, text, glyph, kind);
        b.EnabledChanged += (_, _) => b.BackColor = !b.Enabled ? Page : b.Tag is ButtonKind.Primary ? Accent : Color.White;
        return b;
    }

    public static void Style(Button b, string text, string glyph, ButtonKind kind)
    {
        var fore = kind switch { ButtonKind.Primary => Color.White, ButtonKind.Danger => Red, _ => Text };
        b.Tag = kind;
        b.Text = text;
        b.ForeColor = fore;
        b.BackColor = kind == ButtonKind.Primary ? Accent : Color.White;
        b.FlatAppearance.BorderColor = kind == ButtonKind.Primary ? Accent : Border;
        b.FlatAppearance.MouseOverBackColor = kind switch { ButtonKind.Primary => C(0x1D4ED8), ButtonKind.Danger => RedBack, _ => Page };
        var old = b.Image;
        b.Image = glyph == null ? null : Glyph(glyph, fore);
        old?.Dispose();
        b.TextImageRelation = TextImageRelation.ImageBeforeText;
    }
}

/// Icons (Segoe MDL2 Assets, part of Windows 10 and 11).
static class Icons
{
    public const string Servers = "\uE968", Databases = "\uEDA2", Plans = "\uE787", Run = "\uE81C", Settings = "\uE713", Email = "\uE715";
    public const string Add = "\uE710", Save = "\uE74E", Delete = "\uE74D", Refresh = "\uE72C", Folder = "\uE8B7", Play = "\uE768", Stop = "\uE71A";
    public const string Check = "\uE73E", Link = "\uE71B", Unlink = "\uE711", Send = "\uE724", File = "\uE8E5", Language = "\uE774", Apply = "\uE8FB";
}

/// White box with a border, an optional title and an optional button row that stays visible while the content scrolls.
class Card : Panel
{
    readonly Label _title;

    public Card(string title, Control content, Control footer = null)
    {
        BackColor = Color.White;
        Dock = DockStyle.Fill;
        Padding = new Padding(1);
        Margin = new Padding(0);
        DoubleBuffered = ResizeRedraw = true;

        content.Dock = DockStyle.Fill;
        Controls.Add(content); // docked last, so it gets the space that is left
        if (footer != null)
        {
            footer.Dock = DockStyle.Bottom;
            footer.Padding = new Padding(12, 10, 12, 4);
            footer.BackColor = Theme.Header;
            Controls.Add(footer);
        }
        if (title != null)
        {
            _title = new Label
            {
                Text = title, Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 0, 12, 0), TextAlign = ContentAlignment.MiddleLeft,
                Font = Theme.Font(11f, true), ForeColor = Theme.Text, BackColor = Theme.Header, AutoEllipsis = true, UseMnemonic = false
            };
            Controls.Add(_title);
        }
    }

    public string Title { set => _title.Text = value; }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

/// One column of labels and fields that always use the full width.
class FormPanel : FlowLayoutPanel
{
    public FormPanel()
    {
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoScroll = true;
        BackColor = Color.White;
        Padding = new Padding(12, 4, 12, 12);
    }

    protected override void OnClientSizeChanged(EventArgs e) { Stretch(); base.OnClientSizeChanged(e); }
    protected override void OnControlAdded(ControlEventArgs e) { base.OnControlAdded(e); Stretch(); }

    void Stretch()
    {
        // room for the scroll bar is always reserved, otherwise showing it changes the widths again
        int w = Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 8;
        if (w < 60) return;
        SuspendLayout();
        foreach (Control c in Controls)
            switch (c)
            {
                case Label or FlowLayoutPanel: c.MaximumSize = new Size(w, 0); break;
                case CheckBox box: Wrap(box, w); break;
                case TextBox or ComboBox or ListBox: c.Width = w; break;
            }
        ResumeLayout(true);
    }

    /// An auto-sized check box cuts long texts off instead of wrapping them.
    static void Wrap(CheckBox box, int width)
    {
        var text = TextRenderer.MeasureText(box.Text, box.Font, new Size(width - Theme.Px(22), 0), TextFormatFlags.WordBreak);
        bool oneLine = text.Height < box.Font.Height * 1.5;
        box.AutoSize = false;
        box.CheckAlign = box.TextAlign = oneLine ? ContentAlignment.MiddleLeft : ContentAlignment.TopLeft;
        box.Size = new Size(width, text.Height + Theme.Px(6));
    }
}

/// Entry of the side menu. A radio button, so the arrow keys and screen readers work.
class NavButton : RadioButton
{
    readonly Bitmap _icon, _iconSelected;

    public NavButton(string text, string glyph)
    {
        Text = text;
        Appearance = Appearance.Button;
        AutoSize = false;
        Height = 44;
        Dock = DockStyle.Top;
        Cursor = Cursors.Hand;
        _icon = Theme.Glyph(glyph, Theme.SideText, 18);
        _iconSelected = Theme.Glyph(glyph, Color.White, 18);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool rtl = RightToLeft == RightToLeft.Yes, hot = ClientRectangle.Contains(PointToClient(MousePosition));
        g.Clear(Theme.Side);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var box = Rectangle.Inflate(ClientRectangle, -Theme.Px(8), -Theme.Px(2));
        if (Checked || hot)
        {
            using var path = Theme.Rounded(box, Theme.Px(6));
            using var back = new SolidBrush(Checked ? Theme.SideSelected : Color.FromArgb(90, Theme.SideSelected));
            g.FillPath(back, path);
        }
        if (Checked)
        {
            int bar = Theme.Px(4);
            using var accent = new SolidBrush(Color.FromArgb(0x60, 0xA5, 0xFA));
            g.FillRectangle(accent, rtl ? box.Right - bar : box.X, box.Y + Theme.Px(9), bar, box.Height - Theme.Px(18));
        }

        var icon = Checked ? _iconSelected : _icon;
        int pad = Theme.Px(14), x = rtl ? box.Right - pad - icon.Width : box.X + pad;
        g.DrawImageUnscaled(icon, x, (Height - icon.Height) / 2);
        int start = pad + icon.Width + Theme.Px(10);
        var textBox = rtl ? new Rectangle(box.X, 0, box.Width - start, Height) : new Rectangle(box.X + start, 0, box.Width - start, Height);
        TextRenderer.DrawText(g, Text, Font, textBox, Checked ? Color.White : Theme.SideText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            | (rtl ? TextFormatFlags.RightToLeft | TextFormatFlags.Right : TextFormatFlags.Left));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, box, Color.White, Theme.Side);
    }
}

/// Read-only table: state texts are drawn as colored pills, and an empty table explains what to do.
class Grid : DataGridView
{
    public string EmptyText { get; init; } = "";

    public Grid()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        ReadOnly = true;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        MultiSelect = false;
        AutoGenerateColumns = false;
        RowHeadersVisible = false;
        BackgroundColor = Color.White;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        GridColor = Theme.Border;
        RowTemplate.Height = Theme.Px(34);

        EnableHeadersVisualStyles = false;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersHeight = Theme.Px(38);
        int pad = Theme.Px(4);
        var head = ColumnHeadersDefaultCellStyle;
        head.BackColor = head.SelectionBackColor = Theme.Header;
        head.ForeColor = head.SelectionForeColor = Theme.Muted;
        head.Font = Theme.Font(9.5f, true);
        head.Padding = new Padding(pad, 0, pad, 0);
        head.WrapMode = DataGridViewTriState.False;

        var cell = DefaultCellStyle;
        cell.ForeColor = cell.SelectionForeColor = Theme.Text;
        cell.SelectionBackColor = Theme.Selection;
        cell.Padding = new Padding(pad, 0, pad, 0);
    }

    /// Fills the table. Properties of the rows that are not listed become hidden columns;
    /// the "fill" column takes the space that is left.
    public void Bind<TRow>(List<TRow> rows, string fill, params (string name, string header)[] columns)
    {
        if (Columns.Count == 0)
        {
            foreach (var (name, header) in columns) AddColumn(name, header, name == fill);
            foreach (var p in typeof(TRow).GetProperties().Where(p => !Columns.Contains(p.Name))) AddColumn(p.Name, null, false);
        }
        DataSource = rows;
        FitColumns();
    }

    void AddColumn(string name, string header, bool fill)
    {
        var c = new DataGridViewTextBoxColumn { Name = name, DataPropertyName = name, HeaderText = header, Visible = header != null, SortMode = DataGridViewColumnSortMode.NotSortable };
        if (fill)
        {
            c.MinimumWidth = Theme.Px(160);
            c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        }
        Columns.Add(c);
    }

    // a table on a page that isn't shown can't be measured, so it is done again when the page opens
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) FitColumns(); }

    void FitColumns()
    {
        foreach (DataGridViewColumn c in Columns)
            if (c.Visible && c.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
                AutoResizeColumn(c.Index, DataGridViewAutoSizeColumnMode.AllCells);
    }

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (e.Handled || e.RowIndex < 0 || e.ColumnIndex < 0 || e.FormattedValue is not string text || Theme.StateColors(text) is not { } colors) return;

        e.PaintBackground(e.CellBounds, e.State.HasFlag(DataGridViewElementStates.Selected));
        var g = e.Graphics;
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool rtl = RightToLeft == RightToLeft.Yes;
        int margin = Theme.Px(3), h = Theme.Px(23);
        int w = Math.Min(TextRenderer.MeasureText(g, text, e.CellStyle.Font, Size.Empty, TextFormatFlags.NoPrefix).Width + Theme.Px(4), e.CellBounds.Width - margin * 2);
        var pill = new Rectangle(rtl ? e.CellBounds.Right - margin - w : e.CellBounds.X + margin, e.CellBounds.Y + (e.CellBounds.Height - h) / 2, w, h);
        using (var path = Theme.Rounded(pill, h / 2))
        using (var back = new SolidBrush(colors.back))
            g.FillPath(back, path);
        g.SmoothingMode = old;
        TextRenderer.DrawText(g, text, e.CellStyle.Font, pill, colors.fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | (rtl ? TextFormatFlags.RightToLeft : 0));
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Rows.Count > 0) return;
        TextRenderer.DrawText(e.Graphics, EmptyText, Font, ClientRectangle, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.WordBreak | (RightToLeft == RightToLeft.Yes ? TextFormatFlags.RightToLeft : 0));
    }
}
