-- 管理者による導入前の読み取り専用確認用。患者データや認証情報を取得しない。
BEGIN READ ONLY;
SET LOCAL search_path = pg_catalog;
SELECT current_database() AS db, current_setting('server_version') AS server_version,
       current_setting('server_version_num')::integer >= 160000 AS supported,
       to_regrole('oqs_analytics') IS NOT NULL AS role_already_exists,
       to_regnamespace('analytics') IS NOT NULL AS schema_already_exists;

-- 欠落列があれば VIEW 作成前に確認する。
WITH required(rel, names) AS (
    VALUES ('public.drug_history','ptidmain metrmonth metrdihcd metrdihnm prlshcd prlshnm prisorg source drugc drugn ingren qua1 times unit revised'),
           ('public.drug_code_map','drugc yj_code is_generic')
)
SELECT rel, col AS missing_column FROM required CROSS JOIN LATERAL unnest(string_to_array(names,' ')) AS t(col)
WHERE NOT EXISTS (
    SELECT FROM pg_attribute WHERE attrelid=to_regclass(rel) AND attname=col AND NOT attisdropped
);

-- PUBLIC による TEMP 権限等の変更前に既存利用者への影響を調査する。
SELECT rolname, rolsuper, rolcreaterole, rolcreatedb, rolreplication, rolbypassrls,
       has_database_privilege(oid,current_database(),'TEMP') AS can_temp,
       has_schema_privilege(oid,'public','CREATE') AS can_create_public
FROM pg_roles WHERE rolcanlogin ORDER BY rolname;
SELECT n.nspname, p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND p.prorettype <> 'trigger'::regtype
AND EXISTS (SELECT FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
            WHERE a.grantee=0 AND a.privilege_type='EXECUTE');
ROLLBACK;
