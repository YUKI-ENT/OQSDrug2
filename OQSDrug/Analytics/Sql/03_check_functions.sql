-- 分析DBの接続ユーザーで実行。02_verify.sql と同じ条件で対象を全件表示する。
BEGIN READ ONLY;
SET LOCAL ROLE oqs_analytics;
SET LOCAL search_path=pg_catalog;
SELECT p.oid::regprocedure AS routine, e.extname AS extension_name,
       pg_get_userbyid(p.proowner) AS owner_name,
       EXISTS (SELECT FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
               WHERE a.grantee=0 AND a.privilege_type='EXECUTE') AS public_execute
    FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
    LEFT JOIN pg_depend d ON d.classid='pg_proc'::regclass AND d.objid=p.oid
        AND d.refclassid='pg_extension'::regclass AND d.deptype='e'
    LEFT JOIN pg_extension e ON e.oid=d.refobjid
    WHERE (n.nspname NOT IN ('pg_catalog','information_schema') OR
           (n.nspname='pg_catalog' AND p.proname IN
           ('pg_read_file','pg_read_binary_file','pg_ls_dir','pg_stat_file','lo_import','lo_export','pg_reload_conf')))
      AND has_schema_privilege(n.oid,'USAGE') AND has_function_privilege(p.oid,'EXECUTE')
      AND p.prorettype <> 'trigger'::regtype
      -- pg_trgm 本体の呼出者権限で動く C 関数だけを許容する。所属なし（NULL）は検査対象。
      AND (e.extname='pg_trgm' AND p.pronamespace=e.extnamespace
           AND p.prolang=(SELECT oid FROM pg_language WHERE lanname='c')
           AND p.probin='$libdir/pg_trgm' AND p.prokind='f'
           AND NOT p.prosecdef AND p.proconfig IS NULL) IS NOT TRUE
    ORDER BY n.nspname,p.proname,p.oid;
ROLLBACK;
