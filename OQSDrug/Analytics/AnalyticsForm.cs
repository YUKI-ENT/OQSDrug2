using System;
using System.Data;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OQSDrug.Analytics
{
    internal sealed class AnalyticsForm : Form
    {
        private const string Sample = @"SELECT yj7, COUNT(*) AS record_count,
       COUNT(DISTINCT patient_key) AS patient_count
FROM analytics.v_drug_analytics
WHERE yj7 IS NOT NULL
GROUP BY yj7
ORDER BY record_count DESC";
        private readonly TextBox editor = new TextBox {
            Dock=DockStyle.Fill, Multiline=true, AcceptsReturn=true, AcceptsTab=true, WordWrap=false,
            ScrollBars=ScrollBars.Both, MaxLength=16000, Font=new Font("ＭＳ ゴシック", 11), Text=Sample };
        private readonly DataGridView grid = new DataGridView {
            Dock=DockStyle.Fill, ReadOnly=true, AllowUserToAddRows=false, AllowUserToDeleteRows=false,
            AutoGenerateColumns=true, AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,
            ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText,
            BackgroundColor=SystemColors.Window, BorderStyle=BorderStyle.FixedSingle };
        private readonly Button run = ActionButton("実行 (F5)"), cancel = ActionButton("中止"),
            check = ActionButton("接続・権限確認"), export = ActionButton("CSV出力"), copy = ActionButton("SQLコピー");
        private readonly NumericUpDown rows = new NumericUpDown { Minimum=1, Maximum=10000, Value=10000, Width=85 };
        private readonly NumericUpDown seconds = new NumericUpDown { Minimum=1, Maximum=30, Value=30, Width=58 };
        private readonly Label status = new Label { Dock=DockStyle.Fill, AutoSize=true, Padding=new Padding(4,6,4,6) };
        private CancellationTokenSource active;
        private AnalyticsResult result;
        private bool ready, closing;

        private static Button ActionButton(string text) => new Button { Text=text, AutoSize=true, Padding=new Padding(4,2,4,2) };
        private static Label Caption(string text) => new Label { Text=text, AutoSize=true, Margin=new Padding(6,8,2,0) };

        internal AnalyticsForm()
        {
            Text = "薬歴統計・分析";
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Yu Gothic UI", 10);
            Size = new Size(1100, 730);
            MinimumSize = new Size(850, 540);
            KeyPreview = true;
            var tabs = new TabControl { Dock=DockStyle.Fill };
            var page = new TabPage("SQL直接入力") { Padding=new Padding(8), UseVisualStyleBackColor=true };
            tabs.TabPages.Add(page);
            Controls.Add(tabs);
            var layout = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.Controls.Add(layout);
            var tools = new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true };
            var help = ActionButton("列・集計ルール");
            tools.Controls.AddRange(new Control[] { check, run, cancel, copy, export, help, Caption("最大行"), rows, Caption("秒"), seconds });
            layout.Controls.Add(tools,0,0);
            layout.Controls.Add(Caption("対象は収録済みの薬歴です。件数は薬歴明細数です。処方数量は単位別に集計してください。"),0,1);
            var split = new SplitContainer { Dock=DockStyle.Fill, Orientation=Orientation.Horizontal,
                Size=new Size(900,520), SplitterDistance=175, Panel1MinSize=80, Panel2MinSize=80 };
            split.Panel1.Controls.Add(editor);
            split.Panel2.Controls.Add(grid);
            layout.Controls.Add(split,0,2);
            layout.Controls.Add(status,0,3);
            grid.DefaultCellStyle.NullValue = "（NULL）";
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.AliceBlue;
            grid.DataBindingComplete += (s,e) => {
                foreach (DataGridViewColumn c in grid.Columns)
                {
                    c.SortMode = DataGridViewColumnSortMode.Automatic;
                    if (c.ValueType == typeof(string) || c.ValueType == typeof(bool)) continue;
                    c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                    c.DefaultCellStyle.Format = "#,0.######";
                }
            };
            Shown += async (s,e) => await ExecuteAsync(true);
            check.Click += async (s,e) => await ExecuteAsync(true);
            run.Click += async (s,e) => await ExecuteAsync(false);
            cancel.Click += (s,e) => active?.Cancel();
            KeyDown += (s,e) => { if (e.KeyCode == Keys.F5) { e.SuppressKeyPress=true; run.PerformClick(); } };
            copy.Click += (s,e) => {
                if (editor.TextLength == 0 || !AppAuthentication.TryAuthorize(this,"analytics.copy",true)) return;
                try { Clipboard.SetText(editor.Text); } catch { ShowStatus("クリップボードを使用できません。",true); }
            };
            help.Click += (s,e) => MessageBox.Show(this,
                @"analytics.v_drug_analytics （更新済み旧明細を除外）
record_month（YYYYMM）, record_year, fiscal_year（4月開始）
institution_code, institution_name（処方元）, pharmacy_code
prisorg（自院除外は prisorg <> 1）, source（1 レセプト、2 調剤、3 処方）
drug_code, drug_name, ingredient_name, yj_code, yj7, yj3, yj4, is_generic
daily_quantity, prescription_days, total_quantity（1日量×日数）, unit
patient_key（仮名化。実患者数は COUNT(DISTINCT patient_key)）

医療機関別集計には institution_code IS NOT NULL を指定してください。
年月不明や未登録のYJはNULLです。YJ7と成分は一対一とは限りません。
収録期間・患者数・直近月の遅れに注意してください。服用実績や地域全体の統計ではありません。

SELECT、WITH、GROUP BY、ORDER BY、基本的な集計・ウィンドウ関数を利用できます。
別名は AS を指定してください。コメント、JOIN、型キャスト、複数文は使えません。", "SQL入力ガイド");
            export.Click += (s,e) => Export();
            FormClosing += (s,e) => {
                if (active == null) return;
                e.Cancel=true; closing=true; active.Cancel();
            };
            EnableControls();
        }

        private void ShowStatus(string message, bool error=false)
        {
            status.ForeColor = error ? Color.Firebrick : Color.DarkSlateGray;
            status.Text = message;
        }

        private void EnableControls()
        {
            bool idle = active == null;
            check.Enabled = rows.Enabled = seconds.Enabled = copy.Enabled = idle;
            editor.ReadOnly = !idle;
            run.Enabled = ready && idle;
            cancel.Enabled = !idle;
            export.Enabled = idle && result != null && result.Table.Rows.Count > 0;
        }

        private async Task ExecuteAsync(bool verify)
        {
            if (active != null || (!verify && !ready)) return;
            if (!verify && string.IsNullOrWhiteSpace(editor.Text)) { ShowStatus("SQLを入力してください。",true); return; }
            active = new CancellationTokenSource();
            result = null;
            grid.DataSource = null;
            if (verify) ready=false;
            EnableControls();
            ShowStatus(verify ? "分析ロールと参照権限を確認しています…" : "集計しています…");
            try
            {
                if (verify)
                {
                    bool configured = await AnalyticsSetupService.EnsureAsync(message =>
                        MessageBox.Show(this, message, "薬歴統計・分析の初期設定", MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes, active.Token);
                    if (!configured)
                    {
                        ShowStatus("初期設定を見送りました。「接続・権限確認」から再試行できます。");
                        return;
                    }
                }
                var data = await AnalyticsQueryService.RunAsync(verify ? "" : editor.Text, (int)rows.Value, (int)seconds.Value, active.Token);
                if (verify) { ready=true; ShowStatus("読み取り専用接続を確認しました。実行のたびに権限を再確認します。"); }
                else
                {
                    grid.DataSource = data.Table;
                    result = data;
                    ShowStatus($"取得 {data.Table.Rows.Count:N0} 行　{data.Milliseconds:N0} ms　" +
                        (data.Limit == null ? "" : data.Limit + "に達したため一部のみ表示しています。"), data.Limit != null);
                }
            }
            catch (OperationCanceledException) { ShowStatus(active.IsCancellationRequested ? "中止しました。" : "制限時間を超えました。",true); }
            catch (AnalyticsException ex) { ShowStatus(ex.Message,true); }
            catch (FormatException ex) when (ex.Message.StartsWith("SQL")) { ShowStatus(ex.Message,true); }
            catch { ready=false; ShowStatus("利用できません。分析用DB設定・接続・ログイン権限・監査記録を確認してください。",true); }
            finally
            {
                active.Dispose(); active=null; EnableControls();
                if (closing) Close();
            }
        }

        private void Export()
        {
            if (result == null || !AppAuthentication.TryAuthorize(this,"analytics.csv.open",true)) return;
            using (var dialog = new SaveFileDialog { Filter="CSV (*.csv)|*.csv", FileName="薬歴集計.csv" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var id = result.QueryId + " rows=" + result.Table.Rows.Count;
                bool written = false;
                try
                {
                    AppAuthentication.Service.Audit(AppAuthentication.Current,"analytics.csv",id,true);
                    CsvExportService.Write(dialog.FileName,result.Table.DefaultView);
                    written = true;
                    AppAuthentication.Service.Audit(AppAuthentication.Current,"analytics.csv.ok",id,true);
                    ShowStatus($"CSVに表示中の {result.Table.Rows.Count:N0} 行を出力しました。");
                }
                catch
                {
                    try { AppAuthentication.Service.Audit(AppAuthentication.Current,"analytics.csv.failed",id,true); } catch { }
                    ShowStatus(written ? "CSV出力済みですが監査記録に失敗しました。" : "CSV出力に失敗しました。保存先と権限を確認してください。",true);
                }
            }
        }
    }
}
