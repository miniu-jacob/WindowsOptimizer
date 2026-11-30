using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Optimizer : Form
{
    private readonly FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
    private readonly Button close = new Button { Text = "닫기", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right };
    private readonly Label summary = new Label { Text = "상태를 확인하거나 변경할 항목을 선택하세요.", AutoSize = true, Margin = new Padding(0, 10, 0, 8) };
    private readonly DataGridView results = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = SystemColors.Window };
    private readonly TextBox details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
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
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 620);
        MinimumSize = new Size(540, 430);
        StartPosition = FormStartPosition.CenterScreen;

        var toolbar = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.Controls.Add(actions, 0, 0);
        toolbar.Controls.Add(close, 1, 0);
        close.Click += delegate { Close(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) { if (!close.Enabled && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };

        AddAction("한 번에 변경", "All", "대상 앱과 위젯을 제거하고 프록시 자동 검색, 빠른 시작, 텍스트 및 이미지 생성을 끕니다.");
        AddAction("불필요한 앱 제거", "Apps", "목록에 있는 앱을 확인하고 제거합니다.");
        AddAction("위젯 제거", "Widgets", "작업 표시줄 위젯을 끄고 Windows Web Experience Pack을 제거합니다.");
        AddAction("프록시 설정", "Proxy", "프록시 자동 설정 검색을 끕니다.");
        AddAction("전원 설정", "Power", "빠른 시작을 끕니다.");
        AddAction("텍스트 및 이미지 생성", "Privacy", "텍스트 및 이미지 생성을 끕니다.");
        AddAction("상태 확인", "All", null);

        results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "단계", Width = 60, SortMode = DataGridViewColumnSortMode.NotSortable });
        results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "작업", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
        results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "결과", Width = 90, SortMode = DataGridViewColumnSortMode.NotSortable, DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter } });
        results.SelectionChanged += delegate { if (results.SelectedRows.Count > 0) details.Text = Convert.ToString(results.SelectedRows[0].Tag); };

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 6, Padding = new Padding(18), Dock = DockStyle.Fill };
        for (int i = 0; i < 3; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        layout.Controls.Add(new Label { Text = Text, AutoSize = true, Font = new Font(Font.FontFamily, 19, FontStyle.Bold) }, 0, 0);
        layout.Controls.Add(toolbar, 0, 1);
        layout.Controls.Add(summary, 0, 2);
        layout.Controls.Add(results, 0, 3);
        layout.Controls.Add(new Label { Text = "단계 설명", AutoSize = true }, 0, 4);
        layout.Controls.Add(details, 0, 5);
        Controls.Add(layout);
    }

    private void AddAction(string title, string scope, string confirmation)
    {
        var button = new Button { Text = title, AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
        actions.Controls.Add(button);
        button.Click += async delegate
        {
            if (confirmation != null && MessageBox.Show(this, confirmation + "\n\n계속할까요?", title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            actions.Enabled = close.Enabled = false;
            results.Rows.Clear();
            details.Clear();
            summary.Text = title + " 진행 중…";
            try
            {
                var progress = new Progress<string>(Display);
                int exit = await Task.Run(() => Run(scope, confirmation == null, progress));
                if (!summary.Text.StartsWith("결과", StringComparison.Ordinal)) summary.Text = "종료 코드 " + exit;
            }
            catch (Exception error) { summary.Text = "실행 오류"; details.Text = error.Message; }
            finally { actions.Enabled = close.Enabled = true; }
        };
    }

    private void Display(string line)
    {
        Match step = Step.Match(line);
        if (step.Success)
        {
            string status = step.Groups[3].Value;
            var row = results.Rows[results.Rows.Add(step.Groups[1].Value, step.Groups[2].Value, status)];
            row.Cells[2].Style.ForeColor = status == "FAIL" ? Color.Firebrick : status == "OK" ? Color.DarkGreen : status == "CHECK" ? Color.DarkGoldenrod : Color.DimGray;
        }
        else if (line.StartsWith("         ", StringComparison.Ordinal) && results.Rows.Count > 0)
        {
            var row = results.Rows[results.Rows.Count - 1];
            row.Tag = line.Trim();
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
