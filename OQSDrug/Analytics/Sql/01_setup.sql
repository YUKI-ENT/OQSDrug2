-- OQSDrug 専用。アプリに埋め込む固定SQL。単一のDO文で一括適用する。
DO $setup$
DECLARE
    schema_id oid;
    marker text;
    view_id oid;
    salt_id oid;
BEGIN
    PERFORM pg_catalog.set_config('search_path', 'pg_catalog', true);
    PERFORM pg_catalog.set_config('lock_timeout', '3s', true);
    PERFORM pg_advisory_xact_lock(1510819986);
    schema_id := to_regnamespace('analytics');
    IF schema_id IS NULL THEN
        -- 同名の既存ロールがあれば CREATE ROLE で停止し、他DBの権限を流用しない。
        CREATE ROLE oqs_analytics NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
        CREATE SCHEMA analytics;
        REVOKE ALL ON SCHEMA analytics FROM PUBLIC;
        CREATE TABLE analytics.patient_salt (
            singleton boolean PRIMARY KEY CHECK (singleton),
            salt uuid NOT NULL DEFAULT gen_random_uuid()
        );
        INSERT INTO analytics.patient_salt (singleton) VALUES (true);
        REVOKE ALL ON analytics.patient_salt FROM PUBLIC, oqs_analytics;
    ELSE
        marker := obj_description(schema_id, 'pg_namespace');
        IF marker IS NULL OR marker NOT IN ('OQSDrug Analytics v0', 'OQSDrug Analytics v1') THEN
            RAISE EXCEPTION 'Unknown analytics schema version';
        END IF;
        IF NOT EXISTS (SELECT FROM pg_namespace WHERE oid=schema_id AND nspowner=current_user::regrole)
           OR NOT EXISTS (SELECT FROM pg_roles r WHERE rolname='oqs_analytics'
               AND NOT (rolsuper OR rolcanlogin OR rolinherit OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls)
               AND NOT EXISTS (SELECT FROM pg_auth_members WHERE member=r.oid)) THEN
            RAISE EXCEPTION 'Unexpected schema owner or analytics role';
        END IF;
        salt_id := to_regclass('analytics.patient_salt');
        IF NOT EXISTS (SELECT FROM pg_class WHERE oid=salt_id AND relkind='r' AND relowner=current_user::regrole) THEN
            RAISE EXCEPTION 'Missing or invalid patient salt table';
        END IF;
        IF (SELECT count(*) FROM analytics.patient_salt) <> 1 THEN
            RAISE EXCEPTION 'Missing or invalid patient salt';
        END IF;
        view_id := to_regclass('analytics.v_drug_analytics');
        IF view_id IS NOT NULL AND NOT EXISTS (SELECT FROM pg_class WHERE oid=view_id
            AND relkind='v' AND relowner=current_user::regrole) THEN
            RAISE EXCEPTION 'Unexpected analytics view owner or type';
        END IF;
    END IF;

    IF view_id IS NULL OR marker IS DISTINCT FROM 'OQSDrug Analytics v1' THEN
        CREATE OR REPLACE VIEW analytics.v_drug_analytics WITH (security_barrier = true) AS
        WITH history AS (
            SELECT h.*,
                CASE WHEN trim(h.metrmonth) ~ '^[1-9][0-9]{3}(0[1-9]|1[012])$'
                    THEN trim(h.metrmonth) END AS ym,
                substring(trim(h.metrdihcd),3,1) = '4' AS pharmacy
            FROM public.drug_history h WHERE h.revised IS NOT TRUE
        )
        SELECT
            encode(sha256(convert_to(s.salt::text || ':' || h.ptidmain::text, 'UTF8')), 'hex') AS patient_key,
            h.ym AS record_month,
            left(h.ym,4)::integer AS record_year,
            left(h.ym,4)::integer - CASE WHEN right(h.ym,2) < '04' THEN 1 ELSE 0 END AS fiscal_year,
            nullif(trim(CASE WHEN h.pharmacy THEN h.prlshcd ELSE h.metrdihcd END),'') AS institution_code,
            nullif(trim(CASE WHEN h.pharmacy THEN h.prlshnm ELSE h.metrdihnm END),'') AS institution_name,
            CASE WHEN h.pharmacy THEN nullif(trim(h.metrdihcd),'') END AS pharmacy_code,
            h.prisorg, h.source,
            h.drugc AS drug_code, h.drugn AS drug_name, h.ingren AS ingredient_name,
            nullif(trim(m.yj_code),'') AS yj_code,
            CASE WHEN length(trim(m.yj_code)) >= 7 THEN left(trim(m.yj_code),7) END AS yj7,
            left(nullif(trim(m.yj_code),''),3) AS yj3,
            left(nullif(trim(m.yj_code),''),4) AS yj4,
            m.is_generic, h.qua1 AS daily_quantity, h.times AS prescription_days,
            nullif(trim(h.unit),'') AS unit, h.qua1::numeric * h.times AS total_quantity
        FROM history h CROSS JOIN analytics.patient_salt s
        LEFT JOIN public.drug_code_map m ON m.drugc = h.drugc;
        REVOKE ALL ON analytics.v_drug_analytics FROM PUBLIC;
        COMMENT ON SCHEMA analytics IS 'OQSDrug Analytics v1';
    END IF;
    IF NOT has_schema_privilege('oqs_analytics','analytics','USAGE') THEN
        GRANT USAGE ON SCHEMA analytics TO oqs_analytics;
    END IF;
    IF NOT has_table_privilege('oqs_analytics','analytics.v_drug_analytics','SELECT') THEN
        GRANT SELECT ON analytics.v_drug_analytics TO oqs_analytics;
    END IF;
END
$setup$;

-- 以下は実行例。既存権限・他アプリへの影響を確認してから管理者が個別に実施。
-- postgres スーパーユーザーへのロール付与は不要。以下の oqs_app は一般ログイン移行時の例。
-- GRANT oqs_analytics TO oqs_app WITH INHERIT FALSE, SET TRUE;
-- GRANT TEMPORARY ON DATABASE "OQSDrug_data" TO oqs_app;
-- REVOKE TEMPORARY ON DATABASE "OQSDrug_data" FROM PUBLIC;
-- REVOKE CREATE ON SCHEMA public FROM PUBLIC;
