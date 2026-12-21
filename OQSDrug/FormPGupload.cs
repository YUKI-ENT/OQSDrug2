using Npgsql;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Data.OleDb;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using static OQSDrug.CommonFunctions;

namespace OQSDrug
{
    public partial class FormPGupload : Form
    {
        private static NpgsqlConnectionStringBuilder ConnectionFor(string database)
        {
            var settings = Properties.Settings.Default;
            return new NpgsqlConnectionStringBuilder { Host = settings.PGaddress, Port = settings.PGport,
                Username = settings.PGuser, Password = decodePassword(settings.PGpass), Database = database };
        }
        string pgConnStr => ConnectionFor(PGdatabaseName).ConnectionString;
        string adminConnStr => ConnectionFor("postgres").ConnectionString;
        bool dbExists = false;
        // フォームのフィールドにキャンセルトークンを保持
        private CancellationTokenSource _cts;
        private bool _isRunning = false;
                
        public FormPGupload() : this(false) { }

        internal FormPGupload(bool recoveryOnly)
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;
            if (!recoveryOnly) AppAuthentication.CheckAccess("database.maintenance.open", admin: true);
            groupBox4.Paint += PaintBackupCaption;
            SetBackupAvailability(false);
            restoreBackup.Visible = recoveryOnly;
            if (recoveryOnly)
            {
                foreach (Control item in Controls) item.Visible = item == connectionGroup;
                ClientSize = new Size(connectionGroup.Right + connectionGroup.Left, connectionGroup.Bottom + connectionGroup.Top);
            }
            else
            {
                Load += async (s,e) =>
                {
                    int expandedImport = groupBox3.Top;
                    int expandedBackup = groupBox4.Top;
                    int hiddenHeight = expandedImport - groupBox1.Top;
                    bool expanded = false;
                    void ArrangeSetup()
                    {
                        groupBox1.Visible = groupBox2.Visible = expanded;
                        groupBox3.Top = expandedImport - (expanded ? 0 : hiddenHeight);
                        groupBox4.Top = expandedBackup - (expanded ? 0 : hiddenHeight);
                        setupToggle.Text = (expanded ? "▼" : "▶") + " 初期設定（新規作成・MDBからデータ移行）";
                    }
                    setupToggle.Click += (sender,args) => { expanded = !expanded; ArrangeSetup(); };
                    ArrangeSetup();
                    await CheckPostgreSQLConnectionAsync();
                };
            }

            var settings = Properties.Settings.Default;
            string caFile = settings.PGTlsCA;
            tlsCheck.Checked = !string.IsNullOrEmpty(caFile);
            tlsFile.Text = caFile;
            tlsCheck.CheckedChanged += (s,e) => restoreBackup.Enabled = false;
            tlsBrowse.Click += (s,e) =>
            {
                using (var dlg = new OpenFileDialog { Title="管理者から受け取ったCA証明書を選択", Filter="CA証明書|*.crt;*.pem" })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    tlsFile.Text = caFile = dlg.FileName;
                    tlsCheck.Checked = true;
                    restoreBackup.Enabled = false;
                }
            };
            hostBox.Text = settings.PGaddress;
            portBox.Text = settings.PGport.ToString();
            userBox.Text = settings.PGuser;
            if (!recoveryOnly) passBox.Text = decodePassword(settings.PGpass);
            foreach (var field in new[] { hostBox,portBox,userBox,passBox }) field.TextChanged += (s,e) => restoreBackup.Enabled = false;
            saveConnection.Click += async (s,e) =>
            {
                connectionGroup.Enabled = false;
                try
                {
                    if (!short.TryParse(portBox.Text,out short number) || number < 1) throw new InvalidOperationException("ポートを確認してください。");
                    var target = new NpgsqlConnectionStringBuilder { Host=hostBox.Text.Trim(), Port=number, Username=userBox.Text.Trim(),
                        Password=passBox.Text, Database=recoveryOnly ? PGdatabaseName : "postgres", Timeout=5 };
                    if (tlsCheck.Checked && !File.Exists(caFile)) throw new InvalidOperationException("CA証明書を選択してください。");
                    string selectedCA = tlsCheck.Checked ? caFile : "";
                    using (var db = CommonFunctions.CreatePgConnection(target.ConnectionString, selectedCA)) await db.OpenAsync();
                    bool endSession = !recoveryOnly && (selectedCA != (settings.PGTlsCA ?? "") ||
                        target.Host != settings.PGaddress || number != settings.PGport || target.Username != settings.PGuser ||
                        passBox.Text != decodePassword(settings.PGpass));
                    if (endSession && MessageBox.Show(this,
                        "接続設定を保存してログアウトします。再起動後、新しい接続設定でログインしてください。",
                        "接続設定の変更", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                    settings.PGTlsCA=selectedCA; settings.PGaddress=target.Host; settings.PGport=number; settings.PGuser=target.Username;
                    settings.PGpass=encodePassword(passBox.Text); settings.DBtype="pg"; settings.Save();
                    if (endSession) { Application.Exit(); return; }
                    restoreBackup.Enabled=true;
                    if (!recoveryOnly) await CheckPostgreSQLConnectionAsync();
                    MessageBox.Show(this,"接続設定を保存しました。");
                }
                catch (Exception) { MessageBox.Show(this,"接続できません。接続先とDB認証情報、TLS利用時はCA証明書とサーバー名を確認してください。"); }
                finally { connectionGroup.Enabled=true; }
            };
            restoreBackup.Click += async (s,e) => await RestoreFromBackupAsync(false);
        }

        private bool updatingBackupControls;
        private bool dumpInProgress;

        private bool? registeredBackupKey;

        private void PaintBackupCaption(object sender, PaintEventArgs e)
        {
            if (!registeredBackupKey.HasValue) return;
            bool ready = registeredBackupKey.Value;
            var g = e.Graphics;
            int h = groupBox4.Font.Height;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            string prefix = "バックアップ｜";
            string state = ready ? "登録済" : "未登録";
            int x = (int)Math.Ceiling(g.DpiX / 24);
            int icons = ready ? 2 : 1;
            int captionWidth = TextRenderer.MeasureText(g, prefix, groupBox4.Font, Size.Empty, flags).Width;
            int stateWidth = TextRenderer.MeasureText(g, state, groupBox4.Font, Size.Empty, flags).Width;
            var area = new Rectangle(x, 0, captionWidth + icons * h + stateWidth + x, h);
            using (var background = new SolidBrush(groupBox4.BackColor)) g.FillRectangle(background, area);
            TextRenderer.DrawText(g, prefix, groupBox4.Font, new Point(x,0), groupBox4.ForeColor, flags);
            x += captionWidth;
            if (ready)
            {
                g.DrawImage(Properties.Resources.Key, x, 0, h, h);
                g.DrawImage(Properties.Resources.Lock, x+h, 0, h, h);
            }
            else
            {
                // Draw an open shackle at the caption's DPI and font size.
                var saved = g.Save();
                g.TranslateTransform(x, 0);
                g.ScaleTransform(h / 24f, h / 24f);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(SystemColors.GrayText, 2))
                using (var brush = new SolidBrush(SystemColors.GrayText))
                {
                    g.DrawArc(pen, 9, 3, 10, 10, 180, 180);
                    g.DrawLine(pen, 9, 8, 9, 13);
                    g.FillRectangle(brush, 4, 12, 13, 9);
                }
                g.Restore(saved);
            }
            TextRenderer.DrawText(g, state, groupBox4.Font, new Point(x + icons*h,0), groupBox4.ForeColor, flags);
        }

        private void SetBackupAvailability(bool ready)
        {
            registeredBackupKey = null;
            groupBox4.Text = "バックアップ｜確認中";
            buttonBackupKeys.Image = null;
            updatingBackupControls = true;
            buttonDump.Enabled = ready && !dumpInProgress;
            checkBoxScheduleDump.Enabled = ready;
            checkBoxScheduleDump.Checked = ready && Properties.Settings.Default.AutoPGDump;
            updatingBackupControls = false;
        }

        private async Task RefreshBackupAvailabilityAsync()
        {
            SetBackupAvailability(false);
            if (!dbExists) return;
            try
            {
                var settings = Properties.Settings.Default;
                var connection = new NpgsqlConnectionStringBuilder { Host = settings.PGaddress, Port = settings.PGport,
                    Username = settings.PGuser, Password = decodePassword(settings.PGpass), Database = PGdatabaseName };
                var policy = await ReadBackupPolicyAsync(connection.ConnectionString);
                if (IsDisposed) return;
                bool ready = policy.key != null;
                SetBackupAvailability(ready || !policy.required);
                registeredBackupKey = ready;
                groupBox4.Text = ready ? "バックアップ｜登録済" : (policy.required ? "バックアップ｜未登録" : "バックアップ｜未登録（暗号化なし）");
                groupBox4.Invalidate();
                buttonBackupKeys.Image = ready ? Properties.Resources.Lock : Properties.Resources.Key;
                buttonBackupKeys.TextImageRelation = TextImageRelation.ImageBeforeText;
                if (!ready && policy.required) AddLog("[Backup] 「鍵の管理」でパスフレーズ付きの復旧用キーファイルを作成すると、バックアップが使えます。");
            }
            catch (Exception)
            {
                if (!IsDisposed) groupBox4.Text = "バックアップ　｜　鍵の状態を確認できません";
            }
        }

        private async Task CheckPostgreSQLConnectionAsync()
        {
            try
            {
                SetBackupAvailability(false);
                string result = await CommonFunctions.CheckPGStatusAsync(CommonFunctions.PGdatabaseName);

                if (result == "OK")
                {

                    textBoxStatus.Text = "✅ PostgreSQLに接続成功。データベース存在確認済み。";
                    labelServer.ForeColor = Color.White;
                    labelServer.BackColor = Color.LightGreen;
                    labelDB.ForeColor = Color.White;
                    labelDB.BackColor = Color.LightGreen;
                    labelServer.Text = $"Server {Properties.Settings.Default.PGaddress} Connected";
                    labelDB.Text = CommonFunctions.PGdatabaseName + ":Ready";

                    buttonMigrate.Enabled = true;
                    buttonCreate.Enabled = true;
                    buttonImportSGML.Enabled = true;    
                    dbExists = true;
                    await RefreshBackupAvailabilityAsync();

                    // サーバーバージョンと使用する pg_dump/pg_restore をログ出力
                    try
                    {
                        string host = Properties.Settings.Default.PGaddress;
                        int port = Properties.Settings.Default.PGport;
                        string user = Properties.Settings.Default.PGuser;
                        string pwd = decodePassword(Properties.Settings.Default.PGpass);

                        var major = await CommonFunctions.GetPgServerMajorVersionAsync(host, port, user, pwd);
                        if (major.HasValue)
                            AddLog($"[PG] サーバー メジャーバージョン: {major.Value}");
                        else
                            AddLog("[PG] サーバー バージョン取得に失敗しました。");

                        var dumpPath = await CommonFunctions.FindPgExecutableAsync("pg_dump.exe", host, port, user, pwd);
                        var restorePath = await CommonFunctions.FindPgExecutableAsync("pg_restore.exe", host, port, user, pwd);
                        AddLog($"[PG] 使用予定の pg_dump: {(string.IsNullOrEmpty(dumpPath) ? "見つかりません" : dumpPath)}");
                        AddLog($"[PG] 使用予定の pg_restore: {(string.IsNullOrEmpty(restorePath) ? "見つかりません" : restorePath)}");
                    }
                    catch (Exception ex)
                    {
                        AddLog("[PG] バージョン/バイナリ検出時に例外: " + ex.Message);
                    }
                }
                else if (result == "No database")
                {

                    textBoxStatus.Text = $"⚠️ サーバー接続成功、しかしデータベース {CommonFunctions.PGdatabaseName} が存在しません。";
                    labelServer.ForeColor = Color.White;
                    labelServer.BackColor = Color.LightGreen;
                    labelDB.ForeColor = Color.Gray;
                    labelDB.BackColor = Color.LightGray;

                    labelServer.Text = $"Server {Properties.Settings.Default.PGaddress} Connected";
                    labelDB.Text = CommonFunctions.PGdatabaseName + " not found";

                    buttonMigrate.Enabled = true;
                    buttonCreate.Enabled = true;
                    buttonImportSGML.Enabled = false;
                    buttonDump.Enabled = false;

                    dbExists = false;

                    // データベースが無くてもサーバーには接続できているのでバージョンとバイナリ候補を表示
                    try
                    {
                        string host = Properties.Settings.Default.PGaddress;
                        int port = Properties.Settings.Default.PGport;
                        string user = Properties.Settings.Default.PGuser;
                        string pwd = decodePassword(Properties.Settings.Default.PGpass);

                        var major = await CommonFunctions.GetPgServerMajorVersionAsync(host, port, user, pwd);
                        if (major.HasValue)
                            AddLog($"[PG] サーバー メジャーバージョン: {major.Value}");
                        else
                            AddLog("[PG] サーバー バージョン取得に失敗しました。");

                        var dumpPath = await CommonFunctions.FindPgExecutableAsync("pg_dump.exe", host, port, user, pwd);
                        var restorePath = await CommonFunctions.FindPgExecutableAsync("pg_restore.exe", host, port, user, pwd);
                        AddLog($"[PG] 使用予定の pg_dump: {(string.IsNullOrEmpty(dumpPath) ? "見つかりません" : dumpPath)}");
                        AddLog($"[PG] 使用予定の pg_restore: {(string.IsNullOrEmpty(restorePath) ? "見つかりません" : restorePath)}");
                    }
                    catch (Exception ex)
                    {
                        AddLog("[PG] バージョン/バイナリ検出時に例外: " + ex.Message);
                    }
                }
                else
                {

                    textBoxStatus.Text = "❌ サーバー接続失敗:\r\n";
                    labelServer.ForeColor = Color.Gray;
                    labelServer.BackColor = Color.LightGray;
                    labelDB.ForeColor = Color.Gray;
                    labelDB.BackColor = Color.LightGray;

                    labelServer.Text = $"Server {Properties.Settings.Default.PGaddress} not found";
                    labelDB.Text = CommonFunctions.PGdatabaseName + " not found";

                    buttonMigrate.Enabled = false;
                    buttonCreate.Enabled = false;
                    buttonImportSGML.Enabled = false;
                    buttonDump.Enabled = false;

                    dbExists = false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private async void buttonMigrate_Click(object sender, EventArgs e)
        {
            if (!AppAuthentication.TryAuthorize(this, "database.migrate", true)) return;
            if (!_isRunning)
            {
                if (MessageBox.Show(
                    "データ移行を開始します。\n既存のテーブルは削除され、新規作成されます。\nよろしいですか？",
                    "データ移行開始確認",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    return;
                }

                _isRunning = true;
                buttonMigrate.Text = "中止";
                _cts = new CancellationTokenSource();

                // mdb設定
                string connectionMDB = $"Provider={CommonFunctions.DBProvider};Data Source={textBoxMDB.Text};Mode=Read;";

                try
                {
                    // まずテーブル作成
                    await CreateOrRecreatePgDatabaseAndTablesAsync(_cts.Token);

                    // 次にデータ移行
                    await MigrateDataAsync(_cts.Token, connectionMDB);
                }
                finally
                {
                    _isRunning = false;
                    buttonMigrate.Text = "データ移行開始";
                }
            }
            else
            {
                if (MessageBox.Show(
                    "データ移行処理を中止しますか？",
                    "処理中止確認",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    _cts.Cancel();
                }
            }
        }

        // データベース作成 & テーブル作成
        public async Task CreateOrRecreatePgDatabaseAndTablesAsync(CancellationToken ct)
        {
            try
            {
                AddLog("PostgreSQLデータベース作成処理開始");

                if (!dbExists)
                {
                    AddLog("データベースが存在しません。新規作成します。");
                    await CreatePgDatabaseAsync(CommonFunctions.PGdatabaseName, ct);
                    await Task.Run(() => AppAuthentication.ConfiguredService().Initialize(), ct);
                }
                else
                {
                    AddLog("データベースは既に存在します。");
                }

                string sqlFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "02_create_oqsdrug_data.sql");
                if (!File.Exists(sqlFilePath))
                {
                    AddLog("SQLファイルが見つかりません: " + sqlFilePath);
                    return;
                }

                string sql = await ReadFileTextAsync(sqlFilePath, ct);

                ct.ThrowIfCancellationRequested();

                AddLog("既存テーブルを削除し、テーブルを作成し直します");

                ct.ThrowIfCancellationRequested();
                await ExecuteSqlAsync(sql, ct);

                AddLog("PostgreSQLデータベース作成処理完了");
            }
            catch (OperationCanceledException)
            {
                AddLog("処理がキャンセルされました。");
            }
            catch (Exception ex)
            {
                AddLog("データベース作成処理中にエラー: " + ex.Message);
            }
        }

        private async Task<string> ReadFileTextAsync(string path, CancellationToken ct)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            using (var sr = new StreamReader(fs))
            {
                var sb = new StringBuilder();
                char[] buffer = new char[4096];
                int read;
                while ((read = await sr.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sb.Append(buffer, 0, read);
                }
                return sb.ToString();
            }
        }

        // ★ 移行処理（進捗付き）
        private async Task MigrateDataAsync(CancellationToken ct, string connection)
        {
            using (var mdbConn = new OleDbConnection(connection))
            using (var pgConn = CommonFunctions.CreatePgConnection(pgConnStr))
            {
                await mdbConn.OpenAsync();
                await pgConn.OpenAsync();

                DataTable tables = mdbConn.GetSchema("Tables");

                foreach (DataRow row in tables.Rows)
                {
                    string tableName = row["TABLE_NAME"].ToString();
                    if (tableName.StartsWith("MSys")) continue;

                    string tableNameLower = tableName.ToLower();

                    try
                    {
                        AddLog($"[テーブル: {tableName}] 移行開始...");

                        // --- レコード数取得 ---
                        int totalRecords;
                        using (var countCmd = new OleDbCommand($"SELECT COUNT(*) FROM [{tableName}]", mdbConn))
                        {
                            totalRecords = (int)countCmd.ExecuteScalar();
                        }

                        // PostgreSQL 側のカラムリスト取得
                        var pgColumns = new List<string>();
                        using (var pgColCmd = new NpgsqlCommand(
                            "SELECT column_name FROM information_schema.columns WHERE table_schema='public' AND table_name=@tbl",
                            pgConn))
                        {
                            pgColCmd.Parameters.AddWithValue("tbl", tableNameLower);
                            using (var pgReader = await pgColCmd.ExecuteReaderAsync())
                            {
                                while (await pgReader.ReadAsync())
                                {
                                    pgColumns.Add(pgReader.GetString(0).ToLower());
                                }
                            }
                        }

                        // settings テーブルでカラム不一致ならスキップ
                        if (tableNameLower == "settings")
                        {
                            var mdbColumns = new List<string>();
                            using (var schemaCmd = new OleDbCommand($"SELECT * FROM [{tableName}] WHERE 1=0", mdbConn))
                            using (var reader = await schemaCmd.ExecuteReaderAsync())
                            {
                                var schema = reader.GetSchemaTable();
                                foreach (DataRow colRow in schema.Rows)
                                {
                                    mdbColumns.Add(colRow["ColumnName"].ToString().ToLower());
                                }
                            }

                            // ID カラムは除外して比較
                            var pgCompareCols = pgColumns.Where(c => c != "id").OrderBy(c => c).ToList();
                            var mdbCompareCols = mdbColumns.Where(c => c != "id").OrderBy(c => c).ToList();

                            if (!pgCompareCols.SequenceEqual(mdbCompareCols))
                            {
                                AddLog($"[SKIP] settings テーブルのカラム構成が異なるためスキップします。");
                                continue;
                            }
                        }

                        // --- データ読み込み ---
                        using (var mdbCmd = new OleDbCommand($"SELECT * FROM [{tableName}]", mdbConn))
                        using (var reader = await mdbCmd.ExecuteReaderAsync())
                        {
                            var insertColumns = new List<string>();
                            var insertParamIndexes = new List<int>();

                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                string name = reader.GetName(i).ToLower();
                                if (name.Equals("id", StringComparison.OrdinalIgnoreCase)) continue;
                                if (!pgColumns.Contains(name)) continue; // PG に存在しないカラムはスキップ

                                insertColumns.Add($"\"{name}\"");
                                insertParamIndexes.Add(i);
                            }

                            if (insertColumns.Count == 0)
                            {
                                AddLog($"[WARN] {tableNameLower} に一致するカラムがないためスキップします。");
                                continue;
                            }

                            int batchSize = 100; // まとめる件数
                            int recordCount = 0;

                            while (true)
                            {
                                if (ct.IsCancellationRequested) throw new OperationCanceledException();

                                var sb = new StringBuilder();
                                var parameters = new List<NpgsqlParameter>();
                                int batchCount = 0;

                                sb.Append($"INSERT INTO \"{tableNameLower}\" ({string.Join(", ", insertColumns)}) VALUES ");

                                while (batchCount < batchSize && await reader.ReadAsync())
                                {
                                    var valuePlaceholders = new List<string>();

                                    for (int pIndex = 0; pIndex < insertParamIndexes.Count; pIndex++)
                                    {
                                        int colIndex = insertParamIndexes[pIndex];
                                        string paramName = $"@p{recordCount}_{pIndex}";
                                        valuePlaceholders.Add(paramName);

                                        object value = reader.IsDBNull(colIndex) ? DBNull.Value : reader.GetValue(colIndex);
                                        parameters.Add(new NpgsqlParameter(paramName, value));
                                    }

                                    sb.Append("(" + string.Join(", ", valuePlaceholders) + ")");
                                    batchCount++;
                                    recordCount++;

                                    if (batchCount < batchSize && recordCount < totalRecords)
                                        sb.Append(", ");
                                }

                                if (batchCount > 0)
                                {
                                    using (var insertCmd = new NpgsqlCommand(sb.ToString(), pgConn))
                                    {
                                        insertCmd.Parameters.AddRange(parameters.ToArray());
                                        await insertCmd.ExecuteNonQueryAsync();
                                    }

                                    AddLog($"[{tableNameLower}]{recordCount}/{totalRecords} 件移行済み");
                                }

                                if (recordCount >= totalRecords) break;
                            }
                        }

                        AddLog($"[OK] {tableNameLower} 完了");
                    }
                    catch (OperationCanceledException)
                    {
                        AddLog($"[CANCELLED] {tableNameLower} の移行が中止されました。");
                        break;
                    }
                    catch (Exception ex)
                    {
                        AddLog($"[ERROR] {tableNameLower} の移行中にエラー: {ex.Message}");
                        // 続行して次のテーブルへ
                    }
                }

                // --- 移行後に DBversion を設定 ---
                try
                {
                    // PostgreSQLなので isPg = true
                    await CommonFunctions.SetDbVersionAsync(pgConn, true, CommonFunctions.DBversion);
                    AddLog($"DBversion を {CommonFunctions.DBversion} に設定しました。");
                }
                catch (Exception ex)
                {
                    AddLog($"DBversion 設定時にエラー: {ex.Message}");
                }

                AddLog("全テーブルの移行が完了しました");
            }
        }



        private void FormPGupload_Load(object sender, EventArgs e)
        {
            textBoxMDB.Text = Properties.Settings.Default.OQSDrugData;
            textBoxPGDumpFolder.Text = Properties.Settings.Default.PGDumpFolder;

            checkBoxIncludeMasters.Checked = Properties.Settings.Default.PGDumpIncludeMasters;

        }

        private void buttonSelectMDB_Click(object sender, EventArgs e)
        {
            // ファイル選択ダイアログの設定
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "MDB files (*.mdb)|*.mdb|All files (*.*)|*.*";
            openFileDialog.Title = "OQSDrug_data.mdbを選択してください";

            // ダイアログを表示して結果を確認
            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                // 選択したファイルパスをテキストボックスに設定
                textBoxMDB.Text = openFileDialog.FileName;
            }
        }

        private void buttonClose_Click(object sender, EventArgs e)
        {
            this.Close();   
        }

        

        private async void buttonCreate_Click(object sender, EventArgs e)
        {
            if (!AppAuthentication.TryAuthorize(this, "database.recreate", true)) return;
            if (!_isRunning)
            {
                if (MessageBox.Show(
                    "既存のテーブルは削除され、新規に作成されます。\n続行しますか？",
                    "データベース初期化確認",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    return;
                }

                _isRunning = true;
                buttonCreate.Text = "中止";
                _cts = new CancellationTokenSource();

                try
                {
                    await CreateOrRecreatePgDatabaseAndTablesAsync(_cts.Token);

                    MessageBox.Show($"PostgreSQLにデータベース{PGdatabaseName}を作成しました");
                }catch (Exception ex)
                {
                    MessageBox.Show(ex.Message );
                }
                finally
                {
                    _isRunning = false;
                    buttonCreate.Text = "新規作成";
                }

                await CheckPostgreSQLConnectionAsync();
            }
            else
            {
                _cts.Cancel();
            }
        }

        private async Task CreatePgDatabaseAsync(string dbName, CancellationToken ct)
        {
            using (var conn = CommonFunctions.CreatePgConnection(adminConnStr))
            {
                await conn.OpenAsync(ct);
                using (var cmd = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", conn))
                {
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
        }

        private async Task ExecuteSqlAsync(string sql, CancellationToken ct)
        {
            using (var conn = CommonFunctions.CreatePgConnection(pgConnStr))
            {
                await conn.OpenAsync(ct);
                using (var cmd = new NpgsqlCommand(sql, conn))
                {
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
        }

        private void AddLog(string message)
        {
            if (this.IsDisposed || textBoxStatus.IsDisposed) return;

            if (textBoxStatus.InvokeRequired)
            {
                textBoxStatus.BeginInvoke((Action)(() =>
                {
                    textBoxStatus.AppendText(message + Environment.NewLine);
                    // 必要なら最終行までスクロール
                    textBoxStatus.SelectionStart = textBoxStatus.TextLength;
                    textBoxStatus.ScrollToCaret();
                }));
            }
            else
            {
                textBoxStatus.AppendText(message + Environment.NewLine);
                textBoxStatus.SelectionStart = textBoxStatus.TextLength;
                textBoxStatus.ScrollToCaret();
            }
        }

        private async void buttonImportSGML_Click(object sender, EventArgs e)
        {
            await RestoreFromBackupAsync();
        }

        // ▼ メイン：ダイアログでファイル選択→pg_restore実行
        private async Task RestoreFromBackupAsync(bool admin = true)
        {
            if (admin && !AppAuthentication.TryAuthorize(this, "database.restore", true)) return;
            using (var dlg = new OpenFileDialog { Title = "復元するバックアップを選択", Filter = BackupRecovery.ArchiveFilter })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (dlg.FileName.EndsWith(".backup.oqs", StringComparison.OrdinalIgnoreCase))
                {
                    using (var form = new BackupForm(admin && AppAuthentication.Current != null, dlg.FileName)) form.ShowDialog(this);
                    return;
                }
                var target = ConnectionFor(PGdatabaseName);
                if (!BackupRecovery.ConfirmRestore(this, dlg.FileName, target)) return;
                await RestoreLegacyWithProgressAsync(dlg.FileName, target, admin);
            }
        }

        private async Task RestoreLegacyWithProgressAsync(string path, NpgsqlConnectionStringBuilder target, bool admin)
        {
            long sent = 0, total = -1;
            var elapsed = Stopwatch.StartNew();
            var originalSize = ClientSize;
            var originalBounds = textBoxStatus.Bounds;
            if (!admin)
            {
                textBoxStatus.SetBounds(connectionGroup.Left, connectionGroup.Bottom + 8, connectionGroup.Width, 180);
                ClientSize = new Size(ClientSize.Width, textBoxStatus.Bottom + 12);
                textBoxStatus.Visible = true;
            }
            var controls = Controls.Cast<Control>().Where(c => c != textBoxStatus && c.Enabled).ToArray();
            foreach (var control in controls) control.Enabled = false;
            FormClosingEventHandler preventClose = (s,e) => { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            FormClosing += preventClose;
            using (var timer = new System.Windows.Forms.Timer { Interval = 3000 })
            {
                timer.Tick += (s,e) =>
                {
                    long size = Interlocked.Read(ref total), bytes = Interlocked.Read(ref sent);
                    string phase = size < 0 ? "復元ツールを準備中" : bytes < size
                        ? $"ファイル転送中 {bytes / 1048576.0:F1} / {size / 1048576.0:F1} MiB（{100.0 * bytes / size:F0}%）"
                        : "転送終了・PostgreSQLの復元処理完了を待機中";
                    AddLog($"[復元 {elapsed.Elapsed:hh\\:mm\\:ss}] {phase}");
                };
                try
                {
                    AddLog("[復元開始] " + Path.GetFileName(path));
                    timer.Start();
                    await Task.Run(() => BackupRecovery.RestoreLegacy(path, target, (position,length) =>
                    {
                        Interlocked.Exchange(ref total,length);
                        Interlocked.Exchange(ref sent,position);
                    }));
                    timer.Stop();
                    AddLog("[復元完了] " + Path.GetFileName(path));
                    MessageBox.Show(this,"復元しました。");
                }
                catch (Exception ex)
                {
                    timer.Stop();
                    AddLog("[復元失敗] " + ex.Message);
                    MessageBox.Show(this,ex.Message);
                }
                finally
                {
                    FormClosing -= preventClose;
                    foreach (var control in controls) control.Enabled = true;
                    if (!admin) { textBoxStatus.Visible = false; textBoxStatus.Bounds = originalBounds; ClientSize = originalSize; }
                }
            }
        }

        private async void buttonDump_Click(object sender, EventArgs e)
        {
            if (!AppAuthentication.TryAuthorize(this, "database.backup", true)) return;
            if (MessageBox.Show("PostgreSQLデータのバックアップを作成しますか？", "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            if (!Directory.Exists(textBoxPGDumpFolder.Text))
            {
                MessageBox.Show("バックアップ先フォルダを指定してから実行してください");
                return;
            }

            buttonDump.Enabled = false;
            dumpInProgress = true;
            var oldText = buttonDump.Text;
            buttonDump.Text = "バックアップ中…";
            Cursor = Cursors.WaitCursor;

            try
            {
                // 時刻プレフィックス付けたいならこの行を使う：
                // Action<string> uiLog = m => AddLog($"[{DateTime.Now:HH:mm:ss}] {m}");
                // その場合は log: uiLog を渡す。

                AddLog("[Backup] 手動バックアップ開始…");
                var result = await CommonFunctions.TryRunScheduledDumpAsync(
                    force: true,
                    log: AddLog,                     // ← そのまま渡してOK
                    ct: System.Threading.CancellationToken.None
                );

                switch (result)
                {
                    case BackupOutcome.Success:
                        AddLog("[Backup] 手動バックアップ: 完了");
                        break;
                    case BackupOutcome.Skipped:
                        AddLog("[Backup] 手動バックアップ: スキップ（間隔未経過 or 実行中）");
                        break;
                    default:
                        AddLog("[Backup] 手動バックアップ: 失敗");
                        break;
                }
            }
            catch (Exception ex)
            {
                AddLog("[Backup] 例外: " + ex.Message);
            }
            finally
            {
                dumpInProgress = false;
                if (!IsDisposed) await RefreshBackupAvailabilityAsync();
                buttonDump.Text = oldText;
                Cursor = Cursors.Default;
            }
        }

        private void buttonPGDumpFolderSelect_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "バックアップの保存先フォルダを選択してください";
                fbd.ShowNewFolderButton = true;

                if (fbd.ShowDialog(this) != DialogResult.OK) return;

                string folder = fbd.SelectedPath;
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    MessageBox.Show($"[Backup] フォルダが無効です: {folder}");
                }
                else
                {
                    textBoxPGDumpFolder.Text = folder;
                    Properties.Settings.Default.PGDumpFolder = folder;
                    Properties.Settings.Default.Save();
                }
            }
        }

        private async void buttonBackupKeys_Click(object sender, EventArgs e)
        {
            if (!AppAuthentication.TryAuthorize(this, "backup.settings", true)) return;
            var actor = AppAuthentication.Current;
            var service = AppAuthentication.Service ?? AppAuthentication.ConfiguredService();
            if (actor == null)
            {
                using (var login = new AuthenticationLoginForm(service))
                {
                    if (login.ShowDialog(this) != DialogResult.OK) return;
                    actor = login.VerifiedUser;
                }
            }
            using (var form = new BackupForm(true, keyService:service, keyUser:actor)) form.ShowDialog(this);
            await RefreshBackupAvailabilityAsync();
        }

        private void checkBoxIncludeMasters_CheckedChanged(object sender, EventArgs e)
        {
            if (Properties.Settings.Default.PGDumpIncludeMasters == checkBoxIncludeMasters.Checked) return;
            Properties.Settings.Default.PGDumpIncludeMasters = checkBoxIncludeMasters.Checked;
            Properties.Settings.Default.Save();
        }

        private void checkBoxScheduleDump_CheckedChanged(object sender, EventArgs e)
        {
            if (updatingBackupControls || !checkBoxScheduleDump.Enabled) return;
            Properties.Settings.Default.AutoPGDump = checkBoxScheduleDump.Checked;
            Properties.Settings.Default.Save();
        }

        private async void buttonListContent_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "バックアップファイルを選択";
                dlg.Filter = "PG Dump (*.backup;*.dump;*.tar)|*.backup;*.dump;*.tar|すべてのファイル (*.*)|*.*";
                dlg.CheckFileExists = true;
                dlg.Multiselect = false;

                // 既定フォルダ：textBoxPGDumpFolder.Text → だめならドキュメント
                string initial = (textBoxPGDumpFolder != null) ? textBoxPGDumpFolder.Text : null;
                if (string.IsNullOrWhiteSpace(initial) || !Directory.Exists(initial))
                    initial = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                dlg.InitialDirectory = initial;

                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string backupPath = dlg.FileName;
                AddLog($"[Inspect] 対象: {backupPath}");

                // 必要なら設定からパスワードを復号
                string password = CommonFunctions.decodePassword(Properties.Settings.Default.PGpass);

                try
                {
                    // テーブル「データが入っているもの」だけ見たいなら dataOnly: true
                    // （全部見たいなら両方 false、定義も含めたテーブル系だけ見たいなら tablesOnly: true）
                    var lines = await ListDumpContents(backupPath, password, tablesOnly: false, dataOnly: true);

                    if (lines == null || lines.Length == 0)
                    {
                        AddLog("[Inspect] 一致するエントリがありません。");
                        return;
                    }

                    foreach (var line in lines)
                        AddLog(line);
                }
                catch (Exception ex)
                {
                    AddLog("[Inspect] エラー: " + ex.Message);
                }
            }
        }
    }
}

