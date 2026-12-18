using PleskBackup.Core;
using PleskBackup.Data;

namespace PleskBackup.UI;

// Window frame: side menu, pages, status bar, and the helpers that lay out a page
public partial class MainForm
{
    const int RunPage = 3;

    readonly List<(NavButton button, Control page)> _pages = new();
    Panel _content;
    Label _stSchedule, _stNext, _stLast, _stBusy;
    int _busy;

    /// Set when the window closes only to come back in another language.
    public MainForm Reopen { get; private set; }

    void BuildShell()
    {
        _content = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        var side = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Theme.Side };

        AddPage(T("Servers"), Icons.Servers, BuildServersPage());
        AddPage(T("Databases"), Icons.Databases, BuildDatabasesPage());
        AddPage(T("Plans & schedule"), Icons.Plans, BuildPlansPage());
        AddPage(T("Backup & history"), Icons.Run, BuildRunPage());
        AddPage(T("Settings"), Icons.Settings, BuildSettingsPage());
        AddPage(T("E-mail"), Icons.Email, BuildEmailPage());

        var language = new Button
        {
            RightToLeft = RightToLeft.No, // otherwise the icon and the text drift apart
            Text = IsArabic ? "English" : "العربية", Dock = DockStyle.Bottom, Height = 44, FlatStyle = FlatStyle.Flat,
            ForeColor = Theme.SideText, BackColor = Theme.Side, Cursor = Cursors.Hand,
            Image = Theme.Glyph(Icons.Language, Theme.SideText), TextImageRelation = TextImageRelation.ImageBeforeText
        };
        language.FlatAppearance.BorderSize = 0;
        language.FlatAppearance.MouseOverBackColor = Theme.SideSelected;
        language.Click += (_, _) => SwitchLanguage();

        // the control added last is docked first
        for (int i = _pages.Count - 1; i >= 0; i--)
        {
            _pages[i].button.TabIndex = i;
            side.Controls.Add(_pages[i].button);
        }
        side.Controls.Add(new Label
        {
            Text = "Plesk Backup", Dock = DockStyle.Top, Height = 64, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.White, Font = Theme.Font(14f, true)
        });
        side.Controls.Add(language);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        root.Controls.Add(side, 0, 0);
        root.SetRowSpan(side, 2);
        root.Controls.Add(_content, 1, 0);
        root.Controls.Add(BuildStatusBar(), 1, 1);
        Controls.Add(root);
    }

    void AddPage(string text, string glyph, Control page)
    {
        var button = new NavButton(text, glyph);
        button.CheckedChanged += (_, _) => page.Visible = button.Checked;
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _pages.Add((button, page));
    }

    void ShowPage(int index)
    {
        _pages[index].button.Checked = true;
        _pages[index].button.Select();
    }

    void SwitchLanguage()
    {
        if (_busy > 0) { Warn(T("Wait until the current work finishes.")); return; }
        L.Language = IsArabic ? L.English : L.Arabic;
        Reopen = new MainForm(_pages.FindIndex(p => p.button.Checked), WindowState == FormWindowState.Normal ? Bounds : RestoreBounds) { WindowState = WindowState };
        Close();
    }

    // ---------- status bar ----------
    Control BuildStatusBar()
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false, BackColor = Color.White };
        bar.Paint += (_, e) => { using var pen = new Pen(Theme.Border); e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0); };
        Label Add()
        {
            var l = new Label { AutoSize = true, Margin = new Padding(10, 7, 14, 0), ForeColor = Theme.Muted, Font = Theme.Font(9f), UseMnemonic = false };
            bar.Controls.Add(l);
            return l;
        }
        _stBusy = Add();
        _stBusy.ForeColor = Theme.Accent;
        _stBusy.Visible = false;
        _stSchedule = Add();
        _stNext = Add();
        _stLast = Add();
        return bar;
    }

    void RefreshStatusBar()
    {
        bool on = _schedState == WindowsTasks.State.On;
        _stSchedule.Text = on ? T("✔ Schedule is on") : T("○ Schedule is off");
        _stSchedule.ForeColor = on ? Theme.Green : Theme.Muted;

        var used = Repo.GetActiveDatabases().Where(d => d.PlanId != null).Select(d => d.PlanId.Value).ToHashSet();
        var next = Repo.GetPlans().Where(p => p.IsActive && used.Contains(p.Id)).Select(p => PlanClock.NextSlot(p, DateTime.Now)).Min();
        _stNext.Visible = on;
        _stNext.Text = T("Next backup: {0}", next?.ToString("yyyy-MM-dd HH:mm") ?? "—");

        var last = Repo.GetRecentRuns(1).FirstOrDefault();
        _stLast.Visible = last != null;
        if (last == null) return;
        var state = RunText(last);
        _stLast.Text = T("Last backup: {0}, {1:yyyy-MM-dd HH:mm}", last.DbName, last.StartedAt) + "  " + state;
        _stLast.ForeColor = Theme.StateColors(state)?.fore ?? Theme.Muted;
    }

    /// Disables the button and shows what is going on until disposed.
    IDisposable Busy(Button button, string text)
    {
        _busy++;
        button.Enabled = false;
        _stBusy.Text = text;
        _stBusy.Visible = true;
        return new Finally(() =>
        {
            _busy--;
            button.Enabled = true;
            _stBusy.Visible = _busy > 0;
        });
    }

    sealed class Finally : IDisposable
    {
        Action _action;
        public Finally(Action action) => _action = action;
        public void Dispose() { var a = _action; _action = null; a?.Invoke(); }
    }

    /// Runs on the UI thread; ignored when the window is already gone.
    void OnUi(Action action)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) BeginInvoke(action);
        else action();
    }

    // ---------- page layout ----------
    static Control MakePage(string title, string subtitle, Control toolbar, Control body)
    {
        var page = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Padding = new Padding(20, 12, 20, 14), BackColor = Theme.Page };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(new Label { Text = title, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), Font = Theme.Font(16f, true), UseMnemonic = false }, 0, 0);
        page.Controls.Add(new Label { Text = subtitle, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(2, 0, 2, 10), ForeColor = Theme.Muted, UseMnemonic = false }, 0, 1);
        toolbar.Dock = DockStyle.Fill;
        toolbar.Margin = new Padding(0, 0, 0, 6);
        page.Controls.Add(toolbar, 0, 2);
        body.Dock = DockStyle.Fill;
        body.Margin = new Padding(0);
        page.Controls.Add(body, 0, 3);
        return page;
    }

    static FlowLayoutPanel MakeToolbar(params Control[] items)
    {
        var bar = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        bar.Controls.AddRange(items);
        return bar;
    }

    /// Space between a card and the one before it (the table mirrors margins itself in Arabic).
    static Padding Gap => new(12, 0, 0, 0);

    /// Table on one side, its form on the other.
    static Control MakeSplit(Grid grid, Card editor)
    {
        var split = new TableLayoutPanel { ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 370));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        split.Controls.Add(new Card(null, grid), 0, 0);
        editor.Margin = Gap;
        split.Controls.Add(editor, 1, 0);
        return split;
    }

    static Control MakeColumns(params Card[] cards)
    {
        var columns = new TableLayoutPanel { ColumnCount = cards.Length, RowCount = 1 };
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < cards.Length; i++)
        {
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cards.Length));
            if (i > 0) cards[i].Margin = Gap;
            columns.Controls.Add(cards[i], i, 0);
        }
        return columns;
    }
}
