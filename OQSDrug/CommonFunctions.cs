using Npgsql;
using NpgsqlTypes;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.OleDb;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;


namespace OQSDrug
{
    public sealed class MedRankRow
    {
        public string DrugC { get; set; } = "";   // レセプトコード（そのまま）
        public string DrugN { get; set; } = "";   // 薬剤名（コード空欄時のため常に保持）
        public long PtID { get; set; }
        public double ChronicScore { get; set; }  // 0〜1
        public double AcuteScore { get; set; }    // 0〜1
        public int PrescriptionCount { get; set; }
        public double? TypicalIntervalDays { get; set; }
        public string EstimatedEndDate { get; set; }
        public string LatestDate { get; set; } = "";  // "yyyyMMdd" 形式の最新投薬日
        public int DaysSinceLast { get; set; }        // 直近性（小さいほど最近）
        public string RankLabel { get; set; } = "";   // ①〜④相当のラベル
        public string Note { get; set; } = "";        // 短い説明（中断リスクなど）
    }
    public enum BackupOutcome
    {
        Success,
        Skipped,
        Failed
    }
    public static class CommonFunctions
    {
        // グローバル変数の定義
        public static string PGdatabaseName = "OQSDrug_data";

        public static string DBversion = "2";

        public static string DBProvider = "";
        public static string connectionOQSdata = "";
        public static string connectionReadOQSdata = "";
        public static bool DataDbLock = false;
        private static readonly SemaphoreSlim DataDbGate = new SemaphoreSlim(1, 1);

        // 成分判定に使うプレフィックス長（必要なら設定化）
        private const int YJ_ING_PREFIX_LEN = 7;

        public static bool _readySGML = false;
        
        public static List<string[]> RSBDI = new List<string[]>();
        public static List<string[]> SGMLDI = new List<string[]>();

        // Korodata Dictionary
        public static Dictionary<string, string> ReceptToMedisCodeMap = new Dictionary<string, string>();

        public static string NormalizeDrugCode(string drugCode)
        {
            if (string.IsNullOrWhiteSpace(drugCode)) return "";

            string normalized = drugCode.Trim();
            if (normalized.EndsWith(".0", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(0, normalized.Length - 2);
            }

            return normalized;
        }

        public static bool TryGetMedisCodeForRecept(string receptCode, out string medisCode)
        {
            medisCode = "";
            if (ReceptToMedisCodeMap == null || ReceptToMedisCodeMap.Count == 0)
            {
                return false;
            }

            string raw = receptCode?.Trim() ?? "";
            if (!string.IsNullOrEmpty(raw) &&
                ReceptToMedisCodeMap.TryGetValue(raw, out medisCode) &&
                !string.IsNullOrWhiteSpace(medisCode))
            {
                return true;
            }

            string normalized = NormalizeDrugCode(receptCode);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            return ReceptToMedisCodeMap.TryGetValue(normalized, out medisCode) && !string.IsNullOrWhiteSpace(medisCode);
        }

        public static async Task<int> RefreshReceptToMedisCodeMapFromDbAsync()
        {
            if (Properties.Settings.Default.DBtype != "pg")
            {
                return ReceptToMedisCodeMap?.Count ?? 0;
            }

            const string sql = "SELECT drugc, yj_code FROM public.drug_code_map WHERE drugc IS NOT NULL AND yj_code IS NOT NULL";
            var temp = new Dictionary<string, string>();

            using (var conn = GetDbConnection(true))
            {
                if (conn is DbConnection dbConn) await dbConn.OpenAsync().ConfigureAwait(false);
                else conn.Open();

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = sql;
                    using (var reader = await ((DbCommand)cmd).ExecuteReaderAsync().ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync().ConfigureAwait(false))
                        {
                            string drugc = NormalizeDrugCode(reader["drugc"]?.ToString());
                            string yj = reader["yj_code"]?.ToString()?.Trim() ?? "";

                            if (!string.IsNullOrEmpty(drugc) && !string.IsNullOrEmpty(yj) && !temp.ContainsKey(drugc))
                            {
                                temp[drugc] = yj;
                            }
                        }
                    }
                }
            }

            ReceptToMedisCodeMap.Clear();
            foreach (var kv in temp)
            {
                ReceptToMedisCodeMap[kv.Key] = kv.Value;
            }

            return ReceptToMedisCodeMap.Count;
        }

        // 基準値を格納する辞書
        public static Dictionary<string, TKKReference> TKKreferenceDict = new Dictionary<string, TKKReference>();

        // 個人フォルダ
        public static readonly string PersonalFolder =
            Environment.GetFolderPath(Environment.SpecialFolder.Personal);

        // OQSフォルダ
        public static readonly string OQSFolder =
            Path.Combine(PersonalFolder, "OQSDrug");

        // ログファイルパス
        public static readonly string LogFile =
            Path.Combine(OQSFolder, $"OQSDrug_{Environment.MachineName}_{DateTime.Now:yyyyMMdd}.log");

        // UIログ出力用コールバック（timestamp, message）
        public static SynchronizationContext UiSync;   // フィールドを追加しておく
                                                       // フォームのLoadで： CommonFunctions.UiSync = SynchronizationContext.Current;

        public static Action<string, string> UiLogCallback; // (timestamp, message)

        // OpenAI互換APIのモデル一覧
        public static List<ModelInfo> llmModelList = new List<ModelInfo>();

        //PGDump
        public static DateTime? lastDumped = null;                   // 最後に成功した時刻（ローカル時刻）
        public static readonly TimeSpan DumpInterval = TimeSpan.FromHours(3);
        public static readonly TimeSpan Retention = TimeSpan.FromDays(7);
        private static readonly SemaphoreSlim _dumpGate = new SemaphoreSlim(1, 1); // 重複実行防止


        // 基準値を格納するクラス
        public class TKKReference
        {
            public string ItemCode { get; set; }
            public string ItemName { get; set; }
            public string CompairType { get; set; }
            public string Limit1 { get; set; }
            public string Limit2 { get; set; }
            public int? Sex { get; set; }
        }


        public static void SnapToScreenEdges(Form form, int snapDistance, int snapCompPixel)
        {
            Rectangle workingArea = Screen.FromControl(form).WorkingArea;

            int newX = form.Left;
            int newY = form.Top;

            if (Math.Abs(form.Left - workingArea.Left) <= snapDistance)
            {
                newX = workingArea.Left - snapCompPixel;
            }
            else if (Math.Abs(form.Right - workingArea.Right) <= snapDistance)
            {
                newX = workingArea.Right - form.Width + snapCompPixel;
            }

            if (Math.Abs(form.Top - workingArea.Top) <= snapDistance)
            {
                newY = workingArea.Top;
            }
            else if (Math.Abs(form.Bottom - workingArea.Bottom) <= snapDistance)
            {
                newY = workingArea.Bottom - form.Height + snapCompPixel;
            }

            form.Location = new Point(newX, newY);
        }


        public static async Task<bool> RetryClipboardSetTextAsync(string text)
        {
            if (!await AppAuthentication.TryRecordAsync(null, "clipboard.copy")) return false;
            const int maxRetries = 10;
            const int baseDelayMs = 50;  // 50,100,150...
            const int timeoutMs = 2000;  // 1試行あたりのタイムアウト

            if (text == null) text = string.Empty;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                var tcs = new TaskCompletionSource<bool>();

                var th = new Thread(() =>
                {
                    try
                    {
                        // 遅延レンダリング由来の固まりを避けるため、形式を明示＋copy=true
                        var data = new DataObject();
                        data.SetData(DataFormats.UnicodeText, true, text);
                        Clipboard.SetDataObject(data, /*copy:*/ true);
                        tcs.TrySetResult(true);
                    }
                    catch (System.Runtime.InteropServices.ExternalException)
                    {
                        // 「他プロセスが使用中」は false で返して上位でリトライ
                        tcs.TrySetResult(false);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                });

                th.IsBackground = true;
                th.SetApartmentState(ApartmentState.STA);
                th.Start();

                // タイムアウト監視
                var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
                if (completed == tcs.Task)
                {
                    // 4.8 互換：成功判定
                    if (tcs.Task.IsCompleted && !tcs.Task.IsFaulted && !tcs.Task.IsCanceled && tcs.Task.Result)
                        return true; // 成功

                    // Result==false（使用中）→下でリトライ
                }
                // タイムアウト or 使用中 → 少し待って再試行（指数バックオフ）
                await Task.Delay(baseDelayMs * (attempt + 1));
            }

            return false;
        }


        public static async Task<bool> WaitForDbUnlock(int maxWaitms)
        {
            int interval = 10;
            int retry = maxWaitms / interval;
            for (int i = 0; i < retry; i++)
            {
                if (DataDbLock)
                {
                    await Task.Delay(interval);
                }
                else
                {
                    return true;
                }
            }
            return false;
        }

        public static async Task<bool> TryEnterDataDbAsync(int maxWaitms)
        {
            if (await DataDbGate.WaitAsync(maxWaitms).ConfigureAwait(false))
            {
                DataDbLock = true;
                return true;
            }

            return false;
        }

        public static void ExitDataDb()
        {
            DataDbLock = false;
            try
            {
                DataDbGate.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }

        // 基準値を取得して辞書に格納
        public static async Task<Dictionary<string, TKKReference>> LoadTKKReference()
        {
            var dict = new Dictionary<string, TKKReference>();

            try
            {
                string query = "SELECT ItemCode, ItemName, CompairType, Limit1, Limit2, Sex FROM TKK_reference";

                if (Properties.Settings.Default.DBtype == "pg")
                {
                    using (var connection = (NpgsqlConnection)GetDbConnection())
                    using (var command = new NpgsqlCommand(query, connection))
                    {
                        await connection.OpenAsync();
                        using (var reader = await command.ExecuteReaderAsync())
                        {
                            while (reader.Read())
                            {
                                AddTKKReferenceRow(dict, reader);
                            }
                        }
                    }
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(connectionReadOQSdata))
                    {
                        throw new InvalidOperationException("OQSDrugData の接続文字列が未設定です。設定を確認してください。");
                    }

                    using (OleDbConnection connection = new OleDbConnection(connectionReadOQSdata))
                    {
                        await connection.OpenAsync();
                        using (var command = new OleDbCommand(query, connection))
                        using (var reader = await command.ExecuteReaderAsync())
                        {
                            while (reader.Read())
                            {
                                AddTKKReferenceRow(dict, reader);
                            }
                        }
                    }
                }

                return dict;
            }
            catch (Exception ex)
            {
                await AddLogAsync("特定健診基準値の読み込みに失敗しました: " + ex.Message);
                return new Dictionary<string, TKKReference>();
            }
        }

        private static void AddTKKReferenceRow(Dictionary<string, TKKReference> dict, IDataRecord record)
        {
            string itemCode = record["ItemCode"]?.ToString() ?? "";
            if (itemCode.Length <= 3) return;

            itemCode = itemCode.Substring(0, 4);
            string itemName = record["ItemName"]?.ToString() ?? "";
            string compairType = record["CompairType"]?.ToString() ?? "";
            string limit1 = record["Limit1"]?.ToString() ?? "";
            string limit2 = record["Limit2"]?.ToString() ?? "";
            int? sex = record["Sex"] == DBNull.Value ? 0 : (int?)Convert.ToInt32(record["Sex"]);

            if (sex == 0) // 男女共通
            {
                dict[$"1_{itemCode}"] = new TKKReference
                {
                    ItemCode = itemCode,
                    ItemName = itemName,
                    CompairType = compairType,
                    Limit1 = limit1,
                    Limit2 = limit2,
                    Sex = sex
                };
                dict[$"2_{itemCode}"] = new TKKReference
                {
                    ItemCode = itemCode,
                    ItemName = itemName,
                    CompairType = compairType,
                    Limit1 = limit1,
                    Limit2 = limit2,
                    Sex = sex
                };
            }
            else
            {
                dict[$"{sex}_{itemCode}"] = new TKKReference
                {
                    ItemCode = itemCode,
                    ItemName = itemName,
                    CompairType = compairType,
                    Limit1 = limit1,
                    Limit2 = limit2,
                    Sex = sex
                };
            }
        }

        /// <summary>
        /// UIとファイルにログを追加
        /// </summary>
        // 改訂版 AddLogAsync
        public static async Task AddLogAsync(string message, bool fileOnly = false)
        {
            message = NormalizeLogMessage(message);
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            var now = DateTime.Now; // 表示はローカルでOK（UTCにしたいなら DateTime.UtcNow）
            string timestamp = now.ToString("yy-MM-dd HH:mm:ss");
            string fullMessage = $"{timestamp} {message}";

            // UI表示（非同期ポスト：呼び出し元をブロックしない）
            if (!fileOnly && UiLogCallback != null)
            {
                var sync = UiSync;
                if (sync != null)
                {
                    sync.Post(_ =>
                    {
                        try { UiLogCallback(timestamp, message); }
                        catch { /* UI側で安全に握りつぶす */ }
                    }, null);
                }
                else
                {
                    // 同期コンテキストがない場合は最悪ベストエフォート
                    // UI以外の処理にしておく（UIスレッドでなければ直接触らない）
                }
            }

            // ファイル保存（本物の非同期I/O）
            await SaveLogToFileAsync(fullMessage).ConfigureAwait(false);
        }

        private static string NormalizeLogMessage(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(message.Length);
            foreach (char ch in message)
            {
                if (ch == '\r' || ch == '\n' || ch == '\t')
                {
                    sb.Append(' ');
                }
                else if (!char.IsControl(ch))
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString().Trim();
        }

        /// <summary>ログファイルに非同期追記</summary>
        private static async Task SaveLogToFileAsync(string logEntry)
        {
            try
            {
                if (!Directory.Exists(OQSFolder))
                {
                    Directory.CreateDirectory(OQSFolder);
                }

                // useAsync:true で FileStream を開く
                using (var fs = new FileStream(
                    LogFile,
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.ReadWrite,
                    bufferSize: 4096,
                    useAsync: true))
                using (var writer = new StreamWriter(fs))
                {
                    await writer.WriteLineAsync(logEntry).ConfigureAwait(false);
                    await writer.FlushAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                // ファイルI/OはUIをブロックしないようにConsoleへ
                System.Diagnostics.Debug.WriteLine($"[Log] {ex.Message}");
            }
        }

        // Access/PG 併用対策関数

        internal static NpgsqlConnection CreatePgConnection(string connection, string caFile = null)
        {
            var builder = new NpgsqlConnectionStringBuilder(connection);
            caFile = caFile ?? Properties.Settings.Default.PGTlsCA;
            if (!string.IsNullOrEmpty(caFile))
            {
                builder.SslMode = SslMode.VerifyFull;
                builder.RootCertificate = caFile;
            }
            return new NpgsqlConnection(builder.ConnectionString);
        }

        internal static void ConfigurePgTls(ProcessStartInfo process)
        {
            string caFile = Properties.Settings.Default.PGTlsCA;
            if (string.IsNullOrEmpty(caFile)) return;
            process.EnvironmentVariables["PGSSLMODE"] = "verify-full";
            process.EnvironmentVariables["PGSSLROOTCERT"] = caFile;
            process.EnvironmentVariables["PGGSSENCMODE"] = "disable";
        }

        public static IDbConnection GetDbConnection(bool ReadOnly = true)
        {
            if (Properties.Settings.Default.DBtype == "pg")
            {
                string connStr = $"Host={Properties.Settings.Default.PGaddress};" +
                                 $"Port={Properties.Settings.Default.PGport};" +
                                 $"Username={Properties.Settings.Default.PGuser};" +
                                 $"Password={decodePassword(Properties.Settings.Default.PGpass)};" +
                                 $"Database={PGdatabaseName}";
                return CommonFunctions.CreatePgConnection(connStr);
            }
            else
            {
                if (ReadOnly)
                {
                    return new OleDbConnection(connectionReadOQSdata);
                }
                else
                {
                    return new OleDbConnection(connectionOQSdata);
                }
            }
        }


        public static DataTable PivotDataTable(
            DataTable sourceTable,
            string[] rowFields,
            string columnField,
            string valueField,
            Func<IEnumerable<object>, object> aggregateFunc = null)
        {
            DataTable pivotTable = new DataTable();

            // 結合したRowKeyを作成
            var rowKeys = sourceTable.AsEnumerable()
                .Select(r => string.Join("|", rowFields.Select(f => r[f].ToString())))
                .Distinct()
                .ToList();

            var columnKeys = sourceTable.AsEnumerable()
                .Select(r => r[columnField].ToString())
                .Distinct()
                .OrderBy(x => x)
                .ToList();

            // 列構成の作成
            foreach (var f in rowFields)
            {
                pivotTable.Columns.Add(f);
            }
            foreach (var col in columnKeys)
            {
                pivotTable.Columns.Add(col);
            }

            // データの格納
            foreach (var key in rowKeys)
            {
                var newRow = pivotTable.NewRow();
                var keyParts = key.Split('|');

                for (int i = 0; i < rowFields.Length; i++)
                {
                    newRow[rowFields[i]] = keyParts[i];
                }

                var matches = sourceTable.AsEnumerable()
                    .Where(r => string.Join("|", rowFields.Select(f => r[f].ToString())) == key);

                foreach (var col in columnKeys)
                {
                    var values = matches
                        .Where(r => r[columnField].ToString() == col)
                        .Select(r => r[valueField]);

                    newRow[col] = aggregateFunc != null ? aggregateFunc(values) : values.FirstOrDefault();
                }

                pivotTable.Rows.Add(newRow);
            }

            return pivotTable;
        }


        public static void AddDbParameter(IDbCommand cmd, string name, object value)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name; // OleDbは位置指定だが、名前はそのままでOK

            if (value is DateTime dt)
            {
                if (Properties.Settings.Default.DBtype == "pg")
                {
                    // PostgreSQL: 必ず UTC で渡す（timestamptz の Kind=Utc 必須）
                    if (dt.Kind == DateTimeKind.Unspecified)
                    {
                        // 未指定ならローカル想定→UTCへ
                        dt = DateTime.SpecifyKind(dt, DateTimeKind.Local);
                    }
                    dt = dt.ToUniversalTime();
                    p.DbType = DbType.DateTime;
                    p.Value = dt;
                }
                else
                {
                    // Access(OleDb): ローカル時刻の「文字列」で渡すのが安全
                    // ※ DateTimeのままだと「データ型が一致しません」になりがち
                    var local = (dt.Kind == DateTimeKind.Utc) ? dt.ToLocalTime() : dt;
                    p.DbType = DbType.String;
                    p.Value = local.ToString("yyyy-MM-dd HH:mm:ss");
                }
            }
            else
            {
                // DateTime以外はそのまま
                p.Value = value ?? DBNull.Value;
            }

            cmd.Parameters.Add(p);
        }


        public static string ConvertSqlForOleDb(string sql)
        {
            if (Properties.Settings.Default.DBtype == "pg") return sql;
            if (string.IsNullOrEmpty(sql)) return sql;

            // @param を ? に置換（@の後は英字 or _ で開始、その後は英数字 or _）
            return Regex.Replace(sql, @"@([A-Za-z_][A-Za-z0-9_]*)", "?");
        }

        public static async Task<string> CheckPGStatusAsync(
             string databaseName,
             string tableName = "",
             int timeoutMs = 5000) // タイムアウト(ms)
        {
            // Npgsqlの接続/コマンドタイムアウトは秒単位
            int timeoutSec = Math.Max(1, timeoutMs / 1000);

            string baseConnStr =
                $"Host={Properties.Settings.Default.PGaddress};" +
                $"Port={Properties.Settings.Default.PGport};" +
                $"Username={Properties.Settings.Default.PGuser};" +
                $"Password={decodePassword(Properties.Settings.Default.PGpass)};" +
                $"Timeout={timeoutSec};" +            // 接続タイムアウト(秒)
                $"Command Timeout={timeoutSec};";     // コマンドタイムアウト(秒)

            string fullConnStr = baseConnStr + $"Database={databaseName};";

            try
            {
                using (var cts = new CancellationTokenSource(timeoutMs))
                using (var conn = CommonFunctions.CreatePgConnection(fullConnStr))
                {
                    // --- 接続（タイムアウトあり） ---
                    var openTask = conn.OpenAsync(cts.Token);
                    if (await Task.WhenAny(openTask, Task.Delay(timeoutMs, cts.Token)) != openTask)
                        return "No server"; // タイムアウト＝接続NG

                    // 例外（認証失敗など）があればここで吐かせる
                    await openTask;

                    if (!string.IsNullOrEmpty(tableName))
                    {
                        const string sql = @"
                    SELECT 1
                    FROM information_schema.tables
                    WHERE table_schema = 'public'
                      AND (table_name = @tname_lower OR table_name = @tname_exact)
                    LIMIT 1;";

                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.CommandText = sql;
                            CommonFunctions.AddDbParameter(cmd, "@tname_lower", tableName.ToLower());
                            CommonFunctions.AddDbParameter(cmd, "@tname_exact", tableName);

                            // --- クエリ（タイムアウトあり） ---
                            var execTask = ((DbCommand)cmd).ExecuteScalarAsync(cts.Token);
                            if (await Task.WhenAny(execTask, Task.Delay(timeoutMs, cts.Token)) != execTask)
                                return "No server"; // タイムアウト＝接続NG

                            var exists = await execTask;
                            return (exists != null)
                                ? "OK"
                                : $"エラー: テーブル '{tableName}' が存在しません。";
                        }
                    }

                    return "OK";
                }
            }
            // 指定DBが存在しない（3D000）
            catch (Npgsql.PostgresException pgex) when (pgex.SqlState == "3D000")
            {
                // 接続自体は生きているので "No database"
                return "No database";
            }
            catch (TaskCanceledException)
            {
                // 任意の待機/実行タイムアウトをまとめて接続NG扱い
                return "No server";
            }
            catch
            {
                // DNS失敗、ネットワーク不通、認証/SSL失敗 なども接続NG扱い
                return "No server";
            }
        }

        //Upgrade Backend DB 
        public static async Task<bool> CheckDBVersionAsync(string databaseVersion)
        {
            try
            {
                using (var conn = GetDbConnection(false))
                {
                    await ((DbConnection)conn).OpenAsync();
                    bool isPg = (Properties.Settings.Default.DBtype == "pg");

                    bool tableExists = false;
                    bool hasSettingValueCol = false;

                    // --- テーブル・列確認 ---
                    if (isPg)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.CommandText = "SELECT 1 FROM information_schema.tables WHERE table_schema='public' AND table_name='settings'";
                            tableExists = (await ((DbCommand)cmd).ExecuteScalarAsync()) != null;
                        }

                        if (tableExists)
                        {
                            using (var cmd = conn.CreateCommand())
                            {
                                cmd.CommandText = "SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name='settings' AND column_name='setting_value'";
                                hasSettingValueCol = (await ((DbCommand)cmd).ExecuteScalarAsync()) != null;
                            }
                        }
                    }
                    else
                    {
                        var ole = (OleDbConnection)conn;
                        var tables = ole.GetSchema("Tables", new string[] { null, null, "settings", "TABLE" });
                        tableExists = tables.Rows.Count > 0;

                        if (tableExists)
                        {
                            var cols = ole.GetSchema("Columns", new string[] { null, null, "settings", null });
                            hasSettingValueCol = cols.AsEnumerable().Any(r => string.Equals(r["COLUMN_NAME"]?.ToString(), "setting_value", StringComparison.OrdinalIgnoreCase));
                        }
                    }

                    // --- 再作成が必要な場合 ---
                    if (!tableExists || !hasSettingValueCol)
                    {
                        await DropAndCreateSettingsTableAsync(conn, isPg);
                        AddLogAsync("[CheckDBVersionAsync] settingテーブルを再作成しました");
                    }

                    // --- version の取得 ---
                    string currentVersion = await GetCurrentDbVersionAsync(conn, isPg);

                    if (string.IsNullOrEmpty(currentVersion))
                    {
                        // バージョンキーが無ければ初期設定
                        await SetDbVersionAsync(conn, isPg, databaseVersion);
                        AddLogAsync($"[CheckDBVersionAsync] 初期バージョンを {databaseVersion} に設定しました。");
                    }
                    else
                    {
                        // バージョン比較
                        if (Convert.ToUInt16(currentVersion) < Convert.ToUInt16(databaseVersion))
                        {
                            AddLogAsync($"[CheckDBVersionAsync] バージョンアップ検出: {currentVersion} → {databaseVersion}");
                            await UpgradeDatabaseAsync(conn, isPg, currentVersion, databaseVersion);
                            await SetDbVersionAsync(conn, isPg, databaseVersion);
                            AddLogAsync($"[CheckDBVersionAsync] バージョンを {databaseVersion} に更新しました。");
                        }
                        else
                        {
                            AddLogAsync($"[CheckDBVersionAsync] バージョンは最新 ({currentVersion}) です。");
                        }
                    }

                    return true;
                }
            }
            catch (Exception ex)
            {
                AddLogAsync($"[CheckDBVersionAsync] エラー: {ex.Message}");
                return false;
            }

        }

        public static async Task DropAndCreateSettingsTableAsync(IDbConnection conn, bool isPg)
        {
            if (isPg)
            {
                using (var drop = conn.CreateCommand())
                {
                    drop.CommandText = "DROP TABLE IF EXISTS public.settings CASCADE;";
                    await ((DbCommand)drop).ExecuteNonQueryAsync();
                }
                using (var create = conn.CreateCommand())
                {
                    create.CommandText = @"CREATE TABLE public.settings (
                id SERIAL PRIMARY KEY,
                key VARCHAR(255) NOT NULL UNIQUE,
                setting_value VARCHAR(255)
            );";
                    await ((DbCommand)create).ExecuteNonQueryAsync();
                }
            }
            else
            {
                using (var drop = conn.CreateCommand())
                {
                    drop.CommandText = "DROP TABLE settings";
                    try { await ((DbCommand)drop).ExecuteNonQueryAsync(); } catch { }
                }
                using (var create = conn.CreateCommand())
                {
                    create.CommandText = @"CREATE TABLE settings (
                id AUTOINCREMENT PRIMARY KEY,
                [key] TEXT(255) NOT NULL,
                setting_value TEXT(255)
            )";
                    await ((DbCommand)create).ExecuteNonQueryAsync();
                }
                using (var uniq = conn.CreateCommand())
                {
                    uniq.CommandText = "CREATE UNIQUE INDEX settings_key_uq ON settings([key])";
                    await ((DbCommand)uniq).ExecuteNonQueryAsync();
                }
            }
        }

        public static async Task<string> GetCurrentDbVersionAsync(IDbConnection conn, bool isPg)
        {
            try
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT setting_value FROM settings WHERE key=@k";
                    cmd.CommandText = ConvertSqlForOleDb(cmd.CommandText);
                    AddDbParameter(cmd, "@k", "version");
                    var val = await ((DbCommand)cmd).ExecuteScalarAsync();
                    return val?.ToString();
                }
            }
            catch
            {
                return null;
            }
        }

        public static async Task SetDbVersionAsync(IDbConnection conn, bool isPg, string version)
        {
            using (var cmd = conn.CreateCommand())
            {
                if (isPg)
                {
                    cmd.CommandText = @"INSERT INTO settings (key, setting_value) VALUES (@k, @v)
                ON CONFLICT (key) DO UPDATE SET setting_value = EXCLUDED.setting_value";
                }
                else
                {
                    cmd.CommandText = "UPDATE settings SET setting_value=@v WHERE [key]=@k";
                    cmd.CommandText = ConvertSqlForOleDb(cmd.CommandText);
                }
                AddDbParameter(cmd, "@k", "version");
                AddDbParameter(cmd, "@v", version);
                int affected = await ((DbCommand)cmd).ExecuteNonQueryAsync();

                if (!isPg && affected == 0)
                {
                    using (var ins = conn.CreateCommand())
                    {
                        ins.CommandText = "INSERT INTO settings ([key], setting_value) VALUES (@k, @v)";
                        ins.CommandText = ConvertSqlForOleDb(ins.CommandText);
                        AddDbParameter(ins, "@k", "version");
                        AddDbParameter(ins, "@v", version);
                        await ((DbCommand)ins).ExecuteNonQueryAsync();
                    }
                }
            }
        }

       
        public static async Task UpgradeDatabaseAsync(IDbConnection conn, bool isPg, string oldVersion, string newVersion)
        {
            // ここにバージョンアップ処理（例: ALTER TABLE 追加等）
            AddLogAsync($"[DB] バージョンアップ処理実行: {oldVersion} → {newVersion}");
            await Task.CompletedTask;
        }

        /// <summary>
        /// 限度額適用認定証区分コードを画面表示用の証区分文字列に変換する。
        /// 入力は文字列("1","2","3")または数値でも受け付ける。null/空/不正値は空文字を返す。
        /// </summary>
        public static string ConvertCertificateKindToDisplay(object code)
        {
            if (code == null) return string.Empty;

            string s = code.ToString().Trim();
            if (string.IsNullOrEmpty(s)) return string.Empty;

            // 文字列でも数値でも扱えるようにする
            if (int.TryParse(s, out int n))
            {
                switch (n)
                {
                    case 1:
                        return "限度額適用認定証";
                    case 2:
                        return "限度額適用・標準負担額減額認定証";
                    case 3:
                        return "標準負担額減額認定証";
                    default:
                        return string.Empty;
                }
            }

            // 数値でない場合は厳密なマッチがない限り空文字
            return string.Empty;
        }

        /// <summary>
        /// 限度額適用認定証適用区分コードを画面表示用の適用区分文字列に変換する。
        /// 入力は前後の空白をtrimし大文字化して比較する。null/空/不正値は空文字を返す。
        /// </summary>
        public static string ConvertApplicationKindToDisplay(string code)
        {
            if (string.IsNullOrEmpty(code)) return string.Empty;

            string k = code.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(k)) return string.Empty;

            switch (k)
            {
                // A系
                case "A01": return "ア";
                case "A02": return "イ";
                case "A03": return "ウ";
                case "A04": return "エ";
                case "A05": return "オ";
                case "A06": return "オ（境）";

                // B系
                case "B01": return "ア:現役並みⅢ";
                case "B02": return "イ:現役並みⅡ";
                case "B03": return "ウ:現役並みⅠ";
                case "B04": return "エ:一般";
                case "B05": return "オ:低所得Ⅱ";
                case "B06": return "オ:低所得Ⅰ";
                case "B07": return "オ:低所得Ⅰ（老福）";
                case "B08": return "オ:低所得（境）";
                case "B09": return "カ:一般Ⅱ";
                case "B10": return "キ:一般Ⅰ";

                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// 任意のDataTableをクロス集計（Pivot）する汎用関数
        /// </summary>
        /// <param name="source">元のDataTable</param>
        /// <param name="rowFields">行方向に残す列名の配列</param>
        /// <param name="columnField">列方向に展開する列名（値が列見出しになる）</param>
        /// <param name="dataField">集計対象の列名（値がセルに入る）</param>
        /// <param name="aggregate">集計関数（nullの場合はSum）</param>
        /// <returns>ピボット変換後のDataTable</returns>
        public static DataTable ConvertPivotDataTable(
            DataTable source,
            string[] rowFields,
            string columnField,
            string dataField,
            Func<IEnumerable<object>, object> aggregate = null)
        {
            if (aggregate == null)
            {
                // デフォルトはSum
                aggregate = values =>
                {
                    double sum = 0;
                    foreach (var v in values)
                    {
                        if (v != DBNull.Value && double.TryParse(v.ToString(), out double d))
                            sum += d;
                    }
                    return sum;
                };
            }

            DataTable pivotTable = new DataTable();

            // 行フィールド列を追加
            foreach (var field in rowFields)
                pivotTable.Columns.Add(field, source.Columns[field].DataType);

            // 列見出しのユニーク値取得（降順ソート）
            var columnValues = source.AsEnumerable()
                .Select(r => r[columnField]?.ToString())
                .Where(v => !string.IsNullOrEmpty(v))
                .Distinct()
                .OrderByDescending(v =>
                {
                    // 数値として解釈できる場合は数値降順
                    if (long.TryParse(v, out long num))
                        return num;
                    // 日付として解釈できる場合は日付降順
                    if (DateTime.TryParse(v, out DateTime dt))
                        return dt.Ticks;
                    // それ以外は文字列降順
                    return long.MinValue;
                })
                .ToList();

            // 列見出し列を追加
            foreach (var colValue in columnValues)
            {
                string newColName = TrimLeadingTwo(colValue);
                pivotTable.Columns.Add(newColName, typeof(object));
            }

            // グループ化
            var groups = source.AsEnumerable()
                .GroupBy(r => string.Join("|", rowFields.Select(f => r[f]?.ToString())));

            foreach (var group in groups)
            {
                var newRow = pivotTable.NewRow();

                var firstRow = group.First();
                foreach (var field in rowFields)
                    newRow[field] = firstRow[field];

                foreach (var colValue in columnValues)
                {
                    var values = group
                        .Where(r => r[columnField]?.ToString() == colValue)
                        .Select(r => r[dataField]);

                    // 同じ変換で列名を参照する
                    string newColName = TrimLeadingTwo(colValue);
                    newRow[newColName] = values.Any() ? aggregate(values) : DBNull.Value;
                }

                pivotTable.Rows.Add(newRow);
            }

            return pivotTable;
        }

        // 左2桁を削除するヘルパー
        private static string TrimLeadingTwo(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (s.Length > 2) return s.Substring(2);
            return s;
        }

        // ====== ここからスコア化ロジック（CommonFunctions 内に完結）======

        // 正規化上限（調整用）
        private const double GAP_CV_MAX = 1.2;
        private const double MONTH_CV_MAX = 1.5;

        // “最近”の区間（調整OK）
        private const int RECENT_6W = 45; // 6週間程度
        private const int RECENT_3M = 90; // 3ヶ月

        private enum RouteMajor { Unknown, Oral, Injection, ExternalOrDental }

        private sealed class RouteWeight
        {
            public double ChronicW;
            public double AcuteW;
            public RouteWeight(double c, double a) { ChronicW = c; AcuteW = a; }
        }

        // 経路別の重み
        private static readonly Dictionary<RouteMajor, RouteWeight> RouteWeights =
            new Dictionary<RouteMajor, RouteWeight>
            {
                { RouteMajor.Oral,             new RouteWeight(1.00, 1.00) },
                { RouteMajor.ExternalOrDental, new RouteWeight(0.95, 0.95) }, // 貼付/外用など
                { RouteMajor.Injection,        new RouteWeight(0.60, 1.10) }, // 注射は急性寄りを強調
                { RouteMajor.Unknown,          new RouteWeight(1.00, 1.00) },
            };

        private sealed class DrugHistoryRow
        {
            public DateTime DiDate;
            public string DrugC;
            public string DrugN;
            public int Times;
            public string Usage;
        }

        // ラベル＆注記生成
        private static void MakeLabelAndNote(double chronic, double acute, int daysSinceLast, double coverage,
                                             out string label, out string note)
        {
            if (daysSinceLast <= RECENT_6W && chronic >= 0.55)
            {
                label = "継続中（慢性）";
                note = string.Format("直近{0}日以内・月カバレッジ{1:P0}", daysSinceLast, coverage);
                return;
            }
            if (chronic >= 0.55 && daysSinceLast > RECENT_3M)
            {
                label = "継続傾向だが3ヶ月空白";
                note = string.Format("最後の投薬から{0}日・月カバレッジ{1:P0}", daysSinceLast, coverage);
                return;
            }
            if (acute >= 0.60 && daysSinceLast <= RECENT_3M)
            {
                label = "急性（最近）";
                note = string.Format("直近{0}日以内に短期投薬傾向", daysSinceLast);
                return;
            }
            if (acute >= 0.60 && daysSinceLast > RECENT_3M)
            {
                label = "急性（過去）";
                note = string.Format("最後の投薬から{0}日", daysSinceLast);
                return;
            }
            if (chronic >= 0.45 && daysSinceLast <= RECENT_3M)
            {
                label = "準継続（要確認）";
                note = string.Format("直近{0}日以内・月カバレッジ{1:P0}", daysSinceLast, coverage);
                return;
            }
            label = "散発";
            note = string.Format("最後の投薬から{0}日", daysSinceLast);
        }

        /// <summary>
        /// 入力：患者ID、対象期間（月）、自院除外PrIsOrg値(例:1を除外)。
        /// 出力：薬剤ごとの Chronic/Acute スコア（0-1）＋ラベル等。
        /// 依存：GetDbConnection(), ConvertSqlForOleDb(), AddDbParameter(), ReceptToMedisCodeMap
        /// </summary>
        public static async Task<List<MedRankRow>> GetMedRanksAsync(long ptId, int months, int? excludePrIsOrgValue)
        {
            var refDate = DateTime.Today.Date;
            var tmpDate = refDate.AddMonths(-months);
            var startDate = new DateTime(tmpDate.Year, tmpDate.Month, 1);
            string startDateStr = startDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            // 1) drug_history 抽出
            var rows = new List<DrugHistoryRow>();
            using (IDbConnection conn = GetDbConnection())
            {
                if (conn is DbConnection dbConn) await dbConn.OpenAsync();
                else conn.Open();

                using (IDbCommand cmd = conn.CreateCommand())
                {
                    string sql = @"
                        SELECT didate, drugc, drugn, prisorg, times, usagen
                        FROM drug_history
                        WHERE ptidmain = @PtID
                          AND didate >= @StartDate
                          AND (revised = FALSE OR revised IS NULL)
                    ";
                    if (excludePrIsOrgValue.HasValue)
                        sql += "  AND prisorg <> @ExPrIsOrg \n";

                    sql += "ORDER BY drugc, drugn, didate;";
                    cmd.CommandText = ConvertSqlForOleDb(sql);

                    AddDbParameter(cmd, "@PtID", ptId);
                    AddDbParameter(cmd, "@StartDate", startDateStr);
                    if (excludePrIsOrgValue.HasValue)
                        AddDbParameter(cmd, "@ExPrIsOrg", excludePrIsOrgValue.Value);

                    if (cmd is DbCommand dbc)
                    {
                        using (DbDataReader r = await dbc.ExecuteReaderAsync())
                        {
                            while (await r.ReadAsync())
                            {
                                DateTime di = DateTime.ParseExact(r["didate"].ToString(), "yyyyMMdd", CultureInfo.InvariantCulture);
                                rows.Add(new DrugHistoryRow
                                {
                                    DiDate = di,
                                    DrugC = (r["drugc"] == DBNull.Value ? "" : r["drugc"].ToString().Trim()),
                                    DrugN = (r["drugn"] == DBNull.Value ? "" : r["drugn"].ToString().Trim()),
                                    Times = int.TryParse(r["times"].ToString(), out int days) ? days : 0,
                                    Usage = r["usagen"].ToString()
                                });
                            }
                        }
                    }
                    else
                    {
                        using (IDataReader r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                DateTime di = DateTime.ParseExact(r["didate"].ToString(), "yyyyMMdd", CultureInfo.InvariantCulture);
                                rows.Add(new DrugHistoryRow
                                {
                                    DiDate = di,
                                    DrugC = (r["drugc"] == DBNull.Value ? "" : r["drugc"].ToString().Trim()),
                                    DrugN = (r["drugn"] == DBNull.Value ? "" : r["drugn"].ToString().Trim()),
                                    Times = int.TryParse(r["times"].ToString(), out int days) ? days : 0,
                                    Usage = r["usagen"].ToString()
                                });
                            }
                        }
                    }
                }
            }

            // 2) グループ化（コード空欄は名称で補助）
            var groups = rows.GroupBy(x => string.IsNullOrEmpty(x.DrugC) ? ("#NOCODE:" + x.DrugN) : x.DrugC);
            var results = new List<MedRankRow>();

            foreach (var g in groups)
            {
                var entries = g.Where(x => x.DiDate <= refDate).OrderBy(x => x.DiDate).ToList();
                if (entries.Count == 0) continue;

                string drugc = entries[entries.Count - 1].DrugC ?? "";
                string drugn = string.IsNullOrWhiteSpace(entries[entries.Count - 1].DrugN) ? "(名称未設定)" : entries[entries.Count - 1].DrugN;

                // 投与日（重複除去）
                var dates = entries.Select(e => e.DiDate.Date).Distinct().OrderBy(d => d).ToList();
                int fills = dates.Count;
                int daysSinceLast = (int)(refDate - dates[dates.Count - 1]).TotalDays;

                // 規則性メトリクス
                double? gapCv = ComputeGapCv(dates);                     // 調剤間隔CV
                double? monthCv = ComputeMonthCv(dates);                   // 月別ヒストグラムCV
                double coverage = ComputeCoverageMonths(dates, startDate, refDate); // 期間内に「投薬のあった月」の比率

                // 3) 剤型（経路大区分）
                RouteMajor route = RouteMajor.Unknown;
                if (!string.IsNullOrEmpty(drugc) &&
                    ReceptToMedisCodeMap != null &&
                    ReceptToMedisCodeMap.TryGetValue(drugc, out string medis))
                {
                    route = ParseRouteFromMedisCode(medis);
                }

                // 4) スコア算出＋剤型重み
                ComputeScores(daysSinceLast, fills, gapCv, monthCv, coverage, out double chronic, out double acute);

                if (!RouteWeights.TryGetValue(route, out var weight))
                    weight = RouteWeights[RouteMajor.Unknown];

                chronic = Clamp01(chronic * weight.ChronicW);
                acute = Clamp01(acute * weight.AcuteW);

                // 長い処方間隔・外用薬でも、反復実績を経路によらず評価する。
                bool asNeeded = entries.Where(e => e.DiDate == dates.Last())
                    .Any(e => Regex.IsMatch(e.Usage ?? "", "頓[用服]|必要時|疼痛時|発熱時|発作時|不眠時|便秘時|隔日|週[に0-9０-９]"));
                var courses = route == RouteMajor.Oral
                    ? entries.Select(e => new MedicationCourse { Date = e.DiDate, Days = e.Times })
                    : Enumerable.Empty<MedicationCourse>();
                var continuity = MedicationContinuity.Evaluate(dates, refDate, courses, asNeeded);
                chronic = Math.Max(chronic, continuity.ChronicFloor);
                if (continuity.ChronicFloor > 0) acute = Math.Min(acute, 0.40);

                // 表示用
                string latestStr = dates[dates.Count - 1].ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                MakeLabelAndNote(chronic, acute, daysSinceLast, coverage, out string label, out string note);

                if (continuity.Label != null)
                {
                    label = continuity.Label;
                    note = continuity.Note;
                }
                else if (fills == 1)
                {
                    label = "単回記録（治療期間不明）";
                    note = "処方履歴が1回のため慢性・短期は判定困難。投与日数・用法を確認。";
                }

                results.Add(new MedRankRow
                {
                    DrugC = drugc,
                    DrugN = drugn,
                    PtID = (int)ptId,
                    ChronicScore = Math.Round(chronic, 4),
                    AcuteScore = Math.Round(acute, 4),
                    LatestDate = latestStr,
                    DaysSinceLast = daysSinceLast,
                    PrescriptionCount = fills,
                    TypicalIntervalDays = continuity.IntervalDays,
                    EstimatedEndDate = continuity.EstimatedEnd?.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                    RankLabel = label,
                    Note = note
                });
            }

            return results
                .OrderByDescending(x => x.ChronicScore)
                .ThenByDescending(x => x.AcuteScore)
                .ThenBy(x => x.DrugC) // 安定化
                .ToList();
        }

        // ---- 内部ヘルパ ----

        private static RouteMajor ParseRouteFromMedisCode(string medisCodeRaw)
        {
            if (string.IsNullOrWhiteSpace(medisCodeRaw)) return RouteMajor.Unknown;

            // 英数字のみ抽出
            var list = new List<char>(medisCodeRaw.Length);
            foreach (var ch in medisCodeRaw.Trim())
                if (char.IsLetterOrDigit(ch)) list.Add(ch);
            var s = new string(list.ToArray());

            if (s.Length < 5) return RouteMajor.Unknown;
            char c = s[4];

            if (c == '0' || c == '1' || c == '2' || c == '3') return RouteMajor.Oral;
            if (c == '4' || c == '5' || c == '6') return RouteMajor.Injection;
            if (c == '7' || c == '8' || c == '9') return RouteMajor.ExternalOrDental;

            return RouteMajor.Unknown;
        }

        private static void ComputeScores(int daysSinceLast, int fills, double? gapCv, double? monthCv, double coverage,
                                          out double chronic, out double acute)
        {
            // 規則性（低いほど良い）→ “良さ”に変換
            double regGap = 1.0 - Math.Min(1.0, (gapCv.HasValue ? (gapCv.Value / GAP_CV_MAX) : 1.0));
            double regMon = 1.0 - Math.Min(1.0, (monthCv.HasValue ? (monthCv.Value / MONTH_CV_MAX) : 1.0));
            double regularity = 0.65 * regGap + 0.35 * regMon;

            // 直近性（近いほど高い）
            double recency = 1.0 / (1.0 + (double)Math.Max(0, daysSinceLast) / 30.0); // 30日で≈0.5

            // フィル回数（多い=慢性寄り）
            double fillsScore = Math.Min(1.0, (double)fills / 3.0);

            // 慢性：規則性＋カバレッジ＋直近
            chronic = 0.5 * regularity + 0.35 * coverage + 0.15 * recency;

            // 急性：直近＋不規則＋低カバレッジ
            acute = 0.60 * recency + 0.25 * (1.0 - regularity) + 0.15 * (1.0 - coverage);

            // フィルが多いと急性はやや抑制
            if (fillsScore >= 0.67) acute *= 0.85;
        }

        private static double? ComputeGapCv(List<DateTime> dates)
        {
            if (dates == null || dates.Count < 3) return null;
            var gaps = new List<int>();
            for (int i = 1; i < dates.Count; i++)
                gaps.Add((int)(dates[i] - dates[i - 1]).TotalDays);

            double mu = gaps.Average();
            if (mu <= 0) return null;

            double sum = 0.0;
            for (int i = 0; i < gaps.Count; i++)
            {
                double d = gaps[i] - mu;
                sum += d * d;
            }
            double sd = Math.Sqrt(sum / gaps.Count);
            return sd / mu;
        }

        private static double? ComputeMonthCv(List<DateTime> dates)
        {
            if (dates == null || dates.Count == 0) return null;

            var countsByMonth = dates
                .GroupBy(d => new DateTime(d.Year, d.Month, 1))
                .Select(g => g.Count())
                .ToList();

            if (countsByMonth.Count <= 1) return null;

            double mu = countsByMonth.Average();
            if (mu <= 0) return null;

            double sum = 0.0;
            for (int i = 0; i < countsByMonth.Count; i++)
            {
                double d = countsByMonth[i] - mu;
                sum += d * d;
            }
            double sd = Math.Sqrt(sum / countsByMonth.Count);
            return sd / mu;
        }

        private static double ComputeCoverageMonths(List<DateTime> dates, DateTime start, DateTime end)
        {
            if (dates == null || dates.Count == 0) return 0.0;

            var monthsWithFill = dates
                .Select(d => new DateTime(d.Year, d.Month, 1))
                .Distinct()
                .Count();

            int totalMonths = ((end.Year - start.Year) * 12 + (end.Month - start.Month)) + 1;
            if (totalMonths <= 0) totalMonths = 1;

            double ratio = (double)monthsWithFill / (double)totalMonths;
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > 1.0) ratio = 1.0;
            return ratio;
        }

        private static double Clamp01(double v)
            => v < 0 ? 0 : (v > 1 ? 1 : v);

        // yj_code から成分キーを作る（英数字のみ、先頭N桁）
        public static string GetIngredientKey(string yj)
        {
            if (string.IsNullOrWhiteSpace(yj)) return "";
            var s = new string(yj.Where(char.IsLetterOrDigit).ToArray());
            if (s.Length == 0) return "";
            int n = Math.Min(YJ_ING_PREFIX_LEN, s.Length);
            return s.Substring(0, n);
        }

        //重複畳み込み関数（成分×agent×区分で1行に集約）
        public static DataTable CollapseDuplicatesByIngredientAgentCategory(DataTable src)
        {
            if (src == null) return null;

            // 必要列の存在チェック
            var ingCol = src.Columns.Contains("_ingKey") ? "_ingKey"
                      : src.Columns.Contains("yj_code") ? "yj_code" : null;
            if (ingCol == null || !src.Columns.Contains("相互作用薬") || !src.Columns.Contains("内容"))
                return src; // 足りなければ何もしない

            var dst = src.Clone(); // スキーマはそのまま

            var groups = src.AsEnumerable().GroupBy(r => new
            {
                IngKey = r[ingCol] == DBNull.Value ? "" : r[ingCol].ToString(),
                Agent = r["相互作用薬"] == DBNull.Value ? "" : r["相互作用薬"].ToString()
            });

            foreach (var g in groups)
            {
                // 代表行：内容が最長 → 同長なら _type に「禁忌」を含む方を優先
                var rep = g.OrderByDescending(r =>
                {
                    var s = r["内容"] == DBNull.Value ? "" : r["内容"].ToString();
                    return s.Length;
                })
                           .ThenBy(r =>
                           {
                               if (!src.Columns.Contains("_type")) return 1; // 無いなら後順位
                               var t = r["_type"] == DBNull.Value ? "" : r["_type"].ToString();
                               return t.Contains("禁忌") ? 0 : 1; // 禁忌を優先
                           })
                           .First();

                var nr = dst.NewRow();
                // 代表行の全列コピー
                foreach (DataColumn c in src.Columns)
                    nr[c.ColumnName] = rep[c.ColumnName];

                // キー列はグループキーで上書き（代表行側が空や表記ブレでも安定化）
                nr[ingCol] = g.Key.IngKey;
                nr["相互作用薬"] = g.Key.Agent;

                // _prio がある場合はグループ内の最小を採用（任意）
                if (dst.Columns.Contains("_prio"))
                    nr["_prio"] = g.Min(r => r.Field<int?>("_prio") ?? int.MaxValue);

                dst.Rows.Add(nr);
            }

            return dst;
        }


        /// <summary>
        /// LLM向けプロンプトを生成。
        /// attachKnowledge=false: sgmlを使わず、薬名＋スコアの簡易JSONのみ
        /// attachKnowledge=true : sgml_rawdataの薬効・効能も付与
        /// 依存：GetMedRanksAsync（既存）
        /// </summary>
        public static async Task<string> MakeLLMPrompt(long ptId, DataTable dtTemplate)
        {
            if (dtTemplate == null || dtTemplate.Rows.Count == 0)
                throw new ArgumentException("テンプレートがありません（dtTemplate が空）");

            var row = dtTemplate.Rows[0];

            // 1) テンプレ本文（ペイロード手前）
            string promptHeader = row.Table.Columns.Contains("prompt") && row["prompt"] != DBNull.Value
                ? row["prompt"].ToString()
                : "以下のJSONを基に要約してください。";

            // 2) options_json を読む（フラット）
            var ser = new JavaScriptSerializer();
            var optsJson = row.Table.Columns.Contains("options_json") && row["options_json"] != DBNull.Value
                ? row["options_json"].ToString()
                : "{}";

            var opts = SafeDeserializeDict(optsJson);

            // オプション値
            int months = GetOpt(opts, "months", 6);
            bool excludeMyOrg = GetOpt(opts, "excludeMyOrg", false);
            double chronicThreshold = GetOpt(opts, "chronicThreshold", 0.6);
            double acuteThreshold = GetOpt(opts, "acuteThreshold", 0.6);

            int maxMeds = GetOpt(opts, "maxMeds", 15);
            bool includeThera = GetOpt(opts, "includeThera", true);
            bool includeIndi = GetOpt(opts, "includeIndications", true);
            int maxIndi = GetOpt(opts, "maxIndications", 6);
            int indiMaxChars = GetOpt(opts, "indicationMaxChars", 60);
            bool includeDrugC = GetOpt(opts, "includeDrugC", false);

            // 3) ランク取得
            int? exVal = excludeMyOrg ? 1 : (int?)null;
            var ranks = await GetMedRanksAsync(ptId, months, exVal);

            // 4) 抽出（閾値 + 上位）
            const int topChronic = 8;
            const int topAcute = 8;

            var chronicTop = ranks.OrderByDescending(x => x.ChronicScore).ThenByDescending(x => x.AcuteScore).Take(topChronic);
            var acuteTop = ranks.OrderByDescending(x => x.AcuteScore).ThenByDescending(x => x.ChronicScore).Take(topAcute);
            var chronicThr = ranks.Where(x => x.ChronicScore >= chronicThreshold);
            var acuteThr = ranks.Where(x => x.AcuteScore >= acuteThreshold);

            var selected = chronicTop.Concat(acuteTop).Concat(chronicThr).Concat(acuteThr)
                                     .GroupBy(x => string.IsNullOrWhiteSpace(x.DrugC) ? "#NOCODE:" + x.DrugN : x.DrugC)
                                     .Select(g => g.First())
                                     .OrderByDescending(x => x.ChronicScore)
                                     .ThenByDescending(x => x.AcuteScore)
                                     .Take(maxMeds) // ← ここで件数制限
                                     .ToList();

            // 5) まずは常にリンクから薬効/効能を取る（シンプル化）
            var drugcList = selected.Select(s => s.DrugC ?? "")
                                    .Where(s => !string.IsNullOrWhiteSpace(s))
                                    .Distinct()
                                    .ToList();
            // 取得自体は常に行い、出力時に含める/含めないを切替
            var infoMap = await FetchTheraAndIndicationsByDrugCAsync(drugcList, maxIndicationsPerDrug: Math.Max(1, maxIndi));

            // 6) ペイロードを Dictionary で動的構築（条件でキーを入れたり外したりできる）
            var meds = new List<Dictionary<string, object>>();
            foreach (var s in selected)
            {
                var med = new Dictionary<string, object>
                {
                    ["drugn"] = s.DrugN ?? "",
                    ["drugn_summary"] = DrugSummaryName.Format(s.DrugN),
                    ["latest"] = s.LatestDate,
                    ["chronic"] = s.ChronicScore,
                    ["acute"] = s.AcuteScore,
                    ["days_since_last"] = s.DaysSinceLast,
                    ["rank_label"] = s.RankLabel,
                    ["prescription_count"] = s.PrescriptionCount,
                    ["typical_interval_days"] = s.TypicalIntervalDays,
                    ["continuity_note"] = s.Note,
                    ["estimated_end"] = s.EstimatedEndDate
                };

                if (includeDrugC && !string.IsNullOrWhiteSpace(s.DrugC))
                    med["drugc"] = s.DrugC;

                if (infoMap.TryGetValue(s.DrugC ?? "", out var info) && info != null)
                {
                    if (includeThera && !string.IsNullOrWhiteSpace(info.TherapeuticClassJa))
                        med["therapeutic_class"] = info.TherapeuticClassJa;

                    if (includeIndi && info.Indications != null && info.Indications.Count > 0)
                    {
                        // 文字数丸め＆件数制限（最大 maxIndi・1項目 indiMaxChars まで）
                        var trimmed = info.Indications
                                          .Where(x => !string.IsNullOrWhiteSpace(x))
                                          .Select(x => TrimTo(x.Trim(), indiMaxChars))
                                          .Distinct()
                                          .Take(maxIndi)
                                          .ToList();
                        if (trimmed.Count > 0)
                            med["indications"] = trimmed;
                    }
                }

                meds.Add(med);
            }

            var payload = new Dictionary<string, object>
            {
                ["patient_id"] = ptId,
                ["months"] = months,
                ["medications"] = meds
            };

            string payloadJson = ser.Serialize(payload);

            // 7) 出力：テンプレ本文 + JSON ペイロード
            var prompt =
        $@"{promptHeader}
【薬歴の解釈に関する補足（上記に日数だけによる判定指示があれば本補足を優先）】
chronic/acuteは履歴に基づく参考スコアで、実際の使用確率ではありません。
60～90日間隔の処方や吸入・外用薬を、処方のない月や最終処方から60日経過したことだけで中断としないでください。
直近30日以内という理由だけで臨時処方としないでください。単回記録で日数も不明な場合は慢性・短期とも不明です。
estimated_endは通常内服の日数から推定した終了日で、実際の服薬は未確認です。typical_interval_daysは過去の処方間隔であり、投与日数や残薬の保証ではありません。
rank_labelとcontinuity_noteを参照し、服薬中・中断の断定を避け、推定と確認済み情報を区別してください。
【薬剤名の出力（上記に薬剤名の加工指示があれば本補足を優先）】
サマリーに出す薬剤名はdrugn_summaryをそのまま使用してください。これはdrugnから規格・剤形・メーカー表記を除いた表示用名称です。一般名への置換や追加の省略は不要です。薬剤の判断には元のdrugnを参照してください。
--- JSON PAYLOAD START ---
{payloadJson}
--- JSON PAYLOAD END ---";

            return NormalizeJaWhitespace(prompt);
        }

        // ========= ヘルパ =========

        public static bool IsThinkingDisabled(DataRow template)
        {
            if (template == null || !template.Table.Columns.Contains("options_json") ||
                template["options_json"] == DBNull.Value) return false;

            return GetOpt(SafeDeserializeDict(template["options_json"].ToString()), "disableThinking", false);
        }

        private static Dictionary<string, object> SafeDeserializeDict(string json)
        {
            var ser = new JavaScriptSerializer();
            try
            {
                return ser.Deserialize<Dictionary<string, object>>(json) ?? new Dictionary<string, object>();
            }
            catch { return new Dictionary<string, object>(); }
        }

        private static T GetOpt<T>(Dictionary<string, object> dict, string key, T def)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return def;
            try
            {
                object v = dict[key];
                if (v is T t) return t;
                var ty = typeof(T);
                if (ty == typeof(int)) return (T)(object)Convert.ToInt32(v);
                if (ty == typeof(double)) return (T)(object)Convert.ToDouble(v);
                if (ty == typeof(bool)) return (T)(object)Convert.ToBoolean(v);
                if (ty == typeof(string)) return (T)(object)Convert.ToString(v);
                return (T)Convert.ChangeType(v, ty);
            }
            catch { return def; }
        }

        private static string TrimTo(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (maxChars <= 0) return "";
            return s.Length <= maxChars ? s : s.Substring(0, maxChars) + "…";
        }

        // --- 内部ヘルパ: sgml_rawdata 付帯情報 ---
        public class LiteInfo
        {
            // 基本情報
            public string TherapeuticClassJa { get; set; }
            public List<string> Indications { get; set; }

            // 将来拡張: 相互作用関連
            public List<string> Contraindications { get; set; }    // 禁忌
            public List<string> Precautions { get; set; }          // 注意
            public List<string> Interactions { get; set; }         // その他の相互作用

            // 将来拡張: 副作用なども入れる余地
            public List<string> AdverseEvents { get; set; }

            public LiteInfo()
            {
                Indications = new List<string>();
                Contraindications = new List<string>();
                Precautions = new List<string>();
                Interactions = new List<string>();
                AdverseEvents = new List<string>();
            }
        }


        /// <summary>
        /// drugc のリストをもとに sgml_rawdata から薬効分類と効能を取得して返す
        /// key = drugc, value = LiteInfo(薬効分類 + 効能リスト)
        /// </summary>
        public static async Task<Dictionary<string, LiteInfo>> FetchTheraAndIndicationsByDrugCAsync(
        List<string> drugcList, int maxIndicationsPerDrug = 12)
        {
            var result = new Dictionary<string, LiteInfo>();
            if (drugcList == null || drugcList.Count == 0) return result;

            using (var conn = (NpgsqlConnection)GetDbConnection())
            {
                await conn.OpenAsync();

                string sql = @"
                    WITH input AS (
                      SELECT unnest(@drugcs::text[]) AS drugc
                    ),
                    map AS (
                      SELECT i.drugc, dcm.yj_code, left(dcm.yj_code, 7) AS yj7
                      FROM input i
                      LEFT JOIN drug_code_map dcm ON dcm.drugc = i.drugc
                    ),
                    candidates AS (
                      SELECT
                        m.drugc,
                        sr.yj_code AS sr_yj_code,
                        m.yj_code  AS map_yj_code,
                        sr.therapeutic_class_ja,
                        sr.indications_json,
                        sr.start_marketing,
                        sr.updated_at
                      FROM map m
                      JOIN sgml_rawdata sr
                        ON left(sr.yj_code,7) = m.yj7
                    ),
                    ranked AS (
                      SELECT *,
                        ROW_NUMBER() OVER (
                          PARTITION BY drugc
                          ORDER BY
                            (start_marketing IS NULL), start_marketing ASC,
                            (CASE WHEN sr_yj_code = map_yj_code THEN 0 ELSE 1 END),
                            updated_at DESC
                        ) AS rn
                      FROM candidates
                    )
                    SELECT drugc, therapeutic_class_ja, indications_json
                    FROM ranked
                    WHERE rn = 1;
                    ";

                using (var cmd = new NpgsqlCommand(sql, conn))
                {
                    cmd.Parameters.Add(new NpgsqlParameter<string[]>("drugcs", NpgsqlDbType.Array | NpgsqlDbType.Text)
                    {
                        TypedValue = drugcList.Distinct().ToArray()
                    });

                    using (var reader = await cmd.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            string drugc = reader.GetString(reader.GetOrdinal("drugc"));

                            var info = new LiteInfo
                            {
                                TherapeuticClassJa = reader.IsDBNull(reader.GetOrdinal("therapeutic_class_ja"))
                                    ? string.Empty
                                    : reader.GetString(reader.GetOrdinal("therapeutic_class_ja")).Trim(),
                                Indications = new List<string>()
                            };

                            string rawJson = reader.IsDBNull(reader.GetOrdinal("indications_json"))
                                ? "[]"
                                : reader.GetString(reader.GetOrdinal("indications_json"));

                            info.Indications = ParseJsonStringArray(rawJson, maxIndicationsPerDrug);
                            result[drugc] = info;
                        }
                    }
                }
            }

            return result;
        }

        private static string NormalizeJaWhitespace(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;
            // 全角スペース→半角、連続空白/改行/タブを1個に、前後trim
            s = s.Replace('\u3000', ' ');
            s = Regex.Replace(s, @"\s+", " ");
            return s.Trim();
        }

        private static List<string> ParseJsonStringArray(string rawJson, int max = 10)
        {
            var list = new List<string>();
            try
            {
                var ser = new JavaScriptSerializer();
                var root = ser.DeserializeObject(rawJson);

                var stack = new Stack<object>();
                stack.Push(root);

                while (stack.Count > 0)
                {
                    var cur = stack.Pop();
                    if (cur is Dictionary<string, object> dict)
                    {
                        // よく使われるキー
                        foreach (var k in new[] { "text", "title", "label", "value" })
                        {
                            if (dict.ContainsKey(k) && dict[k] is string s && !string.IsNullOrWhiteSpace(s))
                                list.Add(Normalize(s));
                        }
                        if (dict.ContainsKey("children") && dict["children"] is object[] arr)
                            foreach (var c in arr) stack.Push(c);
                    }
                    else if (cur is object[] arr)
                    {
                        foreach (var c in arr) stack.Push(c);
                    }
                    else if (cur is string s2)
                    {
                        if (!string.IsNullOrWhiteSpace(s2)) list.Add(Normalize(s2));
                    }
                }
            }
            catch
            {
                // JSONでなければテキスト分割
                list.AddRange(Regex.Split(rawJson ?? "", @"[、。\n\r;；]+")
                                   .Select(Normalize)
                                   .Where(x => x.Length > 0));
            }

            return list.Distinct().Take(max).ToList();
        }
        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var noHtml = Regex.Replace(s, "<.*?>", "");
            var half = noHtml.Replace('\u3000', ' ');
            return Regex.Replace(half, @"\s{2,}", " ").Trim();
        }

        // ---- 5) LLM呼び出し（OpenAI互換 Chat Completions API）----
        // serverUrl: 例 "http://localhost:11434/v1/chat/completions"
        public static async Task<string> CallLlmAsync(
            string serverUrl,
            string modelName,
            string prompt,
            int timeoutMs = 120000,
            CancellationToken ct = default(CancellationToken),
            Action<string> onStatus = null,
            bool disableThinking = false)
        {
            if (string.IsNullOrWhiteSpace(serverUrl))
                throw new ArgumentException("serverUrl が空です。例: http://localhost:11434/v1/chat/completions");

            if (!serverUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            {
                serverUrl = serverUrl.TrimEnd('/');
                if (!serverUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                    serverUrl += "/v1";
                serverUrl += "/chat/completions";
            }

            onStatus?.Invoke($"[CallLlmAsync] URL={serverUrl}");

            var payload = new Dictionary<string, object>
            {
                { "model",  modelName ?? "" },
                { "messages", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "role", "user" },
                            { "content", prompt ?? "" }
                        }
                    }
                },
                { "stream", false }
            };
            // Ollama の OpenAI 互換APIでは thinking/think ではなく reasoning_effort を使う。
            if (disableThinking) payload["reasoning_effort"] = "none";
            var json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(payload);
            onStatus?.Invoke($"[CallLlmAsync] model={modelName}, requestChars={json.Length}, timeoutMs={timeoutMs}, reasoning_effort={(disableThinking ? "none" : "default")}");
            var elapsed = Stopwatch.StartNew();

            try
            {
                using (var http = CreateLlmHttpClient(timeoutMs))
                using (var req = new StringContent(json, Encoding.UTF8, "application/json"))
                using (var resp = await http.PostAsync(serverUrl, req, ct).ConfigureAwait(false))
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string responseInfo = $"HTTP={(int)resp.StatusCode}, elapsedMs={elapsed.ElapsedMilliseconds}, " +
                        $"contentType={resp.Content.Headers.ContentType}, {DescribeLlmResponse(body)}";
                    onStatus?.Invoke("[CallLlmAsync] response " + responseInfo);

                    // 非200系は詳細を投げる（本文は長いので先頭だけ）
                    if (!resp.IsSuccessStatusCode)
                    {
                        var head = body == null ? "" : (body.Length > 500 ? body.Substring(0, 500) + "..." : body);
                        var msg =
                            $"LLM HTTP {(int)resp.StatusCode} {resp.StatusCode} (POST {serverUrl})\n" +
                            $"Request-Model: {modelName}\n" +
                            $"Request-Len: {json.Length}\n" +
                            $"Response-Head: {head}";
                        onStatus?.Invoke("[CallLlmAsync] ERROR " + msg.Replace("\n", " | "));
                        var retry = resp.Headers.RetryAfter;
                        TimeSpan? retryAfter = retry?.Delta;
                        if (!retryAfter.HasValue && retry?.Date != null)
                            retryAfter = retry.Date.Value - DateTimeOffset.UtcNow;
                        throw new LlmHttpException(msg, (int)resp.StatusCode, retryAfter);
                    }

                    try
                    {
                        string res = ExtractChatCompletionText(body);
                        if (string.IsNullOrWhiteSpace(res))
                            throw new InvalidOperationException("JSONは受信しましたが、回答本文 choices[0].message.content が空でした。思考のみの応答や生成上限を確認してください。");
                        onStatus?.Invoke($"[CallLlmAsync] OK response {res.Length} chars");
                        return res.Trim();
                    }
                    catch (Exception jx)
                    {
                        var msg = $"LLM応答エラー: {jx.Message} [{responseInfo}]";
                        onStatus?.Invoke("[CallLlmAsync] ERROR " + msg);
                        throw new InvalidOperationException(msg, jx);
                    }
                }
            }
            catch (TaskCanceledException tex)
            {
                ct.ThrowIfCancellationRequested();
                var msg = $"LLM タイムアウト（設定={timeoutMs}ms, 経過={elapsed.ElapsedMilliseconds}ms, model={modelName}）: {tex.Message}";
                onStatus?.Invoke("[CallLlmAsync] " + msg);
                throw new TimeoutException(msg, tex);
            }
            catch (HttpRequestException hex)
            {
                // ネットワーク/HTTPレイヤーの例外
                onStatus?.Invoke("[CallLlmAsync] HttpRequestException: " + hex.Message);
                throw;
            }
            catch (Exception ex)
            {
                // それ以外
                onStatus?.Invoke("[CallLlmAsync] Exception: " + ex.Message);
                throw;
            }
        }

        public static string BuildLlmBaseUrl(string server, int port, bool useHttps = false)
        {
            string value = (server ?? string.Empty).Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("LLMアドレスが空です。");

            if (!value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                string scheme = useHttps ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
                value = $"{scheme}://{value}:{port}";
            }

            if (value.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                value = value.Substring(0, value.Length - "/chat/completions".Length);

            if (!value.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
                value += "/v1";

            return value;
        }

        private static HttpClient CreateLlmHttpClient(int timeoutMs)
        {
            var http = new HttpClient
            {
                Timeout = TimeSpan.FromMilliseconds(timeoutMs)
            };

            string apiKey = decodePassword(Properties.Settings.Default.LLMapikey);
            if (!string.IsNullOrWhiteSpace(apiKey))
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            return http;
        }

        // 回答や思考の実文を記録せず、空応答・形式不正・生成上限を区別する。
        private static string DescribeLlmResponse(string body)
        {
            var info = new Dictionary<string, object> { ["responseChars"] = body?.Length ?? 0 };
            var serializer = new JavaScriptSerializer();
            if (string.IsNullOrWhiteSpace(body))
            {
                info["jsonState"] = "empty_body";
                return serializer.Serialize(info);
            }
            try
            {
                var root = serializer.DeserializeObject(body) as Dictionary<string, object>;
                info["jsonState"] = root == null ? "not_object" : "object";
                if (root != null)
                {
                    info["hasError"] = root.ContainsKey("error");
                    info["nativeOllamaResponse"] = root.ContainsKey("message") && !root.ContainsKey("choices");
                    var choices = root.TryGetValue("choices", out var c) ? c as object[] : null;
                    info["choicesCount"] = choices == null ? (object)null : choices.Length;
                    var choice = choices != null && choices.Length > 0 ? choices[0] as Dictionary<string, object> : null;
                    if (choice != null)
                    {
                        info["finish_reason"] = choice.TryGetValue("finish_reason", out var finish) && finish is string reason
                            ? TrimTo(reason, 80) : null;
                        var message = choice.TryGetValue("message", out var m) ? m as Dictionary<string, object> : null;
                        info["hasMessage"] = message != null;
                        if (message != null)
                        {
                            var content = message.TryGetValue("content", out var value) ? value : null;
                            info["contentType"] = content == null ? "null_or_missing" : content.GetType().Name;
                            info["contentChars"] = content is string text ? text.Length : 0;
                            info["contentParts"] = content is object[] parts ? parts.Length : 0;
                            info["reasoningChars"] = message.TryGetValue("reasoning_content", out var reasoning) && reasoning is string thinking
                                ? thinking.Length : 0;
                            info["thinkingChars"] = message.TryGetValue("thinking", out var t) && t is string thought
                                ? thought.Length : 0;
                            info["hasToolCalls"] = message.ContainsKey("tool_calls");
                        }
                    }
                    if (root.TryGetValue("usage", out var u) && u is Dictionary<string, object> usage)
                    {
                        foreach (string key in new[] { "prompt_tokens", "completion_tokens", "total_tokens" })
                            if (usage.TryGetValue(key, out var count) && (count is int || count is long || count is decimal))
                                info[key] = count;
                    }
                }
            }
            catch
            {
                info["jsonState"] = "invalid_json";
            }
            return serializer.Serialize(info);
        }

        private static string ExtractChatCompletionText(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
                throw new InvalidOperationException("HTTP応答ボディが空で、JSONを受信できませんでした。");
            var serializer = new JavaScriptSerializer();
            var root = serializer.DeserializeObject(body) as Dictionary<string, object>;
            if (root == null || !root.TryGetValue("choices", out var choicesObject) ||
                !(choicesObject is object[] choices) || choices.Length == 0 ||
                !(choices[0] is Dictionary<string, object> choice) ||
                !choice.TryGetValue("message", out var messageObject) ||
                !(messageObject is Dictionary<string, object> message) ||
                !message.TryGetValue("content", out var contentObject))
            {
                throw new InvalidOperationException("choices[0].message.content がありません。");
            }

            if (contentObject == null) return "";
            if (contentObject is string text)
                return text;

            if (contentObject is object[] parts)
            {
                var builder = new StringBuilder();
                foreach (var partObject in parts)
                {
                    if (partObject is Dictionary<string, object> part &&
                        part.TryGetValue("text", out var textObject) && textObject is string partText)
                    {
                        builder.Append(partText);
                    }
                }

                return builder.ToString();
            }

            throw new InvalidOperationException("応答本文が文字列ではありません。");
        }


        // ── 1回分の問い合わせ（DB更新まで一括） ──
        public static async Task<long> RunLlmOnceAndPersistAsync(long ptId, string prompt, string tplName ,string modelName, int? timeoutMsOverride = null, bool autoRetry = false, CancellationToken ct = default, bool disableThinking = false)
        {
            // 設定からOpenAI互換APIのURLを組み立て
            var port = Properties.Settings.Default.LLMport;
            var tout = timeoutMsOverride ?? Properties.Settings.Default.LLMtimeout * 1000; // ms
            if (autoRetry) tout = Math.Max(tout, 300000); // サーバーの順番待ちを含め最低5分

            string baseUrl = BuildLlmBaseUrl(Properties.Settings.Default.LLMserver, port, Properties.Settings.Default.LLMuseHttps);
            string serverUrl = $"{baseUrl}/chat/completions";

            
            // 1) pending 挿入（長さ/トークンも記録）
            long rid = await InsertAiResultPendingAsync(ptId, prompt, serverUrl,tplName, modelName);

            try
            {
                // 2) 送信
                string res = await CallLlmQueuedAsync(
                                serverUrl, modelName, prompt,
                                timeoutMs: tout,
                                ct: ct,
                                onStatus: message => { _ = AddLogAsync($"[LLM rid={rid} mode={(autoRetry ? "auto" : "manual")}] {message}", fileOnly: true); },
                                autoRetry: autoRetry,
                                disableThinking: disableThinking
                                );

                // 3) 成功更新（長さ/トークンも記録）
                await UpdateAiResultSuccessAsync(rid, res);
            }
            catch (Exception ex)
            {
                await AddLogAsync($"[LLM rid={rid}] failed {ex.GetType().Name}: {ex.Message}", fileOnly: true);
                await UpdateAiResultErrorAsync(rid, ex.Message);
                throw; // UI側でトースト/MessageBoxしたければ投げ直す
            }

            return rid;
        }

        // ========== LLM キュー管理部 ==========
        private sealed class LlmJob
        {
            public long Id;
            public string ServerUrl;
            public string ModelName;
            public string Prompt;
            public int TimeoutMs;
            public CancellationToken Ct;
            public Action<string> OnStatus;
            public TaskCompletionSource<string> Tcs;
            public bool AutoRetry;
            public bool DisableThinking;
        }

        private static readonly ConcurrentQueue<LlmJob> _llmQueue = new ConcurrentQueue<LlmJob>();
        private static readonly SemaphoreSlim _llmSignal = new SemaphoreSlim(0, int.MaxValue);
        private static int _llmRunnerStarted = 0;
        private static long _llmIdSeq = 0;

        /// <summary>
        /// 現在のキュー待ち件数を返す
        /// </summary>
        public static int CurrentQueueCount => _llmQueue.Count;

        /// <summary>
        /// 直列キュー越しに LLM を呼び出します（FIFO・同時実行数1）。
        /// 戻り値・例外の投げ方は CallLlmAsync と同じ。
        /// </summary>
        public static Task<string> CallLlmQueuedAsync(
            string serverUrl,
            string modelName,
            string prompt,
            int timeoutMs = 120000,
            CancellationToken ct = default(CancellationToken),
            Action<string> onStatus = null,
            bool autoRetry = false,
            bool disableThinking = false)
        {
            // 事前キャンセルは即キャンセル返し
            if (ct.IsCancellationRequested)
                return Task.FromCanceled<string>(ct);

            var job = new LlmJob
            {
                Id = Interlocked.Increment(ref _llmIdSeq),
                ServerUrl = serverUrl,
                ModelName = modelName,
                Prompt = prompt,
                TimeoutMs = timeoutMs,
                Ct = ct,
                OnStatus = onStatus,
                AutoRetry = autoRetry,
                DisableThinking = disableThinking,
                Tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously)
            };

            _llmQueue.Enqueue(job);
            _llmSignal.Release();

            // ランナー起動（最初の一回だけ）
            if (Interlocked.CompareExchange(ref _llmRunnerStarted, 1, 0) == 0)
            {
                Task.Run(LlmProcessLoop);
            }

            return job.Tcs.Task;
        }

        /// <summary>
        /// キューのジョブを順次処理するループ
        /// </summary>
        private static async Task LlmProcessLoop()
        {
            while (true)
            {
                try
                {
                    await _llmSignal.WaitAsync().ConfigureAwait(false);

                    while (_llmQueue.TryDequeue(out var job))
                    {
                        if (job.Ct.IsCancellationRequested)
                        {
                            job.Tcs.TrySetCanceled(job.Ct);
                            continue;
                        }

                        Action<string> status = null;
                        if (job.OnStatus != null)
                        {
                            status = s =>
                            {
                                try { job.OnStatus($"[Queue#{job.Id}] {s}"); }
                                catch { /* UI 側で握りつぶす */ }
                            };
                        }

                        try
                        {
                            status?.Invoke("dequeued → processing...");
                            // 既存の CallLlmAsync を利用
                            Func<Task<string>> send = () => CallLlmAsync(
                                job.ServerUrl, job.ModelName, job.Prompt, job.TimeoutMs, job.Ct, status, job.DisableThinking);
                            var res = job.AutoRetry
                                ? await LlmRetryPolicy.ExecuteAsync(send, job.Ct, status).ConfigureAwait(false)
                                : await send().ConfigureAwait(false);

                            job.Tcs.TrySetResult(res);
                            status?.Invoke($"done (len={res?.Length ?? 0})");
                        }
                        catch (OperationCanceledException oce)
                        {
                            job.Tcs.TrySetCanceled(job.Ct.IsCancellationRequested ? job.Ct : new CancellationToken(true));
                            status?.Invoke($"canceled: {oce.Message}");
                        }
                        catch (Exception ex)
                        {
                            job.Tcs.TrySetException(ex);
                            status?.Invoke($"error: {ex.Message}");
                        }
                    }
                }
                catch
                {
                    // ランナーが落ちないよう握り潰す（必要ならログ）
                }
            }
        }


        /// <summary>
        /// 自動 LLM 問い合わせ（auto_fetch=TRUE のテンプレート全件対象）。
        /// 同一タイトルの成功した ai_results が <paramref name="minDaysBetween"/> 日以内に存在する場合はスキップします。
        /// 1件も実行しなければ null、実行した場合は最後の rid を返します。
        /// </summary>
        public static async Task<long?> AutoLLMAsync(
            long ptId,
            int? timeoutMsOverride = null,
            int minDaysBetween = 1,               // 例: 1なら「同じタイトルが1日以内にあれば再取得しない」
            CancellationToken ct = default)
        {
            try
            {
                await AddLogAsync($"[AutoFetch] start ptId={ptId}, minDaysBetween={minDaysBetween}");

                // 1) auto_fetch テンプレート全件を取得
                DataTable dtTpl;
                using (var conn = (NpgsqlConnection)GetDbConnection(true))
                {
                    await conn.OpenAsync();

                    const string sqlAuto = @"
                    SELECT id, tpl_name, model_name, auto_fetch, prompt, prompt_len, updated_at, options_json
                      FROM public.ai_prompt_tpl
                     WHERE auto_fetch = TRUE
                     ORDER BY id;";

                    using (var cmd = new NpgsqlCommand(sqlAuto, conn))
                    using (var r = await cmd.ExecuteReaderAsync(ct))
                    {
                        dtTpl = new DataTable();
                        dtTpl.Load(r);
                    }
                }

                await AddLogAsync($"[AutoFetch] 自動取得テンプレート数={dtTpl.Rows.Count} ptId={ptId}");
                if (dtTpl.Rows.Count == 0)
                {
                    await AddLogAsync("[AutoFetch] auto_fetch=TRUE のテンプレートが見つかりません。処理を中止します。");
                    return null;
                }

                long? lastRid = null;
                int executed = 0, skipped = 0, failed = 0;

                // 2) 各テンプレートを順に処理
                foreach (DataRow row in dtTpl.Rows)
                {
                    ct.ThrowIfCancellationRequested();

                    string tplName = row["tpl_name"]?.ToString() ?? "(no title)";
                    string modelName = row["model_name"]?.ToString() ?? "";

                    try
                    {
                        // 2-1) 直近 minDaysBetween 日以内に同タイトルの成功結果があればスキップ
                        if (minDaysBetween > 0)
                        {
                            bool existsRecent = await ExistsRecentResultAsync(ptId, tplName, minDaysBetween, ct);
                            if (existsRecent)
                            {
                                skipped++;
                                await AddLogAsync($"[AutoFetch] skip ptId={ptId} tpl='{tplName}'（直近{minDaysBetween * 24}時間以内に同タイトルの本文あり成功結果。手動送信結果も対象）");
                                continue;
                            }
                        }

                        await AddLogAsync($"[AutoFetch] template='{tplName}' model='{modelName}' → prompt生成");

                        // 2-2) MakeLLMPrompt は 1行の DataTable を想定しているので複製して渡す
                        var dtOne = row.Table.Clone();
                        dtOne.ImportRow(row);

                        string prompt = await MakeLLMPrompt(ptId, dtOne);
                        if (string.IsNullOrWhiteSpace(prompt))
                        {
                            await AddLogAsync($"[AutoFetch] 生成プロンプトが空でした（tpl='{tplName}'）。スキップ");
                            skipped++;
                            continue;
                        }

                        // 2-3) 実行（内部は直列キューで順次処理）
                        long rid = await RunLlmOnceAndPersistAsync(ptId, prompt, tplName, modelName, timeoutMsOverride, autoRetry: true, ct: ct,
                            disableThinking: IsThinkingDisabled(row));
                        lastRid = rid;
                        executed++;

                        await AddLogAsync($"[AutoFetch] done tpl='{tplName}' rid={rid}");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        failed++;
                        await AddLogAsync($"[AutoFetch] failed tpl='{tplName}': {ex.Message}（残りのテンプレートは続行）");
                    }
                }

                await AddLogAsync($"[AutoFetch] 完了 executed={executed}, skipped={skipped}, failed={failed}");
                return lastRid;
            }
            catch (OperationCanceledException)
            {
                await AddLogAsync("[AutoFetch] キャンセルされました。");
                return null;
            }
            catch (Exception ex)
            {
                await AddLogAsync("[AutoFetch] ERROR " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// ai_results に、同じ ptId・同じ title のレコードが
        /// 直近 days 日以内に本文のある成功結果が存在するかを判定します。
        /// </summary>
        private static async Task<bool> ExistsRecentResultAsync(
            long ptId, string title, int days, CancellationToken ct)
        {
            using (var conn = (NpgsqlConnection)GetDbConnection(true))
            {
                await conn.OpenAsync(ct);

                const string sql = @"
                SELECT 1
                  FROM public.ai_results
                 WHERE ptidmain = @pt
                   AND title    = @title
                   AND status   = 'success'
                   AND NULLIF(BTRIM(res), '') IS NOT NULL
                   AND COALESCE(res_at, req_at) >= (NOW() - make_interval(days => @days))
                 LIMIT 1;";

                using (var cmd = new NpgsqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@pt", ptId);
                    cmd.Parameters.AddWithValue("@title", title ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("@days", days);

                    var obj = await cmd.ExecuteScalarAsync(ct);
                    return obj != null; // 1行でもあれば true
                }
            }
        }



        // ── 最新結果の取得（UI表示用の簡易ヘルパ） ──
        public static async Task<DataTable> LoadLatestAiResultToUIAsync(long ptId, int months)
        {
            var dt = new DataTable();

            try
            {
                using (var conn = (Npgsql.NpgsqlConnection)GetDbConnection())
                {
                    await conn.OpenAsync();

                    var sql = @"
                SELECT id, ptidmain, prompt, res, model_name, res_at, res_len_chars, status, error_msg, title
                  FROM ai_results
                 WHERE ptidmain = @ptid
                   AND res_at  >= @fromDate
                 ORDER BY id DESC;";

                    using (var cmd = new Npgsql.NpgsqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@ptid", ptId);

                        // monthsヶ月前を計算 (UTC基準で保存されている想定)
                        var fromDate = DateTime.UtcNow.AddMonths(-months);
                        cmd.Parameters.AddWithValue("@fromDate", fromDate);

                        using (var reader = await cmd.ExecuteReaderAsync())
                        {
                            dt.Load(reader);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // エラー時に例外情報を格納して返す（UI表示用）
                dt = new DataTable();
                dt.Columns.Add("error", typeof(string));
                dt.Rows.Add(ex.Message);
            }

            return dt;
        }

        //
        // LLM記録用
        //

        public static async Task EnsureAiResultsTableAsync(int openTimeoutMs = 8000, int commandTimeoutSec = 30)
        {
            const string createSql = @"
                CREATE TABLE IF NOT EXISTS public.ai_results (
                  id                 BIGSERIAL PRIMARY KEY,
                  title              VARCHAR(255),
                  ptidmain           BIGINT      NOT NULL,
                  prompt             TEXT        NOT NULL,
                  server_url         TEXT        NOT NULL,
                  model_name         TEXT,
                  req_at             TIMESTAMPTZ NOT NULL DEFAULT now(),
                  prompt_len_chars   INTEGER,
                  prompt_tokens_est  INTEGER,
                  res                TEXT,
                  res_at             TIMESTAMPTZ,
                  res_len_chars      INTEGER,
                  res_tokens_est     INTEGER,
                  status             TEXT        NOT NULL DEFAULT 'pending',
                  error_msg          TEXT
                );
                CREATE INDEX IF NOT EXISTS idx_ai_results_ptidmain ON public.ai_results(ptidmain);
                CREATE INDEX IF NOT EXISTS idx_ai_results_req_at   ON public.ai_results(req_at);
                CREATE INDEX IF NOT EXISTS idx_ai_results_status   ON public.ai_results(status);
                ";

            string[] alterSqls =
            {
                "ALTER TABLE public.ai_results ADD COLUMN IF NOT EXISTS title             VARCHAR(255);",
                "ALTER TABLE public.ai_results ADD COLUMN IF NOT EXISTS prompt_len_chars  INTEGER;",
                "ALTER TABLE public.ai_results ADD COLUMN IF NOT EXISTS prompt_tokens_est INTEGER;",
                "ALTER TABLE public.ai_results ADD COLUMN IF NOT EXISTS res_len_chars     INTEGER;",
                "ALTER TABLE public.ai_results ADD COLUMN IF NOT EXISTS res_tokens_est    INTEGER;"
            };

            try
            {
                using (var conn = (NpgsqlConnection)CommonFunctions.GetDbConnection(false))
                {
                    // 明示タイムアウト付きで接続
                    using (var cts = new CancellationTokenSource(openTimeoutMs))
                    {
                        try
                        {
                            await conn.OpenAsync(cts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            await AddLogAsync($"[EnsureAiResultsTableAsync] 接続タイムアウト（{openTimeoutMs}ms）").ConfigureAwait(false);
                            return; // ここで終了（落とさない）
                        }
                        catch (Exception ex)
                        {
                            await AddLogAsync($"[EnsureAiResultsTableAsync] 接続失敗: {ex.GetType().Name} / {ex.Message}").ConfigureAwait(false);
                            return;
                        }
                    }

                    // CREATE TABLE & INDEX
                    try
                    {
                        using (var cmd = new NpgsqlCommand(createSql, conn))
                        {
                            cmd.CommandTimeout = commandTimeoutSec;
                            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex)
                    {
                        await AddLogAsync($"[EnsureAiResultsTableAsync] CREATE/INDEX 失敗: {ex.GetType().Name} / {ex.Message}").ConfigureAwait(false);
                        // スキーマ未整備のままでもアプリ継続したいので return
                        return;
                    }

                    // ALTER TABLE は個別実行（失敗しても続行）
                    foreach (var sql in alterSqls)
                    {
                        try
                        {
                            using (var cmd = new NpgsqlCommand(sql, conn))
                            {
                                cmd.CommandTimeout = commandTimeoutSec;
                                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                            }
                        }
                        catch (Exception ex)
                        {
                            await AddLogAsync($"[EnsureAiResultsTableAsync][ALTER skipped] {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
                            // 続行
                        }
                    }
                }

                await AddLogAsync("[EnsureAiResultsTableAsync] スキーマ確認OK").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // ここに来るのは稀（上で握れていない想定外の例外）
                await AddLogAsync($"[EnsureAiResultsTableAsync][Unhandled] {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
                // throw しない：アプリ継続
            }
        }


        // ── 概算トークン数（ざっくり：全角半角混在でも平均4文字=1token目安） ──
        private static int EstimateTokens(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var len = text.Length;
            // 句読点や余分空白を軽く削ると安定（任意）
            return Math.Max(1, (int)Math.Ceiling(len / 4.0));
        }

        // ── req: pendingレコード作成（文字数/トークン数も保存） ──
        public static async Task<long> InsertAiResultPendingAsync(long ptId, string prompt, string serverUrl, string tplName, string modelName)
        {
            const string sql = @"
            INSERT INTO public.ai_results
              (ptidmain, prompt, server_url, model_name, status, prompt_len_chars, prompt_tokens_est, title)
            VALUES
              (@p1, @p2, @p3, @p4, 'pending', @len, @tok, @title)
            RETURNING id;";

            int len = string.IsNullOrEmpty(prompt) ? 0 : prompt.Length;
            int tok = EstimateTokens(prompt ?? "");

            using (IDbConnection conn = GetDbConnection(false))
            {
                if (conn is DbConnection dbc) await dbc.OpenAsync(); else conn.Open();
                using (var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)conn))
                {
                    cmd.Parameters.AddWithValue("p1", ptId);
                    cmd.Parameters.AddWithValue("p2", prompt ?? "");
                    cmd.Parameters.AddWithValue("p3", serverUrl ?? "");
                    cmd.Parameters.AddWithValue("p4", modelName ?? "");
                    cmd.Parameters.AddWithValue("len", len);
                    cmd.Parameters.AddWithValue("tok", tok);
                    cmd.Parameters.AddWithValue("title", tplName);

                    var obj = await cmd.ExecuteScalarAsync();
                    return Convert.ToInt64(obj);
                }
            }
        }

        // ── res: 成功更新（本文＋長さ＋トークン） ──
        public static async Task UpdateAiResultSuccessAsync(long id, string responseText)
        {
            const string sql = @"
            UPDATE public.ai_results
               SET res = @r,
                   res_at = now(),
                   res_len_chars = @len,
                   res_tokens_est = @tok,
                   status='success',
                   error_msg = NULL
             WHERE id = @id;";

            int len = string.IsNullOrEmpty(responseText) ? 0 : responseText.Length;
            int tok = EstimateTokens(responseText ?? "");

            using (IDbConnection conn = GetDbConnection(false))
            {
                if (conn is DbConnection dbc) await dbc.OpenAsync(); else conn.Open();
                using (var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)conn))
                {
                    cmd.Parameters.AddWithValue("id", id);
                    cmd.Parameters.AddWithValue("r", (object)(responseText ?? "") ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("len", len);
                    cmd.Parameters.AddWithValue("tok", tok);
                    await cmd.ExecuteNonQueryAsync();
                }
            }
        }

        public static async Task UpdateAiResultErrorAsync(long id, string errorMessage)
        {
            const string sql = @"
            UPDATE public.ai_results
               SET status='error', error_msg = @e, res_at = now()
             WHERE id = @id;";

            using (IDbConnection conn = GetDbConnection(false))
            {
                if (conn is DbConnection dbc) await dbc.OpenAsync(); else conn.Open();
                using (var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)conn))
                {
                    cmd.Parameters.AddWithValue("id", id);
                    cmd.Parameters.AddWithValue("e", errorMessage ?? "");
                    await cmd.ExecuteNonQueryAsync();
                }
            }
        }

        //
        // OpenAI互換APIのモデルリストを取得
        //
        public class ModelInfo
        {
            public string Name { get; set; }
            public string Owner { get; set; }
        }

        public static async Task<List<ModelInfo>> GetLlmModelsAsync(string baseUrl)
        {
            string url = $"{baseUrl.TrimEnd('/')}/models";
            try
            {
                using (var http = CreateLlmHttpClient(5000))
                {
                    using (var response = await http.GetAsync(url).ConfigureAwait(false))
                    {
                        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (!response.IsSuccessStatusCode)
                        {
                            string head = body.Length > 500 ? body.Substring(0, 500) + "..." : body;
                            throw new HttpRequestException(
                                $"LLM HTTP {(int)response.StatusCode} {response.StatusCode} (GET {url})\nResponse-Head: {head}");
                        }

                        var serializer = new JavaScriptSerializer();
                        var root = serializer.DeserializeObject(body) as Dictionary<string, object>;
                        if (root == null || !root.TryGetValue("data", out var dataObject) ||
                            !(dataObject is object[] data))
                        {
                            throw new InvalidOperationException("モデル一覧に data 配列がありません。");
                        }

                        var modelList = new List<ModelInfo>();
                        foreach (var item in data)
                        {
                            if (item is Dictionary<string, object> model &&
                                model.TryGetValue("id", out var idObject))
                            {
                                string id = idObject?.ToString() ?? string.Empty;
                                if (!string.IsNullOrWhiteSpace(id))
                                {
                                    var info = new ModelInfo
                                    {
                                        Name = id,
                                        Owner = model.TryGetValue("owned_by", out var ownerObject)
                                            ? ownerObject?.ToString() ?? string.Empty
                                            : string.Empty
                                    };
                                    modelList.Add(info);
                                }
                            }
                        }

                        modelList = modelList
                            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        llmModelList = modelList;
                        return modelList;
                    }
                }
            }
            catch (Exception ex)
            {
                await AddLogAsync($"OpenAI互換APIのモデル取得に失敗しました。{ex.Message}");
                throw;
            }
        }

        //コンボボックスにセットし、既定値を選択する
        public static async Task SetModelsToComboBox(ComboBox cb, List<ModelInfo> modelList, string selectedModel = "")
        {
            cb.DataSource = null;
            cb.DisplayMember = "Name";
            cb.ValueMember = "Name";

            try
            {
                var items = (modelList ?? new List<ModelInfo>())
                    .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Name))
                    .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();

                if (!string.IsNullOrWhiteSpace(selectedModel) &&
                    !items.Any(m => string.Equals(m.Name, selectedModel, StringComparison.OrdinalIgnoreCase)))
                {
                    items.Insert(0, new ModelInfo { Name = selectedModel });
                }

                cb.DataSource = items;

                if (!string.IsNullOrWhiteSpace(selectedModel))
                {
                    int idx = items.FindIndex(m => string.Equals(m.Name, selectedModel, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) cb.SelectedIndex = idx;
                }
            }
            catch (Exception ex)
            {
                await AddLogAsync("LLMモデル一覧の設定に失敗しました" + ex.Message);
            }
        }

        /// <summary>
        /// 指定IDのテンプレートを取得して DataTable（1行 or 0行）で返す。
        /// </summary>
        public static async Task<DataTable> GetPromptTemplateByIdAsync(long templateId)
        {
            var dt = new DataTable();

            const string sql = @"
                SELECT id,
                       tpl_name,
                       model_name,
                       auto_fetch,
                       prompt,
                       prompt_len,
                       payload_type,
                       updated_at,
                       options_json
                  FROM public.ai_prompt_tpl
                 WHERE id = @id
                 LIMIT 1;";
            try
            {
                using (var conn = (NpgsqlConnection)CommonFunctions.GetDbConnection(true))
                {
                    await conn.OpenAsync();

                    using (var cmd = new NpgsqlCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@id", templateId);

                        using (var r = await cmd.ExecuteReaderAsync())
                        {
                            dt.Load(r); // 0行でもスキーマは入る
                        }
                    }
                }
                return dt;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"テンプレート取得でエラー：{ex.Message}");
                return null;
            }
            
        }


        // ai_prompt_tpl
        /// <summary>
        /// ai_prompt_tpl を作成（なければ）
        /// </summary>
        public static async Task EnsurePromptTplTableAsync()
        {
            const string sql = @"
                CREATE TABLE IF NOT EXISTS public.ai_prompt_tpl (
                    id           BIGSERIAL PRIMARY KEY,
                    tpl_name     TEXT        NOT NULL,
                    model_name   TEXT,
                    auto_fetch   BOOLEAN     NOT NULL DEFAULT FALSE,
                    prompt       TEXT,
                    prompt_len   INTEGER,
                    payload_type INTEGER     NOT NULL DEFAULT 0,
                    updated_at   TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                    options_json JSONB       NOT NULL DEFAULT '{}'::jsonb
                );
                -- 代表インデックス
                CREATE INDEX IF NOT EXISTS idx_ai_prompt_tpl_name ON public.ai_prompt_tpl (tpl_name);
            ";

            // 事前：テーブルが存在しているか＆識別子(relfilenode)を取得（存在しないならNULL）
            const string preCheckSql = @"
                SELECT c.relfilenode
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public' AND c.relname = 'ai_prompt_tpl'
                LIMIT 1;
            ";

            // 事後：存在確認
            const string existsSql = @"SELECT to_regclass('public.ai_prompt_tpl') IS NOT NULL;";

            try
            {
                using (var conn = (NpgsqlConnection)CommonFunctions.GetDbConnection(false)) // ★ ReadOnly=false
                {
                    await conn.OpenAsync();

                    long? beforeRelFileNode = null;
                    using (var cmdPre = new NpgsqlCommand(preCheckSql, conn))
                    {
                        var o = await cmdPre.ExecuteScalarAsync();
                        if (o != null && o != DBNull.Value) beforeRelFileNode = Convert.ToInt64(o);
                    }

                    using (var cmd = new NpgsqlCommand(sql, conn))
                    {
                        cmd.CommandTimeout = 30;
                        await cmd.ExecuteNonQueryAsync();
                    }

                    bool exists;
                    using (var cmdExists = new NpgsqlCommand(existsSql, conn))
                    {
                        var o = await cmdExists.ExecuteScalarAsync();
                        exists = (o != null && o != DBNull.Value) && Convert.ToBoolean(o);
                    }

                    if (!exists)
                    {
                        await AddLogAsync("[EnsurePromptTplTableAsync] public.ai_prompt_tpl が作成されていません（exists=false）。権限/接続先/トランザクション(read-only)等を確認してください。");
                        return;
                    }

                    // 作成前後で relfilenode を比較して「新規作成っぽい/既存」を判定
                    long? afterRelFileNode = null;
                    using (var cmdPost = new NpgsqlCommand(preCheckSql, conn))
                    {
                        var o = await cmdPost.ExecuteScalarAsync();
                        if (o != null && o != DBNull.Value) afterRelFileNode = Convert.ToInt64(o);
                    }

                    string createdMsg;
                    if (beforeRelFileNode == null && afterRelFileNode != null)
                    {
                        createdMsg = "新規作成しました";
                    }
                    else
                    {
                        createdMsg = "既に存在していました（必要なら更新のみ）";
                    }

                    await AddLogAsync($"[EnsurePromptTplTableAsync] public.ai_prompt_tpl の存在確認OK。{createdMsg}。relfilenode(before={beforeRelFileNode?.ToString() ?? "null"}, after={afterRelFileNode?.ToString() ?? "null"})");
                }
            }
            catch (Exception ex)
            {
                // ここは MessageBox よりログ優先（起動時はUIがうるさくなるので）
                await AddLogAsync($"[EnsurePromptTplTableAsync] 失敗: {ex}");
                // 必要なら従来通り UI に出す
                // MessageBox.Show($"EnsurePromptTplTableAsync でエラー: {ex.Message}");
            }
        }

        /// <summary>
        /// ai_prompt_tpl が空ならサンプル1件を挿入して id を返す。既にレコードがあれば null。
        /// </summary>
        public static async Task<long?> InsertSampleTemplateIfEmptyAsync()
        {
            // ここで必ず存在保証（DDLなので ReadOnly=false で動く Ensure にしておく）
            await EnsurePromptTplTableAsync();

            const string countSql = @"SELECT COUNT(*) FROM public.ai_prompt_tpl;";
            const string insertSql = @"
                INSERT INTO public.ai_prompt_tpl
                  (tpl_name, model_name, auto_fetch, prompt, prompt_len, updated_at, options_json)
                VALUES
                  (@tpl_name, @model_name, @auto_fetch, @prompt, @prompt_len, NOW(), CAST(@options_json AS jsonb))
                RETURNING id;";

            // サンプルの初期プロンプト
            string samplePrompt =
                    @"以下のJSONを基に患者の病態を1段落で要約してください。

            【要件】
            - 出力は日本語の文章のみ（JSON/箇条書きは禁止）。
            - 慢性：慢性疾患（chronic高 or rank_labelが継続）は薬効ごとにまとめて疾患名を類推し、「◯◯などの薬剤を処方されており、◯◯病(病名)で継続治療中と思われる」と出力。
            - 中断：最終処方からの日数だけで中断を断定しない。処方間隔とcontinuity_noteを参照し、現在使用は要確認とする。
            - 急性：acuteは参考指標。最近の処方という理由だけで臨時処方とせず、単回記録では治療期間不明とする。
            - 急性で14日以内に投薬があるときはあり→◯が◯日前に投与されており重複に注意」。
            - 疾患名は短縮（例：狭心症/心筋梗塞→虚血性心疾患、胃潰瘍/十二指腸潰瘍→消化性潰瘍）。
            - 疾患は最大2件、根拠薬は代表1–2剤のみ。1段落3–5文以内。

            【入力】";

            string tplName = "病名病態推論データ付";
            string modelName = Properties.Settings.Default.LLMmodel ?? "";
            bool autoFetch = false; // 必要なら true
            int promptLen = samplePrompt.Length;

            // サンプル options_json（将来UIで編集する想定）
            var sampleOptions = new
            {
                excludeMyOrg = true,
                months = 6,
                attachKnowledge = true,
                chronicThreshold = 0.6,
                acuteThreshold = 0.6
            };
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
            string optionsJson = ser.Serialize(sampleOptions);

            try
            {
                using (var conn = (NpgsqlConnection)CommonFunctions.GetDbConnection(false))
                {
                    await conn.OpenAsync();

                    // 件数確認
                    using (var cmdCnt = new NpgsqlCommand(countSql, conn))
                    {
                        var count = Convert.ToInt64(await cmdCnt.ExecuteScalarAsync());
                        if (count > 0) return null;
                    }

                    // 空ならサンプルを1件挿入
                    using (var cmdIns = new NpgsqlCommand(insertSql, conn))
                    {
                        cmdIns.Parameters.AddWithValue("@tpl_name", tplName);
                        cmdIns.Parameters.AddWithValue("@model_name", (object)modelName ?? DBNull.Value);
                        cmdIns.Parameters.AddWithValue("@auto_fetch", autoFetch);
                        cmdIns.Parameters.AddWithValue("@prompt", samplePrompt);
                        cmdIns.Parameters.AddWithValue("@prompt_len", promptLen);
                        cmdIns.Parameters.AddWithValue("@options_json", optionsJson);

                        var idObj = await cmdIns.ExecuteScalarAsync();
                        long newId = Convert.ToInt64(idObj);
                        return newId;
                    }
                }
            }
            catch (Exception ex)
            {
                await AddLogAsync($"テンプレートのサンプルレコード追加でエラーが発生しました。{ex.Message}");
                return null;
            }
        }

        // 保存用（string → byte[] → DPAPI）
        public static string encodePassword(string plain)
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            var enc = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            var b64 = Convert.ToBase64String(enc);

            return b64;
        }

        // 復号用
        public static string decodePassword(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return "";

            try
            {
                var enc = Convert.FromBase64String(b64);
                var dec = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(dec);
            }
            catch
            {
                return "";
            }
        }

        public static void SetInteractionView(DataGridView dgv)
        {
            if (dgv == null || dgv.DataSource == null) return;

            // 基本設定
            dgv.AutoGenerateColumns = true;
            dgv.ReadOnly = true;
            dgv.AllowUserToAddRows = false;
            dgv.AllowUserToDeleteRows = false;
            dgv.AllowUserToResizeRows = false;
            dgv.AllowUserToResizeColumns = true;
            dgv.SelectionMode = DataGridViewSelectionMode.CellSelect;
            dgv.MultiSelect = false;
            dgv.RowHeadersVisible = false;

            // 列検索ヘルパ
            DataGridViewColumn FindCol(string key)
                => dgv.Columns.Cast<DataGridViewColumn>()
                    .FirstOrDefault(c =>
                        string.Equals(c.Name, key, StringComparison.Ordinal) ||
                        string.Equals(c.DataPropertyName, key, StringComparison.Ordinal) ||
                        string.Equals(c.HeaderText, key, StringComparison.Ordinal));

            // 表示名（必要な列だけ）
            var headers = new Dictionary<string, string>
            {
                { "didate", "処方日" },                  // DIフォーム側だけに出したければ Visible を制御
                { "drugn",  "薬剤名" },
                { "drugc",  "院内コード" },
                { "yj7",    "成分7桁" },

                { "section_type",         "区分" },      // 併用禁忌 / 併用注意 など
                { "partner_name_ja",      "相互作用相手" },
                { "symptoms_measures_ja", "説明" },
                { "mechanism_ja",         "機序" },
            };
            int idx = 0;
            foreach (var kv in headers)
            {
                if (dgv.Columns.Contains(kv.Key))
                {
                    dgv.Columns[kv.Key].HeaderText = kv.Value;
                    dgv.Columns[kv.Key].DisplayIndex = idx++;
                }
            }

            // 非表示列
            string[] hiddenCols = { "ptidmain", "didate", "drugc", "yj7", "yj_code", "has_interaction" };
            foreach (string name in hiddenCols)
            {
                var col = FindCol(name);
                if (col != null) col.Visible = false;
            }

            // 幅指定（固定）
            SetW("drugn", 150);
            SetW("partner_name_ja", 150);
            SetW("section_type", 70);
            SetW("symptoms_measures_ja", 160);

            // 「説明」は残り幅
            {
                var c = FindCol("mechanism_ja");
                if (c != null)
                {
                    c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                    //c.MinimumWidth = 200; // ここで c が null でも落ちない
                }
            }

            // すべての列をソート可能に
            foreach (DataGridViewColumn col in dgv.Columns)
                col.SortMode = DataGridViewColumnSortMode.Automatic;

            // 幅固定ヘルパ
            void SetW(string key, int w)
            {
                var c = FindCol(key);
                if (c == null) return;
                c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                c.Width = w;
            }
        }


        public static void SetInteractionColors(DataGridView dgv)
        {
            foreach (DataGridViewRow row in dgv.Rows)
            {
                if (row.Cells["section_type"]?.Value == null) continue;

                string type = row.Cells["section_type"].Value.ToString();

                if (type.Contains("禁忌"))
                {
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 235, 238);
                    row.DefaultCellStyle.ForeColor = Color.Maroon;
                    //row.DefaultCellStyle.SelectionBackColor = row.DefaultCellStyle.BackColor;
                    //row.DefaultCellStyle.SelectionForeColor = row.DefaultCellStyle.ForeColor;
                }
                else if (type.Contains("注意"))
                {
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 255, 224); // 淡い黄（light yellow）
                    row.DefaultCellStyle.ForeColor = Color.Black;
                    //row.DefaultCellStyle.SelectionBackColor = row.DefaultCellStyle.BackColor;
                    //row.DefaultCellStyle.SelectionForeColor = row.DefaultCellStyle.ForeColor;
                }
            }
        }

        // リストRSBDIのカラム1,2を対象にあいまい検索を行い、上位10件を返すメソッド
        public static async Task<List<Tuple<string[], double>>> FuzzySearchAsync(string drugName, string ingreN, string YJcode, List<string[]> DI, double cutoffThreshold = 0.4, double bonusForOriginator = 0.4, double penaltyForMissingIngreN = 0.5)
        {
            //double bonusForOriginator = 0.4;        // "先発" の場合のボーナス
            //double penaltyForMissingIngreN = 0.5;   // 一般名が含まれない場合のペナルティ
            double weightColumn1 = 0.3;             // 1列目のスコアに対する重み
            double weightColumn2 = 0.5;             // 2列目のスコアに対する重み

            // 正規表現で「」や【】に囲まれた部分を削除
            bool hasIngredientName = !string.IsNullOrWhiteSpace(ingreN);
            string processedDrugName = NormalizeDrugSearchText(RemoveCampany(drugName));

            //数字アルファベットは除去しておく
            //string drugNameNoDigit = RemoveDigits(drugName);

            ingreN = hasIngredientName
                ? NormalizeDrugSearchText(RemoveCampany(ingreN))
                : processedDrugName;

            string yjPrefix = (!string.IsNullOrEmpty(YJcode) && YJcode.Length >= 8)
                    ? YJcode.Substring(0, 8)
                    : (YJcode ?? string.Empty);

            var exactMatchList = new List<Tuple<string[], double>>();
            var prefixMatchList = new List<Tuple<string[], double>>();
            var fuzzyMatchTasks = new List<Task<Tuple<string[], double>>>();

            foreach (var record in DI)
            {
                string column1 = record.Length > 0 ? (record[0] ?? "") : "";  // 1列目（薬品名）
                string column2 = record.Length > 1 ? (record[1] ?? "") : "";  // 2列目（成分名）
                string normalizedColumn1 = NormalizeDrugSearchText(RemoveCampany(column1));
                string normalizedColumn2 = NormalizeDrugSearchText(RemoveCampany(column2));
                string column3 = record.Length > 2 ? (record[2] ?? "") : "";  // 3列目（YJコード）
                string column4 = record.Length > 3 ? (record[3] ?? "") : "";  // 4列目（"先発" の確認）
                //string column5 = record[4];  // 5列目（薬価文字列）

                if (!string.IsNullOrEmpty(YJcode))
                {
                    // YJコード完全一致
                    if (column3 == YJcode)
                    {
                        exactMatchList.Add(new Tuple<string[], double>(record, 1.0));
                        continue;
                    }
                    // YJコード上位8桁一致
                    if (column3.Length >= 8 && column3.Substring(0, 8) == yjPrefix)
                    {
                        prefixMatchList.Add(new Tuple<string[], double>(record, 0.9));
                        continue;
                    }
                }

                // あいまい検索の処理を非同期タスクで並列実行
                fuzzyMatchTasks.Add(Task.Run(() =>
                {
                    double similarityColumn1 = CalculateNGramSimilarity(processedDrugName, normalizedColumn1);
                    double similarityColumn2 = CalculateNGramSimilarity(ingreN, normalizedColumn2);

                    double editDistanceScore = 1.0 - (double)CalculateLevenshteinDistance(processedDrugName, normalizedColumn1)
                                               / Math.Max(processedDrugName.Length, normalizedColumn1.Length);

                    double similarity = weightColumn1 * Math.Max(similarityColumn1, editDistanceScore) +
                                        weightColumn2 * similarityColumn2;

                    bool exact = false;
                    if (processedDrugName == normalizedColumn1)
                    {
                        similarity = 1.0;
                        exact = true;
                    }
                    else if (hasIngredientName && ingreN == normalizedColumn2)
                    {
                        similarity = 0.9;
                        exact = true;
                    }
                    //部分一致
                    else if (normalizedColumn1.Length > 0 && (processedDrugName.Contains(normalizedColumn1) || normalizedColumn1.Contains(processedDrugName)))
                    {
                        similarity = 0.8;
                    }
                    else if (hasIngredientName && normalizedColumn2.Length > 0 && (ingreN.Contains(normalizedColumn2) || normalizedColumn2.Contains(ingreN)))
                    {
                        similarity = 0.7;
                    }

                    if (similarity > cutoffThreshold && column4.Contains("先発"))
                    {
                        similarity += bonusForOriginator;
                    }

                    // 相互作用一覧には成分名がない。薬剤名を成分名の代用にした場合まで
                    // 「成分名不一致」として減点すると、名称検索の候補がほぼ全て脱落する。
                    if (hasIngredientName && !exact && !normalizedColumn2.Contains(ingreN) && !ingreN.Contains(normalizedColumn2))
                    {
                        similarity -= penaltyForMissingIngreN;
                    }

                    similarity = Math.Max(0, similarity);

                    return new Tuple<string[], double>(record, similarity);
                }));
            }

            // あいまい検索のタスク完了を待つ
            var fuzzyResults = await Task.WhenAll(fuzzyMatchTasks);

            // 類似度でフィルタリング
            var filteredFuzzyResults = fuzzyResults
                .Where(r => r.Item2 >= cutoffThreshold)
                .OrderByDescending(r => r.Item2)
                .ToList();

            // 結果を統合（完全一致 → 8桁一致 → あいまい検索）
            var finalResults = exactMatchList.Concat(prefixMatchList).Concat(filteredFuzzyResults).Take(20).ToList();


            return finalResults;
        }

        public static async Task<List<Tuple<string[], double>>> SearchSgmlCandidatesAsync(string drugName, string ingreN, string yjCode, double fuzzyCutoffThreshold = 0.2)
        {
            string normalizedDrugName = RemoveCampany(drugName ?? "").Trim();
            // 成分名が提供されていないこと自体がFuzzySearchの重要な情報。
            // 薬剤名で埋めると、相互作用一覧からの検索が成分名不一致として扱われる。
            string normalizedIngreN = string.IsNullOrWhiteSpace(ingreN)
                ? ""
                : RemoveCampany(ingreN).Trim();

            if (string.IsNullOrWhiteSpace(normalizedDrugName) && string.IsNullOrWhiteSpace(normalizedIngreN))
            {
                return new List<Tuple<string[], double>>();
            }

            yjCode = (yjCode ?? "").Trim().ToUpperInvariant();
            string yjPrefix = yjCode.Length >= 8 ? yjCode.Substring(0, 8) : "";
            // 完全一致があっても終了せず、DBと一覧の8桁一致候補を統合する。
            // 類似名のスコアとは分け、処方銘柄を先頭に先発品・後発品を列挙する。
            var directResults = await SearchSgmlRawdataAsync(normalizedDrugName, normalizedIngreN, yjCode).ConfigureAwait(false);
            var codeResults = directResults.Select(t => t.Item1).Concat(SGMLDI)
                .Where(r => r != null && r.Length > 2 && !string.IsNullOrEmpty(yjCode)
                    && (string.Equals((r[2] ?? "").Trim(), yjCode, StringComparison.OrdinalIgnoreCase)
                        || (yjPrefix.Length == 8 && (r[2] ?? "").Trim().StartsWith(yjPrefix, StringComparison.OrdinalIgnoreCase))))
                .GroupBy(r => (r[2] ?? "").Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderByDescending(r => string.Equals((r[2] ?? "").Trim(), yjCode, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(r => r.Length > 3 && (r[3] ?? "").Contains("先発"))
                .ThenBy(r => r[2], StringComparer.OrdinalIgnoreCase)
                .Select(r => Tuple.Create(r,
                    string.Equals((r[2] ?? "").Trim(), yjCode, StringComparison.OrdinalIgnoreCase) ? 2.0 : 1.9))
                .ToList();
            if (codeResults.Count > 0)
            {
                return codeResults;
            }

            if (directResults.Count > 0)
            {
                return directResults.Take(20).ToList();
            }

            double fallbackCutoff = string.IsNullOrWhiteSpace(yjCode) ? 0.35 : fuzzyCutoffThreshold;
            return await FuzzySearchAsync(normalizedDrugName, normalizedIngreN, yjCode ?? "", SGMLDI, fallbackCutoff).ConfigureAwait(false);
        }

        private static async Task<List<Tuple<string[], double>>> SearchSgmlRawdataAsync(string drugName, string ingreN, string yjCode)
        {
            string primary = !string.IsNullOrWhiteSpace(drugName) ? drugName.Trim() : "";
            string secondary = !string.IsNullOrWhiteSpace(ingreN) ? ingreN.Trim() : "";
            string exact = !string.IsNullOrWhiteSpace(primary) ? primary : secondary;
            string prefix = exact + "%";
            string contains = "%" + exact + "%";
            string secondaryContains = string.IsNullOrWhiteSpace(secondary) ? contains : "%" + secondary + "%";

            const string sql = @"
                WITH s1 AS (
                    SELECT DISTINCT ON (s.yj_code)
                        s.yj_code,
                        s.package_insert_no,
                        s.brand_name_ja,
                        s.generic_name_ja,
                        s.updated_at
                    FROM public.sgml_rawdata s
                    WHERE s.yj_code IS NOT NULL
                      AND s.yj_code <> ''
                      AND (
                            (@yj_code <> '' AND s.yj_code = @yj_code)
                         OR (@yj_prefix <> '' AND LEFT(s.yj_code, 8) = @yj_prefix)
                         OR COALESCE(s.brand_name_ja, '') ILIKE @contains
                         OR COALESCE(s.generic_name_ja, '') ILIKE @contains
                         OR COALESCE(s.generic_name_ja, '') ILIKE @secondary_contains
                      )
                    ORDER BY s.yj_code, s.package_insert_no DESC
                ),
                d1 AS (
                    SELECT DISTINCT ON (d.yj_code)
                        d.yj_code,
                        d.is_generic,
                        d.price,
                        d.updated_at
                    FROM public.drug_code_map d
                    WHERE d.yj_code IS NOT NULL AND d.yj_code <> ''
                    ORDER BY d.yj_code, d.updated_at DESC NULLS LAST
                ),
                m1 AS (
                    SELECT DISTINCT ON (m.yj_code)
                        m.yj_code,
                        m.is_generic,
                        m.original_brand,
                        m.updated_at
                    FROM public.drug_medis_generic m
                    WHERE m.yj_code IS NOT NULL AND m.yj_code <> ''
                    ORDER BY m.yj_code, m.updated_at DESC NULLS LAST
                )
                SELECT
                    s1.yj_code,
                    s1.brand_name_ja,
                    s1.generic_name_ja,
                    CASE
                        WHEN d1.is_generic = TRUE THEN ''
                        WHEN d1.is_generic = FALSE THEN
                            CASE
                                WHEN m1.yj_code IS NULL THEN '先発'
                                WHEN m1.is_generic = FALSE AND COALESCE(m1.original_brand, '') <> '' THEN m1.original_brand
                                ELSE ''
                            END
                        ELSE ''
                    END AS originator_flag,
                    d1.price,
                    s1.package_insert_no,
                    CASE
                        WHEN @yj_code <> '' AND s1.yj_code = @yj_code THEN 2.00
                        WHEN @yj_prefix <> '' AND LEFT(s1.yj_code, 8) = @yj_prefix THEN 1.90
                        WHEN COALESCE(s1.brand_name_ja, '') = @exact THEN 1.00
                        WHEN COALESCE(s1.generic_name_ja, '') = @exact THEN 0.98
                        WHEN COALESCE(s1.brand_name_ja, '') ILIKE @prefix THEN 0.95
                        WHEN COALESCE(s1.generic_name_ja, '') ILIKE @prefix THEN 0.93
                        WHEN COALESCE(s1.brand_name_ja, '') ILIKE @contains THEN 0.88
                        WHEN COALESCE(s1.generic_name_ja, '') ILIKE @contains THEN 0.86
                        WHEN COALESCE(s1.generic_name_ja, '') ILIKE @secondary_contains THEN 0.82
                        ELSE 0.0
                    END AS match_score
                FROM s1
                LEFT JOIN d1 ON d1.yj_code = s1.yj_code
                LEFT JOIN m1 ON m1.yj_code = s1.yj_code
                ORDER BY match_score DESC, s1.updated_at DESC NULLS LAST, s1.yj_code
                LIMIT CASE WHEN @yj_prefix <> '' THEN NULL ELSE 20 END;";

            var results = new List<Tuple<string[], double>>();

            try
            {
                using (var conn = GetDbConnection(true))
                {
                    if (conn is DbConnection dbc) await dbc.OpenAsync().ConfigureAwait(false); else conn.Open();

                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = sql;
                        AddDbParameter(cmd, "@yj_code", yjCode);
                        AddDbParameter(cmd, "@yj_prefix", yjCode.Length >= 8 ? yjCode.Substring(0, 8) : "");
                        AddDbParameter(cmd, "@exact", exact);
                        AddDbParameter(cmd, "@prefix", prefix);
                        AddDbParameter(cmd, "@contains", contains);
                        AddDbParameter(cmd, "@secondary_contains", secondaryContains);

                        if (cmd is DbCommand dbCmd)
                        {
                            using (var r = await dbCmd.ExecuteReaderAsync().ConfigureAwait(false))
                            {
                                while (await r.ReadAsync().ConfigureAwait(false))
                                {
                                    string yj = r.IsDBNull(0) ? "" : r.GetString(0);
                                    string brand = r.IsDBNull(1) ? "" : r.GetString(1);
                                    string generic = r.IsDBNull(2) ? "" : r.GetString(2);
                                    string originator = r.IsDBNull(3) ? "" : r.GetString(3);
                                    string price = r.IsDBNull(4) ? "" : Convert.ToDecimal(r.GetValue(4)).ToString("0.##");
                                    string packageNo = r.IsDBNull(5) ? "" : r.GetString(5);
                                    double score = r.IsDBNull(6) ? 0.0 : Convert.ToDouble(r.GetValue(6), CultureInfo.InvariantCulture);

                                    results.Add(new Tuple<string[], double>(
                                        new[] { brand, generic, yj, originator, price, packageNo },
                                        score));
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                await AddLogAsync($"SGML直接検索エラー: {ex.Message}").ConfigureAwait(false);
            }

            return results;
        }

        public static string RemoveCampany(string drugName)
        {
            if (string.IsNullOrWhiteSpace(drugName)) return drugName;

            string processedDrugName = drugName.Trim();

            // 全体が（）で囲まれている場合は中身だけ残す
            if (Regex.IsMatch(processedDrugName, @"^（[^（）]+）$"))
            {
                processedDrugName = Regex.Replace(processedDrugName, @"^（(.+)）$", "$1");
            }
            else
            {
                // 部分的な「」「【】」「（）を削除」
                string pattern = @"[「【（][^」】）]*[」】）]";
                processedDrugName = Regex.Replace(processedDrugName, pattern, "");
            }

            // 末尾の「等」を削除
            processedDrugName = Regex.Replace(processedDrugName, @"等$", "");

            // 前後の空白をトリム
            processedDrugName = processedDrugName.Trim();

            return processedDrugName;
        }

        private static string NormalizeDrugSearchText(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;

            // FormKCで全角英数字・単位を半角化し、大文字小文字の表記差も吸収する。
            return value.Normalize(NormalizationForm.FormKC)
                        .ToLowerInvariant()
                        .Replace(" ", "")
                        .Replace("\u3000", "")
                        .Trim();
        }

        private static HashSet<string> GenerateNGrams(string input, int n)
        {
            var ngrams = new HashSet<string>();
            if (input.Length < n) return ngrams;

            for (int i = 0; i <= input.Length - n; i++)
            {
                ngrams.Add(input.Substring(i, n));
            }

            return ngrams;
        }

        private static double CalculateNGramSimilarity(string source, string target, int n = 2)
        {
            if(target.Length == 0) return 0;

            var sourceNGrams = GenerateNGrams(source, n);
            var targetNGrams = GenerateNGrams(target, n);

            if (sourceNGrams.Count == 0 || targetNGrams.Count == 0) return 0.0;

            int intersectionCount = sourceNGrams.Intersect(targetNGrams).Count();
            int unionCount = sourceNGrams.Union(targetNGrams).Count();

            return (double)intersectionCount / unionCount;
        }

        private static int CalculateLevenshteinDistance(string source, string target)
        {
            int[,] dp = new int[source.Length + 1, target.Length + 1];

            for (int i = 0; i <= source.Length; i++) dp[i, 0] = i;
            for (int j = 0; j <= target.Length; j++) dp[0, j] = j;

            for (int i = 1; i <= source.Length; i++)
            {
                for (int j = 1; j <= target.Length; j++)
                {
                    int cost = source[i - 1] == target[j - 1] ? 0 : 1;
                    dp[i, j] = Math.Min(Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1), dp[i - 1, j - 1] + cost);
                }
            }

            return dp[source.Length, target.Length];
        }

        public static void SaveViewerSettings(Form form, string key)
        {
            if (form.WindowState != FormWindowState.Normal || form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;

            // 現在の位置とサイズを保存
            if (Properties.Settings.Default.Properties[key] != null) // キーが存在するか確認
            {
                Properties.Settings.Default[key] = form.Bounds;
                Properties.Settings.Default.Save();
            }
        }

        /// <summary>
        /// スケジュール条件に従いバックアップ（メインフォームが閉じていてもOK）
        /// </summary>
        public static async Task<BackupOutcome> TryRunScheduledDumpAsync(
            bool force = false,
            Action<string> log = null,
            CancellationToken ct = default(CancellationToken))
        {
            string folder = Properties.Settings.Default.PGDumpFolder;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                SafeLog(log, "[Backup] フォルダが無効: " + folder);
                return BackupOutcome.Failed;
            }

            // 7日超のバックアップを削除（ローカル時刻でOK）


            // 二重起動防止
            if (!_dumpGate.Wait(0))
            {
                SafeLog(log, "[Backup] 別のバックアップ実行中のためスキップ");
                return BackupOutcome.Skipped;
            }

            try
            {
                // 最新ファイル時刻と lastDumped のうち遅い方を基準に判定
                DateTime now = DateTime.Now;
                DateTime? latestFile = GetLatestBackupTime(folder); // LastWriteTime(ローカル)
                DateTime? baseline = latestFile;
                if (lastDumped.HasValue && (!baseline.HasValue || lastDumped.Value > baseline.Value))
                    baseline = lastDumped.Value;

                if (!force && baseline.HasValue && (now - baseline.Value) < DumpInterval)
                {
                    SafeLog(log, string.Format("[Backup] スキップ: 最新 {0:yyyy-MM-dd HH:mm:ss} / 経過 {1}分 (< {2}分)",
                        baseline.Value, (int)(now - baseline.Value).TotalMinutes, (int)DumpInterval.TotalMinutes));
                    return BackupOutcome.Skipped;
                }

                // 出力ファイル名
                bool includeMasters = Properties.Settings.Default.PGDumpIncludeMasters;
                string scope = includeMasters ? "with-masters" : "without-masters";
                string outFile = Path.Combine(folder, $"{PGdatabaseName}_{now:yyMMdd_HHmmss}_{scope}.backup.oqs");

                // 接続情報（Settings から取得）
                string host = Properties.Settings.Default.PGaddress;
                int port = Properties.Settings.Default.PGport;
                string user = Properties.Settings.Default.PGuser;
                string db = CommonFunctions.PGdatabaseName;
                string password = CommonFunctions.decodePassword(Properties.Settings.Default.PGpass);

                // タイムアウト（必要あれば呼び出し側で LinkedToken にする）
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(TimeSpan.FromMinutes(10));

                    bool ok = await RunPgDumpAsync(outFile, host, port, user, db, password, cts.Token, includeMasters)
                                  .ConfigureAwait(false);
                    if (ok)
                    {
                        CleanupOldBackups(folder, log);
                        lastDumped = DateTime.Now; // ローカル時刻で保持
                        SafeLog(log, "[Backup] 完了: " + (File.Exists(outFile) ? outFile : Path.ChangeExtension(outFile,null)));
                        return BackupOutcome.Success;
                    }
                    else
                    {
                        SafeLog(log, "[Backup] 失敗: " + outFile);
                        return BackupOutcome.Failed;
                    }
                }
            }
            catch (Exception ex)
            {
                SafeLog(log, "[Backup] 例外: " + ex.Message);
                return BackupOutcome.Failed;
            }
            finally
            {
                _dumpGate.Release();
            }
        }

        internal static async Task<(bool required,string key)> ReadBackupPolicyAsync(string connection, CancellationToken cancel = default(CancellationToken))
        {
            using (var db = CommonFunctions.CreatePgConnection(connection))
            using (var cmd = new NpgsqlCommand("SELECT p.required,k.public_key FROM public.oqs_auth_policy p LEFT JOIN public.oqs_backup_config k USING(singleton) WHERE p.singleton", db))
            {
                await db.OpenAsync(cancel).ConfigureAwait(false);
                using (var reader = await cmd.ExecuteReaderAsync(cancel).ConfigureAwait(false))
                {
                    if (!await reader.ReadAsync(cancel).ConfigureAwait(false)) throw new InvalidOperationException("バックアップ設定を確認できません。");
                    var key = reader.IsDBNull(1) ? null : reader.GetString(1);
                    if (key != null && string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("施設鍵が不正です。");
                    return (reader.GetBoolean(0),key);
                }
            }
        }

        /// <summary>pg_dump 実行（.NET 4.8 対応、UI非依存）</summary>
        public static async Task<bool> RunPgDumpAsync(
            string outFile, string host, int port, string user, string database, string password, CancellationToken cancel, bool includeMasters = true)
        {
            string connection = new NpgsqlConnectionStringBuilder { Host = host, Port = port, Username = user, Password = password, Database = database }.ConnectionString;
            var policy = await ReadBackupPolicyAsync(connection, cancel).ConfigureAwait(false);
            string publicKey = policy.key;
            if (policy.required && publicKey == null)
                throw new InvalidOperationException("「鍵の管理」でパスフレーズ付きの復旧用キーファイルを作成してください。");

            // サーバーのメジャーバージョンに合わせた実行ファイルを探す
            string pgDumpPath = await FindPgExecutableAsync("pg_dump.exe", host, port, user, password).ConfigureAwait(false);
            if (string.IsNullOrEmpty(pgDumpPath) || !File.Exists(pgDumpPath))
            {
                await AddLogAsync($"[Backup] pg_dump が見つかりません");
                return false;
            }

            var sb = new StringBuilder();
            sb.AppendFormat("-h {0} -p {1} -U {2} ", EscapeArg(host), port, EscapeArg(user));
            sb.Append("-F c -Z 9 --no-owner --no-privileges ");

            if (!includeMasters)
            {
                foreach (string table in new[] { "sgml_*", "drug_code_map", "drug_code_map_version", "drug_contraindication", "drug_medis_generic" })
                    sb.Append("--exclude-table=").Append(EscapeArg("public." + table)).Append(" ");
            }
            sb.Append(EscapeArg(database));

            var psi = new ProcessStartInfo
            {
                FileName = pgDumpPath, // PATH未設定なら絶対パス指定に変更
                Arguments = sb.ToString(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            // パスワードは環境変数で渡す（コマンドラインに残さない）
            if (!string.IsNullOrEmpty(password))
                psi.EnvironmentVariables["PGPASSWORD"] = password;
            ConfigurePgTls(psi);

            if (publicKey == null && outFile.EndsWith(".backup.oqs",StringComparison.OrdinalIgnoreCase)) outFile = Path.ChangeExtension(outFile,null);
            string pending = outFile + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                using (var output = new FileStream(pending, FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using (var proc = new Process { StartInfo = psi })
                {
                    proc.Start();
                    try
                    {
                        using (cancel.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) { } }))
                        {
                            var errors = proc.StandardError.ReadToEndAsync();
                            if (publicKey == null) await proc.StandardOutput.BaseStream.CopyToAsync(output,81920,cancel);
                            else await Task.Run(() => BackupCipher.Encrypt(proc.StandardOutput.BaseStream,output,publicKey));
                            proc.WaitForExit(); await errors; cancel.ThrowIfCancellationRequested();
                            if (proc.ExitCode != 0) return false;
                            output.Flush(true);
                        }
                    }
                    finally { if (!proc.HasExited) { proc.Kill(); proc.WaitForExit(); } }
                }
                File.Move(pending,outFile);
                return true;
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        /// <summary>
        /// 指定したホストの PostgreSQL サーバーからメジャーバージョンを取得します。失敗時は null を返します。
        /// </summary>
        public static async Task<int?> GetPgServerMajorVersionAsync(string host, int port, string user, string password, string database = "postgres", int timeoutSeconds = 5)
        {
            try
            {
                var csb = new NpgsqlConnectionStringBuilder()
                {
                    Host = host,
                    Port = port,
                    Username = user,
                    Password = password,
                    Database = database,
                    Timeout = timeoutSeconds
                };

                using (var conn = CommonFunctions.CreatePgConnection(csb.ConnectionString))
                {
                    await conn.OpenAsync();
                    using (var cmd = new NpgsqlCommand("SHOW server_version", conn))
                    {
                        var obj = await cmd.ExecuteScalarAsync();
                        if (obj == null) return null;
                        var ver = obj.ToString();
                        // 先頭の数字列を取り出す（例: "13.3" -> "13", "10.12" -> "10"）
                        var m = System.Text.RegularExpressions.Regex.Match(ver ?? "", "^(\\d+)");
                        if (m.Success && int.TryParse(m.Groups[1].Value, out int major))
                            return major;
                        return null;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// アプリ内の付属 pgsql フォルダ構成（例: pgsql\17\bin\foo.exe, pgsql\bin\foo.exe）を優先して実行ファイルを探します。
        /// サーバーのメジャーバージョンが取得できればそれに対応するサブフォルダを最優先で試します。
        /// 見つからなければ null を返します。
        /// </summary>
        public static async Task<string> FindPgExecutableAsync(string exeName, string host, int port, string user, string password)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            int? major = await GetPgServerMajorVersionAsync(host, port, user, password).ConfigureAwait(false);

            // マッピングルール：
            // - 取得失敗 -> デフォルト 18
            // - major >= 18 -> use 18
            // - major <= 16 -> use 16
            // - otherwise use reported major (e.g. 17)
            int mappedMajor;
            if (!major.HasValue)
            {
                mappedMajor = 18;
            }
            else if (major.Value >= 18)
            {
                mappedMajor = 18;
            }
            else if (major.Value <= 16)
            {
                mappedMajor = 16;
            }
            else
            {
                mappedMajor = major.Value;
            }

            // まずマッピングしたメジャーバージョンのディレクトリを試す
            var pMapped = Path.Combine(baseDir, "pgsql", mappedMajor.ToString(), "bin", exeName);
            if (File.Exists(pMapped)) return pMapped;

            // 次にサブフォルダに実際の major がある場合（安全策）を試す
            if (major.HasValue)
            {
                var pActual = Path.Combine(baseDir, "pgsql", major.Value.ToString(), "bin", exeName);
                if (File.Exists(pActual)) return pActual;
            }

            // 従来の既定パス（例: pgsql\bin）を最後に試す
            var path2 = Path.Combine(baseDir, "pgsql", "bin", exeName);
            if (File.Exists(path2)) return path2;

            return null;
        }


        private static void CleanupOldBackups(string folder, Action<string> log)
        {
            try
            {
                foreach (var file in GetBackupFiles(folder))
                {
                    var age = DateTime.Now - File.GetLastWriteTime(file);
                    if (age > Retention)
                    {
                        try
                        {
                            File.Delete(file);
                            SafeLog(log, "[Backup] 旧ファイル削除: " + Path.GetFileName(file) + " (" + age.Days + "日経過)");
                        }
                        catch (Exception ex)
                        {
                            SafeLog(log, "[Backup] 削除失敗: " + file + " : " + ex.Message);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SafeLog(log, "[Backup] クリーンアップ失敗: " + ex.Message);
            }
        }

        private static string[] GetBackupFiles(string folder)
        {
            return Directory.GetFiles(folder, $"{PGdatabaseName}_*.backup*")
                .Where(f => f.EndsWith(".backup",StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".backup.oqs",StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        private static DateTime? GetLatestBackupTime(string folder)
        {
            var files = GetBackupFiles(folder);
            if (files.Length == 0) return null;
            return files.Select(f => File.GetLastWriteTime(f)).Max();
        }

        private static string EscapeArg(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        private static void SafeLog(Action<string> log, string msg)
        {
            if (log != null) log(msg);
        }


        /// <summary>
        /// .backup(-Fc/-Ft/-Fd)の内容一覧を取得。tablesOnly/dataOnlyで簡易フィルタ可能。
        /// </summary>
        public static async Task<string[]> ListDumpContents(
             string backupPath,
             string password,
             bool tablesOnly = false,
             bool dataOnly = false)
        {
            if (string.IsNullOrWhiteSpace(backupPath) ||
                (!File.Exists(backupPath) && !Directory.Exists(backupPath)))
                throw new FileNotFoundException("バックアップファイル/ディレクトリが見つかりません。", backupPath);

            // 実行ファイルはサーバーのメジャーバージョンに合わせて探索
            string exe = await FindPgExecutableAsync("pg_restore.exe", Properties.Settings.Default.PGaddress, Properties.Settings.Default.PGport, Properties.Settings.Default.PGuser, password).ConfigureAwait(false);
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                await AddLogAsync($"[Restore] pg_restore が見つかりません");
                return null;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"-l \"{backupPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            if (!string.IsNullOrEmpty(password))
                psi.EnvironmentVariables["PGPASSWORD"] = password;
            ConfigurePgTls(psi);

            using (var p = new Process { StartInfo = psi, EnableRaisingEvents = false })
            {
                p.Start();

                // 出力を非同期で読み取り
                var stdOutTask = p.StandardOutput.ReadToEndAsync();
                var stdErrTask = p.StandardError.ReadToEndAsync();

                // .NET 4.8 では WaitForExitAsync が無いのでスレッド上で待機
                await Task.Run(new Action(p.WaitForExit));

                var stdout = await stdOutTask.ConfigureAwait(false);
                var stderr = await stdErrTask.ConfigureAwait(false);

                if (p.ExitCode != 0)
                    throw new InvalidOperationException("pg_restore -l 失敗: " + stderr);

                var lines = stdout.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

                if (dataOnly)
                    return lines.Where(l => l.Contains("TABLE DATA")).ToArray();

                if (tablesOnly)
                    return lines.Where(l => l.Contains(" TABLE ") || l.Contains("TABLE DATA")).ToArray();

                return lines; // 全オブジェクト
            }
        }
    }
        
}


