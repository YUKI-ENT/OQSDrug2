-- 接続ユーザーで BEGIN READ ONLY; SET LOCAL ROLE oqs_analytics; SET LOCAL search_path=pg_catalog;
-- の後に実行し、最後は ROLLBACK。アプリも同じ検査を各実行直前に行う。
SELECT CASE
WHEN current_user <> 'oqs_analytics' OR current_setting('transaction_read_only') <> 'on'
    THEN '分析ロールまたは読み取り専用設定を確認してください。'
-- 接続元にかかわらず、切り替え後のロールには同じ制限を適用する。
WHEN NOT EXISTS (
    SELECT FROM pg_roles r WHERE r.rolname=current_user
      AND NOT (r.rolsuper OR r.rolcanlogin OR r.rolinherit OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication OR r.rolbypassrls)
      AND NOT EXISTS (SELECT FROM pg_auth_members WHERE member=r.oid))
    THEN '分析ロールの属性・所属を確認してください。'
-- 移行期間中は postgres スーパーユーザーに限り明示的な所属を不要とする。
WHEN current_setting('server_version_num')::int < 160000 OR NOT EXISTS (
    SELECT FROM pg_roles u WHERE u.rolname=session_user AND (
        (u.rolname='postgres' AND u.rolsuper)
        OR (NOT (u.rolsuper OR u.rolcreaterole OR u.rolcreatedb OR u.rolreplication OR u.rolbypassrls)
            AND EXISTS (SELECT FROM pg_auth_members a
                        WHERE a.member=u.oid AND a.roleid=current_user::regrole
                          AND a.set_option AND NOT a.inherit_option AND NOT a.admin_option))))
    THEN '接続ユーザーの属性と分析ロールへの所属設定を確認してください。'
WHEN has_database_privilege(current_database(),'TEMP')
    THEN '分析DBは設定済みですが、分析ロールに一時テーブル作成権限があります。DB管理者が PUBLIC を含む TEMP 権限を確認してください。'
WHEN has_database_privilege(current_database(),'CREATE') OR
     EXISTS (SELECT FROM pg_namespace WHERE has_schema_privilege(oid,'CREATE'))
    THEN '分析ロールに作成権限があります。DB管理者が PUBLIC を含む CREATE 権限を確認してください。'
WHEN NOT has_schema_privilege('analytics','USAGE') OR
     NOT has_table_privilege('analytics.v_drug_analytics','SELECT') OR
     NOT EXISTS (SELECT FROM pg_class WHERE oid='analytics.v_drug_analytics'::regclass
        AND relkind='v' AND 'security_barrier=true'=ANY(reloptions))
    THEN '分析用VIEWと参照権限を確認してください。'
WHEN EXISTS (
    SELECT FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
    WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname !~ '^pg_(toast|temp)'
      AND c.relkind IN ('r','p','v','m','f','S') AND (
        c.relowner=current_user::regrole OR
        has_table_privilege(c.oid,'INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER') OR
        has_any_column_privilege(c.oid,'INSERT,UPDATE,REFERENCES') OR
        (c.oid <> 'analytics.v_drug_analytics'::regclass AND has_any_column_privilege(c.oid,'SELECT')) OR
        CASE WHEN c.relkind='S' THEN has_sequence_privilege(c.oid,'USAGE') ELSE false END))
    THEN '分析用VIEW以外の参照権限または更新権限があります。'
WHEN EXISTS (
    SELECT FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
    WHERE (n.nspname NOT IN ('pg_catalog','information_schema') OR
           (n.nspname='pg_catalog' AND p.proname IN
           ('pg_read_file','pg_read_binary_file','pg_ls_dir','pg_stat_file','lo_import','lo_export','pg_reload_conf')))
      AND has_schema_privilege(n.oid,'USAGE') AND has_function_privilege(p.oid,'EXECUTE')
      AND p.prorettype <> 'trigger'::regtype)
    THEN '分析ロールから実行できるユーザー定義関数があります。PUBLIC の EXECUTE 権限も確認してください。'
ELSE '' END
