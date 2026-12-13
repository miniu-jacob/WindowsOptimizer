using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Optimizer : Form
{
    private readonly FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Button close = new ActionButton { Text = "닫기", Anchor = AnchorStyles.Top | AnchorStyles.Right };
    private readonly Label summary = new Label { Text = "상태를 확인하거나 변경할 항목을 선택하세요.", AutoSize = true, Margin = new Padding(0, 10, 0, 8) };
    private readonly DataGridView results = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = SystemColors.Window };
    private readonly TextBox details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly Button start = new ActionButton { Text = "시작", Enabled = false, Dock = DockStyle.Fill };
    private Button selectedAction;
    private string selectedScope;
    private bool selectedCheckOnly;

    private static readonly Regex Step = new Regex(@"^\[Step (\d+)\]\s+(.*?)\s*\.{4,}\s+\[(OK|SKIP|CHECK|FAIL)\]$");

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Optimizer());
    }

    private Optimizer()
    {
        Text = "Windows 11 최적화";
        Font = SystemFonts.MessageBoxFont;
        ForeColor = Color.FromArgb(28, 28, 30);
        BackColor = Canvas;
        ClientSize = new Size(880, 650);
        AutoScaleMode = AutoScaleMode.Dpi;

        MinimumSize = new Size(540, 430);
        StartPosition = FormStartPosition.CenterScreen;

        var toolbar = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var closeColumn = new ColumnStyle(SizeType.Absolute, 148);
        toolbar.ColumnStyles.Add(closeColumn);
        toolbar.Controls.Add(actions, 0, 0);
        toolbar.Controls.Add(close, 1, 0);
        StyleButton(close, false);
        StyleButton(start, true);
        SetButtonAppearance(start, true, true);
        close.Click += delegate { Close(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (!close.Enabled && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };

        AddAction("한 번에 변경", "All", "아래 최적화 항목을 한 번에 적용합니다. 대상 앱과 위젯을 제거하고 잠금 화면 위젯, 프록시 자동 검색, 빠른 시작, 텍스트 및 이미지 생성, 검색 기록과 검색 추천, 권장 사항 및 제공 항목을 끕니다.");
        AddAction("상태 확인", "All", "대상 앱의 설치 여부와 현재 설정을 확인합니다. 실행 전에 어떤 항목이 변경 대상인지 파악할 수 있으며 앱이나 설정은 변경하지 않습니다.", true);
        AddAction("컴퓨터 정보 확인", "Computer", "호스트 이름, 현재 Windows 사용자, 메인보드, BIOS/UEFI 버전, RAM 용량과 속도, CPU 모델과 코어 수를 확인합니다.", true);
        AddAction("불필요한 앱 제거", "Apps", "Xbox 관련 앱, Clipchamp, 날씨, 뉴스, 지도, 피드백 허브, Microsoft Bing을 확인하고 제거합니다. 사용하지 않는 앱을 정리하면 앱 목록을 간소화하고 일부 저장 공간을 확보할 수 있습니다.");
        AddAction("위젯 제거", "Widgets", "작업 표시줄의 위젯을 끄고 Windows Web Experience Pack을 제거합니다. 잠금 화면 위젯과 잠금 화면에 사용할 위젯 제안도 끕니다. 작업 표시줄과 잠금 화면을 정리할 수 있으며 위젯 보드의 날씨와 뉴스는 사용할 수 없게 됩니다.");
        AddAction("프록시 설정", "Proxy", "프록시 자동 검색을 끕니다. 자동 검색이 필요 없는 네트워크에서는 검색 때문에 생기는 연결 대기 시간을 줄일 수 있습니다. 수동 프록시와 설정 스크립트는 그대로 사용합니다.");
        AddAction("전원 설정", "Power", "빠른 시작을 끄면 종료 후 다시 켤 때 이전 시스템 상태를 불러오는 대신 전체 부팅을 합니다. 종료 후 부팅 문제를 점검할 때 도움이 되며, 부팅 시간이 길어질 수 있습니다. 변경 시 관리자 승인이 필요할 수 있습니다.");
        AddAction("텍스트 및 이미지 생성", "Privacy", "Windows의 텍스트 및 이미지 생성 권한을 끕니다. 앱이 해당 Windows 기능을 사용하는 것을 제한할 수 있습니다.");

        AddAction("기록 검색 설정", "Search", "이 장치의 검색 기록, 웹 및 Microsoft Store 추천 검색 결과, Microsoft 계정과 회사 또는 학교 계정의 검색을 끕니다. 권장 사항 및 제공의 개인 설정 제안, 언어 목록 액세스, 시작 및 검색 결과 개선, 설정 알림과 제안, 광고 ID도 끕니다. 기존 검색 기록은 유지됩니다.");
        actions.SetFlowBreak(actions.Controls[3], true);
        actions.SetFlowBreak(actions.Controls[7], true);
        details.Font = new Font(Font.FontFamily, Math.Max(12f, Font.Size + 2f));
        details.ForeColor = ForeColor;
        details.BorderStyle = BorderStyle.FixedSingle;
        results.BorderStyle = BorderStyle.None;
        results.GridColor = Color.FromArgb(229, 229, 234);
        results.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        results.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        results.EnableHeadersVisualStyles = false;
        results.ColumnHeadersDefaultCellStyle.BackColor = HeaderFill;
        results.ColumnHeadersDefaultCellStyle.ForeColor = ForeColor;
        results.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        results.DefaultCellStyle.ForeColor = ForeColor;
        results.DefaultCellStyle.SelectionBackColor = Color.FromArgb(213, 232, 251);
        results.DefaultCellStyle.SelectionForeColor = ForeColor;
        results.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 249, 251);
        results.RowTemplate.Height = 22;
        results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "단계", Width = 60, SortMode = DataGridViewColumnSortMode.NotSortable });
        results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "작업", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
        results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "결과", Width = 90, SortMode = DataGridViewColumnSortMode.NotSortable, DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter } });
        results.SelectionChanged += delegate { if (results.SelectedRows.Count > 0) details.Text = Convert.ToString(results.SelectedRows[0].Tag); };

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 6, Padding = new Padding(18), Dock = DockStyle.Fill, BackColor = Canvas };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var toolbarRow = new RowStyle(SizeType.Absolute, 80);
        layout.RowStyles.Add(toolbarRow);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 112));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = Text, AutoSize = true, Font = new Font(Font.FontFamily, 19, FontStyle.Bold) }, 0, 0);
        layout.Controls.Add(toolbar, 0, 1);
        layout.Controls.Add(summary, 0, 4);
        layout.Controls.Add(results, 0, 5);
        layout.Controls.Add(new Label { Text = "단계 설명", AutoSize = true }, 0, 2);
        var preview = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var startColumn = new ColumnStyle(SizeType.Absolute, 150);
        preview.ColumnStyles.Add(startColumn);
        preview.Controls.Add(details, 0, 0);
        preview.Controls.Add(start, 1, 0);
        layout.Controls.Add(preview, 0, 3);
        start.Click += async delegate { await StartSelectedAction(); };
        Controls.Add(layout);
        EventHandler resizeToolbar = delegate
        {
            int width = TextRenderer.MeasureText("텍스트 및 이미지 생성", Font).Width + 24;
            int height = Font.Height + 16;
            var size = new Size(width, height);
            close.Size = size;
            startColumn.Width = width + start.Margin.Horizontal;
            foreach (Button button in actions.Controls) button.Size = size;
            closeColumn.Width = width + close.Margin.Horizontal;
            int rows = 3;
            MinimumSize = new Size(layout.Padding.Horizontal + 5 * (width + close.Margin.Horizontal) + Width - ClientSize.Width, MinimumSize.Height);
            int toolbarHeight = rows * (height + close.Margin.Vertical);
            if (toolbarRow.Height != toolbarHeight)
            {
                toolbarRow.Height = toolbarHeight;
                layout.PerformLayout();
            }
        };
        layout.SizeChanged += resizeToolbar;
        Shown += resizeToolbar;
        resizeToolbar(this, EventArgs.Empty);
    }

    private static readonly Color Canvas = Color.FromArgb(249, 250, 251);
    private static readonly Color HeaderFill = Color.FromArgb(231, 234, 239);
    private static readonly Color Accent = Color.FromArgb(0, 90, 158);
    private const int Radius = 4;

    private sealed class ActionButton : Button
    {
        public bool Primary;
        public bool Selected;
        private bool hovered;

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 3 || Height < 3) return;
            e.Graphics.Clear(Parent == null ? Canvas : Parent.BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = !Enabled ? Color.FromArgb(235, 237, 241) :
                Selected ? Accent : hovered ? HeaderFill : Color.White;
            Color ink = !Enabled ? Color.FromArgb(79, 88, 103) :
                Selected ? Color.White : Primary ? Accent : Color.FromArgb(31, 43, 59);
            Color border = !Enabled ? Color.FromArgb(216, 221, 229) :
                Selected || Primary || Focused ? Accent : Color.FromArgb(201, 210, 224);
            var box = new Rectangle(1, 1, Width - 3, Height - 3);
            int d = Math.Min(Radius * 2, Math.Min(box.Width, box.Height));
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(border, Focused && Enabled ? 2 : 1))
            {
                path.AddArc(box.Left, box.Top, d, d, 180, 90);
                path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
                path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
                path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    private static void StyleButton(Button button, bool primary)
    {
        button.FlatStyle = FlatStyle.Flat;
        SetButtonAppearance(button, primary, false);
    }

    private static void SetButtonAppearance(Button button, bool primary, bool selected)
    {
        var action = (ActionButton)button;
        action.Primary = primary;
        action.Selected = selected;
        action.Invalidate();
    }

    private void AddAction(string title, string scope, string explanation, bool checkOnly = false)
    {
        var button = new ActionButton { Text = title, AccessibleDescription = explanation };
        StyleButton(button, scope == "All" && !checkOnly);
        actions.Controls.Add(button);
        button.Click += delegate { SelectAction(button, scope, explanation, checkOnly); };
    }

    private void SelectAction(Button button, string scope, string explanation, bool checkOnly)
    {
        bool toggledOff = ReferenceEquals(selectedAction, button);
        if (selectedAction != null)
            SetButtonAppearance(selectedAction, ReferenceEquals(selectedAction, actions.Controls[0]), false);

        if (toggledOff)
        {
            selectedAction = null;
            selectedScope = null;
            selectedCheckOnly = false;
            start.Enabled = false;
            results.Rows.Clear();
            details.Clear();
            summary.Text = "상태를 확인하거나 변경할 항목을 선택하세요.";
            return;
        }

        selectedAction = button;
        SetButtonAppearance(button, ReferenceEquals(button, actions.Controls[0]), true);
        selectedScope = scope;
        selectedCheckOnly = checkOnly;
        results.Rows.Clear();
        summary.Text = button.Text + " 선택됨";
        details.Text = explanation;
        start.Enabled = true;
    }

    private async Task StartSelectedAction()
    {
        if (!start.Enabled || selectedAction == null) return;

        actions.Enabled = close.Enabled = start.Enabled = false;
        results.Rows.Clear();
        summary.Text = selectedAction.Text + " 진행 중…";
        try
        {
            var progress = new Progress<string>(Display);
            int exit = await Task.Run(() => Run(selectedScope, selectedCheckOnly, progress));
            if (!summary.Text.StartsWith("결과", StringComparison.Ordinal)) summary.Text = "종료 코드 " + exit;
        }
        catch (Exception error) { summary.Text = "실행 오류"; details.Text = error.Message; }
        finally { actions.Enabled = close.Enabled = start.Enabled = true; }
    }

    private void Display(string line)
    {
        Match step = Step.Match(line);
        if (step.Success)
        {
            string status = step.Groups[3].Value;
            var row = results.Rows[results.Rows.Add(step.Groups[1].Value, step.Groups[2].Value, status)];
            var style = row.Cells[2].Style;
            switch (status)
            {
                case "OK":
                    style.BackColor = Color.Honeydew;
                    style.ForeColor = Color.DarkGreen;
                    break;
                case "FAIL":
                    style.BackColor = Color.MistyRose;
                    style.ForeColor = Color.DarkRed;
                    break;
                case "CHECK":
                    style.BackColor = Color.LemonChiffon;
                    style.ForeColor = Color.SaddleBrown;
                    break;
                default:
                    style.BackColor = Color.WhiteSmoke;
                    style.ForeColor = Color.DimGray;
                    break;
            }
            style.SelectionBackColor = style.BackColor;
            style.SelectionForeColor = style.ForeColor;
        }
        else if (line.StartsWith("         ", StringComparison.Ordinal) && results.Rows.Count > 0)
        {
            var row = results.Rows[results.Rows.Count - 1];
            row.Tag = line.Trim();
            if (selectedScope == "Computer" && Convert.ToString(row.Cells[2].Value) == "OK")
                row.Cells[1].Value = row.Cells[1].Value + "  ·  " + row.Tag;
            if (row.Selected) details.Text = (string)row.Tag;
        }
        else if (line.StartsWith("결과", StringComparison.Ordinal)) summary.Text = line;
        else if (line.StartsWith("오류: ", StringComparison.Ordinal)) details.AppendText(line + Environment.NewLine);
    }

    private static int Run(string scope, bool checkOnly, IProgress<string> progress)
    {
        string folder = Path.Combine(Path.GetTempPath(), "WindowsOptimizer-" + Guid.NewGuid().ToString("N"));
        string script = Path.Combine(folder, "Optimize.ps1");
        string report = Path.Combine(folder, "report.txt");
        try
        {
            Directory.CreateDirectory(folder);
            using (var input = typeof(Optimizer).Assembly.GetManifestResourceStream("Optimize.ps1"))
            using (var output = File.Create(script)) input.CopyTo(output);
            var options = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -ReportPath \"" + report + "\" -Scope " + scope + (checkOnly ? " -CheckOnly" : " -Confirmed"),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            using (Process process = Process.Start(options))
            {
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (File.Exists(report))
                    foreach (string line in File.ReadLines(report, new UTF8Encoding(false, true))) progress.Report(line);
                if (!String.IsNullOrWhiteSpace(error)) progress.Report("오류: " + error.Trim());
                return process.ExitCode;
            }
        }
        finally
        {
            try { File.Delete(script); File.Delete(report); if (Directory.Exists(folder)) Directory.Delete(folder); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }
}
