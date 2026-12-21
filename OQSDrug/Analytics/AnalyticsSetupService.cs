using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace OQSDrug.Analytics
{
    internal static class AnalyticsSetupService
    {
        // 参照だけで判定する。確認ダイアログの表示中はDB接続もロックも保持しない。
        private const string InspectSql = @"
            WITH objects AS (
                SELECT to_regnamespace('analytics') AS ns,
                       to_regrole('oqs_analytics') AS role_id
            ), installed AS (
                SELECT objects.*,
                       (SELECT oid FROM pg_class WHERE relnamespace=ns AND relname='v_drug_analytics' AND relkind='v') AS view_id
                FROM objects
            )
            SELECT CASE
                WHEN ns IS NULL AND role_id IS NULL THEN 'install'
                WHEN ns IS NULL OR role_id IS NULL THEN 'conflict'
                WHEN obj_description(ns,'pg_namespace') = 'OQSDrug Analytics v0' THEN 'upgrade'
                WHEN obj_description(ns,'pg_namespace') IS DISTINCT FROM 'OQSDrug Analytics v1' THEN 'conflict'
                WHEN NOT EXISTS (SELECT FROM pg_class WHERE relnamespace=ns AND relname='patient_salt' AND relkind='r') THEN 'salt'
                WHEN view_id IS NULL THEN 'repair'
                WHEN NOT has_schema_privilege(role_id,ns,'USAGE')
                  OR NOT has_table_privilege(role_id,view_id,'SELECT')
                  THEN 'repair'
                WHEN EXISTS (SELECT FROM pg_database d,
                    LATERAL aclexplode(coalesce(d.datacl,acldefault('d',d.datdba))) acl
                    WHERE d.datname=current_database() AND acl.grantee=0 AND acl.privilege_type='TEMPORARY')
                    THEN 'temp'
                ELSE 'ready' END
            FROM installed";

        internal static async Task<bool> EnsureAsync(Func<string, bool> confirm, CancellationToken token)
        {
            var service = AppAuthentication.Service;
            var actor = AppAuthentication.Current;
            string state = await Task.Run(() => CheckAsync(service, actor, null, token), token);
            token.ThrowIfCancellationRequested();
            if (state == "ready") return true;
            if (state == "install" && !confirm(
                "分析専用ロール oqs_analytics、analytics スキーマ、仮名化用の秘密値、分析用VIEWを作成し、参照権限を設定します。\n\n" +
                "既存の薬歴は変更しません。一時テーブルの権限調整が必要な場合は別途確認します。\n\n" +
                "今後、分析用VIEWのバージョン更新と不足した参照権限の補修は自動で行います。\n\n" +
                "このDBで初期設定を実行しますか？"))
                return false;

            token.ThrowIfCancellationRequested();
            if (state != "temp")
                state = await Task.Run(() => CheckAsync(service, actor, state, token), token);
            if (state != "temp") return true;
            token.ThrowIfCancellationRequested();
            if (!confirm("分析を利用するには、このデータベースで全員に共通の「一時テーブルを作る権限」を解除する必要があります。\n\n" +
                "postgres と個別に権限がある利用者は引き続き使えます。他の一般ユーザーや連携ソフトは一時テーブルを作れなくなる場合があります。\n" +
                "既存の薬歴や他のデータベースは変更しません。\n\nこの設定を自動で変更しますか？"))
                return false;
            return await Task.Run(() => CheckAsync(service, actor, "temp", token), token) == "ready";
        }

        private static async Task<string> CheckAsync(AuthenticationService service, AppUser actor,
            string requested, CancellationToken token)
        {
            string action = "analytics.setup." + (requested ?? "check");
            service.Audit(actor, action, admin:true);
            try
            {
                string finalState;
                using (var db = service.CreateAnalyticsConnection())
                {
                    await db.OpenAsync(token);
                    if (db.PostgreSqlVersion.Major < 16)
                        throw new AnalyticsException("分析には PostgreSQL 16 以上が必要です。");
                    using (var tx = db.BeginTransaction())
                    using (var cmd = new NpgsqlCommand("",db,tx))
                    {
                        cmd.CommandText = (requested == null ? "SET TRANSACTION READ ONLY; " : "") +
                            "SET LOCAL search_path=pg_catalog; SET LOCAL lock_timeout='3s'; SET LOCAL statement_timeout='30s'";
                        await cmd.ExecuteNonQueryAsync(token);
                        if (requested != null)
                        {
                            cmd.CommandText = "SELECT pg_advisory_xact_lock(1510819986)";
                            await cmd.ExecuteNonQueryAsync(token);
                        }
                        cmd.CommandText = InspectSql;
                        string state = (string)await cmd.ExecuteScalarAsync(token);
                        if (state == "conflict")
                            throw new AnalyticsException("同名ロール・スキーマの競合、または未対応の分析DBバージョンです。上書きせず停止しました。");
                        if (state == "salt")
                            throw new AnalyticsException("仮名化用テーブルがありません。再生成せず停止しました。バックアップを確認してください。");
                        if (requested == null || state == "ready") return state;
                        if (state == "temp" && requested != "temp") return state;
                        if (state != requested)
                            throw new AnalyticsException("確認中にDBの状態が変わりました。接続・権限確認をやり直してください。");

                        // 現在の接続先だけを対象にする。識別子はDB側で引用する。
                        if (state == "temp")
                            cmd.CommandText = @"DO $temp$ BEGIN
                                IF NOT pg_has_role(current_user, (SELECT datdba FROM pg_database
                                    WHERE datname=current_database()), 'USAGE') THEN
                                    RAISE insufficient_privilege;
                                END IF;
                                EXECUTE format('REVOKE TEMPORARY ON DATABASE %I FROM PUBLIC', current_database());
                            END $temp$;";
                        else
                        {
                            using (var stream = typeof(AnalyticsSetupService).Assembly.GetManifestResourceStream("Analytics.Setup.sql"))
                            using (var reader = new StreamReader(stream))
                                cmd.CommandText = reader.ReadToEnd();
                        }
                        await cmd.ExecuteNonQueryAsync(token);
                        cmd.CommandText = InspectSql;
                        finalState = (string)await cmd.ExecuteScalarAsync(token);
                        if (finalState != "ready" && !(state != "temp" && finalState == "temp"))
                            throw new AnalyticsException("分析用の設定を確認できなかったため変更を取り消しました。");
                        token.ThrowIfCancellationRequested();
                        tx.Commit();
                    }
                }
                service.Audit(actor, action + ".ok", admin:true);
                return finalState;
            }
            catch (Exception ex)
            {
                if (requested != null) service.Audit(actor, action + ".failed", admin:true);
                if (ex is PostgresException pg)
                {
                    if (pg.SqlState == "42501")
                        throw new AnalyticsException("分析DBの設定権限がありません。DB管理者に初期設定または更新を依頼してください。");
                    if (pg.SqlState == "42P01" || pg.SqlState == "42703")
                        throw new AnalyticsException("薬歴・薬剤マスタのテーブルや列を確認し、マスタ更新後に再試行してください。");
                    throw new AnalyticsException("分析DBの設定を完了できませんでした。所有者・ロール・既存の定義を確認してください。 [" + pg.SqlState + "]");
                }
                throw;
            }
        }
    }
}
