using System;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace OQSDrug.Analytics
{
    internal sealed class AnalyticsResult
    {
        internal DataTable Table = new DataTable();
        internal string Limit;
        internal long Milliseconds;
        internal string QueryId;
        internal string[] Institutions;
        internal string FunctionWarning;
    }

    internal sealed class AnalyticsException : Exception
    {
        internal AnalyticsException(string message) : base(message) { }
    }

    internal static class AnalyticsQueryService
    {
        private static string Verification()
        {
            using (var stream = typeof(AnalyticsQueryService).Assembly.GetManifestResourceStream("Analytics.Verify.sql"))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }

        internal static Task<AnalyticsResult> RunAsync(string input, int rows, int seconds, CancellationToken token)
            => ExecuteAsync(input,null,rows,seconds,token);

        internal static Task<AnalyticsResult> SearchAsync(PresetQuery query, int rows, int seconds, CancellationToken token)
            => ExecuteAsync("",query ?? throw new ArgumentNullException(nameof(query)),rows,seconds,token);

        private static string Fingerprint(string sql)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(sql))).Replace("-", "");
        }

        internal static Task<AnalyticsResult> InstitutionsAsync(int seconds, CancellationToken token)
            => ExecuteAsync("", null, 1, seconds, token, true);

        private static Task<AnalyticsResult> ExecuteAsync(string input, PresetQuery preset, int rows, int seconds, CancellationToken token, bool institutions=false)
        {
            return Task.Run(async () =>
            {
                if (rows < 1 || rows > 10000 || seconds < 1 || seconds > 30)
                    throw new AnalyticsException("取得行数または制限時間が範囲外です。");
                bool requiresAdmin = input.Length != 0;
                string id = requiresAdmin ? Fingerprint(input) : preset?.Group.ToString() ?? "";
                var service = AppAuthentication.Service;
                var user = AppAuthentication.Current;
                var watch = Stopwatch.StartNew();
                var action = institutions ? "analytics.institutions" : preset != null ? "analytics.search" : requiresAdmin ? "analytics.sql" : "analytics.check";
                service.Audit(user, action, id, requiresAdmin);
                var state = "failed";
                var result = new AnalyticsResult { QueryId = id };
                try
                {
                    var sql = input.Length == 0 ? null : SqlValidationService.Compile(input);
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                    using (var db = service.CreateAnalyticsConnection())
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(seconds + 5));
                        await db.OpenAsync(timeout.Token);
                        if (db.PostgreSqlVersion.Major < 16)
                            throw new AnalyticsException("分析用ロールの所属設定を確認するには PostgreSQL 16 以上が必要です。");
                        using (var tx = db.BeginTransaction())
                        using (var cmd = new NpgsqlCommand("", db, tx) { CommandTimeout = seconds + 5 })
                        {
                            cmd.CommandText = @"SET TRANSACTION READ ONLY;
                                SET LOCAL search_path = pg_catalog;
                                SET LOCAL standard_conforming_strings = on;
                                SET LOCAL lock_timeout = '3s';
                                SET LOCAL statement_timeout = '" + seconds + @"s';
                                SET LOCAL ROLE oqs_analytics";
                            await cmd.ExecuteNonQueryAsync(timeout.Token);
                            cmd.CommandText = Verification();
                            using (var verification = await cmd.ExecuteReaderAsync(timeout.Token))
                            {
                                if (!await verification.ReadAsync(timeout.Token) || verification.IsDBNull(0) || verification.IsDBNull(1))
                                    throw new AnalyticsException("権限を確認できません。");
                                string error = verification.GetString(0);
                                if (error.Length != 0) throw new AnalyticsException(error);
                                string warning = verification.GetString(1);
                                if (warning.Length != 0)
                                {
                                    if (requiresAdmin) throw new AnalyticsException("SQL直接入力を中止しました。" + warning);
                                    result.FunctionWarning = warning;
                                }
                            }
                            if (preset != null)
                            {
                                sql = preset.Build(cmd);
                                id += " " + Fingerprint(sql);
                                result.QueryId = id;
                            }
                            if (institutions)
                            {
                                cmd.CommandText = @"SELECT DISTINCT institution_name FROM analytics.v_drug_analytics
                                                    WHERE institution_name IS NOT NULL AND institution_name <> ''";
                                var names = new System.Collections.Generic.List<string>();
                                using (var reader = await cmd.ExecuteReaderAsync(timeout.Token))
                                    while (await reader.ReadAsync(timeout.Token)) names.Add(reader.GetString(0));
                                result.Institutions = names.ToArray();
                            }
                            else if (sql != null)
                            {
                                cmd.CommandText = "SELECT * FROM (" + sql + ") AS result LIMIT " + (rows + 1);
                                using (var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, timeout.Token))
                                    await ReadAsync(reader, result, rows, timeout.Token);
                            }
                            tx.Rollback();
                        }
                    }
                    token.ThrowIfCancellationRequested();
                    state = "ok";
                    return result;
                }
                catch (OperationCanceledException)
                {
                    state = token.IsCancellationRequested ? "cancel" : "timeout";
                    throw;
                }
                catch (PostgresException ex)
                {
                    state = ex.SqlState == "57014" ? "timeout" : "failed";
                    if (ex.SqlState == "57014" || ex.SqlState == "55P03")
                        throw new AnalyticsException("SQLの実行またはロック待ちが制限時間を超えました。");
                    if (ex.SqlState == "42501" || ex.SqlState == "42704" || ex.SqlState == "42P01" ||
                        ex.SqlState == "22023" || ex.SqlState == "3F000")
                        throw new AnalyticsException("分析ロール、VIEW、権限の設定を確認してください。 [" + ex.SqlState + "]");
                    throw new AnalyticsException("SQLを実行できません。列名・型・集計条件を確認してください。 [" + ex.SqlState + "]");
                }
                finally
                {
                    result.Milliseconds = watch.ElapsedMilliseconds;
                    service.Audit(user, action + "." + state,
                        $"{id} ms={result.Milliseconds} rows={result.Institutions?.Length ?? result.Table.Rows.Count} functionWarning={result.FunctionWarning != null}", requiresAdmin);
                }
            }, token);
        }

        private static async Task ReadAsync(NpgsqlDataReader r, AnalyticsResult result, int rows, CancellationToken token)
        {
            var table = result.Table;
            if (r.FieldCount > 64) throw new AnalyticsException("列数は64列以内にしてください。");
            for (int i = 0; i < r.FieldCount; i++)
            {
                string name = r.GetName(i);
                if (string.IsNullOrWhiteSpace(name) || name == "?column?") name = "列" + (i+1);
                string unique = name;
                for (int suffix = 2; table.Columns.Contains(unique); suffix++) unique = name + "_" + suffix;
                var type = r.GetFieldType(i);
                if (type != typeof(string) && type != typeof(int) && type != typeof(long) &&
                    type != typeof(double) && type != typeof(decimal) && type != typeof(bool) && type != typeof(short))
                    throw new AnalyticsException("未対応の結果型です。表示列を明示してください。");
                table.Columns.Add(unique, type);
            }
            long bytes = 0;
            while (await r.ReadAsync(token))
            {
                token.ThrowIfCancellationRequested();
                if (table.Rows.Count == rows) { result.Limit = "行数上限"; break; }
                var values = new object[r.FieldCount];
                for (int i = 0; i < values.Length; i++)
                {
                    values[i] = r.GetValue(i);
                    bytes += values[i] is string s ? Encoding.UTF8.GetByteCount(s) + 4 : 16;
                }
                if (bytes > 16 * 1024 * 1024) { result.Limit = "16 MB上限"; break; }
                table.Rows.Add(values);
            }
        }
    }
}
