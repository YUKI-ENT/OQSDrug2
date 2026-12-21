using Npgsql;
using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace OQSDrug
{
    internal sealed class AppUser
    {
        internal string Id, DisplayName, Stamp;
        internal bool Administrator, TotpEnabled;
        internal string Method => TotpEnabled ? "password+totp" : "password";
    }

    // The connection is captured at login; changing application settings cannot redirect
    // the identity or audit database underneath an authenticated session.
    internal sealed partial class AuthenticationService
    {
        private readonly string connectionString;
        private readonly string sessionCA = Properties.Settings.Default.PGTlsCA ?? "";
        internal AuthenticationService(string connectionString) { this.connectionString = connectionString; }
        private NpgsqlConnection Open()
        {
            var conn = CommonFunctions.CreatePgConnection(connectionString, sessionCA);
            try { conn.Open(); return conn; } catch { conn.Dispose(); throw; }
        }
        private static NpgsqlCommand Command(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, params object[] pairs)
        {
            var cmd = new NpgsqlCommand(sql, conn, tx);
            for (int i = 0; i < pairs.Length; i += 2) cmd.Parameters.AddWithValue((string)pairs[i], pairs[i + 1] ?? DBNull.Value);
            return cmd;
        }
        private static void Execute(NpgsqlConnection c, NpgsqlTransaction t, string sql, params object[] pairs)
        { using (var cmd = Command(c, t, sql, pairs)) cmd.ExecuteNonQuery(); }
        // One short transaction serializes account mutations across all client PCs.
        private static void Lock(NpgsqlConnection c, NpgsqlTransaction t)
        { Execute(c, t, "SELECT pg_advisory_xact_lock(1510819985)"); }
        internal void Initialize()
        {
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c, t);
                Execute(c, t, @"CREATE TABLE IF NOT EXISTS public.oqs_app_users (
                    user_id varchar(64) PRIMARY KEY, display_name varchar(100) NOT NULL,
                    administrator boolean NOT NULL, enabled boolean NOT NULL DEFAULT true,
                    salt bytea NOT NULL, verifier bytea NOT NULL, iterations integer NOT NULL,
                    totp_secret text, last_totp_step bigint NOT NULL DEFAULT -1,
                    failures integer NOT NULL DEFAULT 0, locked_until timestamptz,
                    must_change_password boolean NOT NULL DEFAULT false,
                    stamp varchar(32) NOT NULL);
                    ALTER TABLE public.oqs_app_users ADD COLUMN IF NOT EXISTS backup_secret text;
                    CREATE TABLE IF NOT EXISTS public.oqs_auth_policy(singleton boolean PRIMARY KEY CHECK(singleton), required boolean NOT NULL);
                    INSERT INTO public.oqs_auth_policy SELECT true, EXISTS(SELECT 1 FROM public.oqs_app_users)
                        ON CONFLICT(singleton) DO NOTHING;
                    CREATE TABLE IF NOT EXISTS public.oqs_backup_config(singleton boolean PRIMARY KEY CHECK(singleton),public_key text NOT NULL);
                    CREATE TABLE IF NOT EXISTS public.oqs_app_audit (
                    id bigserial PRIMARY KEY, occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
                    user_id varchar(64) NOT NULL, terminal varchar(255) NOT NULL,
                    windows_user varchar(255) NOT NULL, action varchar(100) NOT NULL,
                    target varchar(128) NOT NULL, outcome varchar(32) NOT NULL,
                    auth_method varchar(32) NOT NULL);
                    CREATE INDEX IF NOT EXISTS oqs_app_audit_time ON public.oqs_app_audit(occurred_at);
                    CREATE OR REPLACE FUNCTION public.oqs_app_audit_immutable() RETURNS trigger
                    LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'Audit records are append-only'; END $$;
                    DROP TRIGGER IF EXISTS oqs_app_audit_immutable ON public.oqs_app_audit;
                    CREATE TRIGGER oqs_app_audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE
                    ON public.oqs_app_audit FOR EACH STATEMENT EXECUTE FUNCTION public.oqs_app_audit_immutable();");
                t.Commit();
            }
        }
        internal bool RequiresLogin()
        {
            using (var c = Open())
            using (var cmd = Command(c,null,"SELECT required FROM public.oqs_auth_policy WHERE singleton"))
                return (bool)cmd.ExecuteScalar();
        }

        internal void SetLoginRequired(AppUser administrator, bool required)
        {
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c,t);
                ValidateSession(c,t,administrator,true);
                Execute(c,t,"UPDATE public.oqs_auth_policy SET required=@required WHERE singleton", "required",required);
                Execute(c,t,"UPDATE public.oqs_app_users SET stamp=md5(stamp || random()::text)");
                Write(c,t,administrator.Id,required ? "authentication.enable" : "authentication.disable","","success",administrator.Method);
                t.Commit();
            }
        }
        private static string Stamp() => Guid.NewGuid().ToString("N");
        private static void ValidateIdentity(string id, string name)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || id.Any(c => !(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '.' && c != '_' && c != '-'))
                throw new InvalidOperationException("ユーザーIDは半角英小文字・数字・._-の1～64文字です。");
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100) throw new InvalidOperationException("表示名は1～100文字で入力してください。");
        }
        internal bool NeedsSetup()
        {
            using (var c = Open())
            {
                using (var table = Command(c, null, "SELECT to_regclass('public.oqs_app_users') IS NULL"))
                    if ((bool)table.ExecuteScalar()) return true;
                using (var cmd = Command(c, null, "SELECT NOT EXISTS(SELECT 1 FROM public.oqs_app_users)"))
                    return (bool)cmd.ExecuteScalar();
            }
        }
        internal void CreateUser(AppUser actor, string id, string name, string password, bool administrator)
        {
            id = (id ?? "").Trim().ToLowerInvariant();
            ValidateIdentity(id, name);
            AuthenticationCrypto.ValidatePassword(password);
            byte[] salt = AuthenticationCrypto.Random(32), material = AuthenticationCrypto.Derive(password, salt);
            try
            {
                using (var c = Open()) using (var t = c.BeginTransaction())
                {
                    Lock(c, t);
                    if (actor == null)
                    {
                        using (var cmd = Command(c, t, "SELECT EXISTS(SELECT 1 FROM public.oqs_app_users)"))
                            if ((bool)cmd.ExecuteScalar()) throw new InvalidOperationException("初期管理者は登録済みです。ログインしてください。");
                        administrator = true;
                    }
                    else ValidateSession(c, t, actor, true);
                    Execute(c, t, @"INSERT INTO public.oqs_app_users(user_id,display_name,administrator,salt,verifier,iterations,stamp,must_change_password)
                        VALUES(@id,@name,@admin,@salt,@hash,@iterations,@stamp,@change)", "id", id, "name", name.Trim(), "admin", administrator,
                        "salt", salt, "hash", material.Take(32).ToArray(), "iterations", AuthenticationCrypto.Iterations, "stamp", Stamp(), "change", actor != null);
                    Write(c, t, actor?.Id ?? id, "user.create", id, "success", actor?.Method ?? "setup");
                    t.Commit();
                }
            }
            finally { Array.Clear(material, 0, material.Length); }
        }
        internal sealed class TotpRequiredException : Exception { }
        internal AppUser Login(string id, string password, string code, out bool mustChange, string action = "login")
        {
            mustChange = false;
            id = (id ?? "").Trim().ToLowerInvariant();
            if (id.Length > 64 || password == null || password.Length > 256) throw new InvalidOperationException("認証に失敗しました。");
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c, t);
                byte[] salt = null, verifier = null;
                string secret = null;
                AppUser user = null;
                int iterations = AuthenticationCrypto.Iterations, failures = 0;
                long lastStep = -1;
                bool enabled = false, locked = false;
                DateTime now = DateTime.UtcNow;
                using (var cmd = Command(c, t, @"SELECT *, clock_timestamp() AS server_now,
                    COALESCE(locked_until > clock_timestamp(),false) AS locked FROM public.oqs_app_users WHERE user_id=@id FOR UPDATE", "id", id))
                using (var r = cmd.ExecuteReader())
                {
                    if (r.Read())
                    {
                        user = ReadUser(r); salt = (byte[])r["salt"]; verifier = (byte[])r["verifier"];
                        iterations = (int)r["iterations"]; failures = r["locked_until"] is DBNull ? (int)r["failures"] : 0;
                        secret = r["totp_secret"] as string; lastStep = (long)r["last_totp_step"];
                        enabled = (bool)r["enabled"]; locked = (bool)r["locked"];
                        now = ((DateTime)r["server_now"]).ToUniversalTime(); mustChange = (bool)r["must_change_password"];
                    }
                }
                byte[] material = AuthenticationCrypto.Derive(password, salt ?? new byte[32], iterations);
                try
                {
                    bool valid = user != null && enabled && !locked && AuthenticationCrypto.Equal(material.Take(32).ToArray(), verifier);
                    if (valid && secret != null)
                    {
                        if (action == "login" && code == null) throw new TotpRequiredException();
                        byte[] plain = AuthenticationCrypto.DecryptSecret(secret, material);
                        try { lastStep = AuthenticationCrypto.MatchTotp(plain, code, now, lastStep); valid = lastStep >= 0; }
                        finally { Array.Clear(plain, 0, plain.Length); }
                    }
                    if (!valid)
                    {
                        if (user != null && !locked)
                            Execute(c, t, @"UPDATE public.oqs_app_users SET failures=@fail,
                                locked_until=CASE WHEN @fail >= 5 THEN clock_timestamp()+interval '5 minutes' ELSE NULL END WHERE user_id=@id",
                                "fail", failures + 1, "id", id);
                        Write(c, t, id, action, "", "failure", "unverified");
                        t.Commit();
                        throw new InvalidOperationException("認証に失敗しました。入力内容を確認してください。連続失敗時は5分待って再試行してください。");
                    }
                    Execute(c, t, "UPDATE public.oqs_app_users SET failures=0,locked_until=NULL,last_totp_step=@step WHERE user_id=@id", "step", lastStep, "id", id);
                    Write(c, t, id, action, "", "success", user.Method);
                    t.Commit();
                    return user;
                }
                finally { Array.Clear(material, 0, material.Length); }
            }
        }
        private static AppUser ReadUser(NpgsqlDataReader r) => new AppUser {
            Id = (string)r["user_id"], DisplayName = (string)r["display_name"],
            Administrator = (bool)r["administrator"], Stamp = (string)r["stamp"], TotpEnabled = !(r["totp_secret"] is DBNull) };
        private static void ValidateSession(NpgsqlConnection c, NpgsqlTransaction t, AppUser actor, bool admin = false)
        {
            if (actor == null || (admin && !actor.Administrator)) throw new InvalidOperationException("この操作には権限がありません。");
            using (var cmd = Command(c, t, @"SELECT EXISTS(SELECT 1 FROM public.oqs_app_users
                WHERE user_id=@id AND enabled AND stamp=@stamp AND (NOT @admin OR administrator) AND NOT must_change_password)",
                "id", actor.Id, "stamp", actor.Stamp, "admin", admin))
                if (!(bool)cmd.ExecuteScalar()) throw new InvalidOperationException("認証状態が変更されました。アプリを終了して再ログインしてください。");
        }
        private static void Write(NpgsqlConnection c, NpgsqlTransaction t, string id, string action, string target, string outcome, string method)
        {
            Execute(c, t, @"INSERT INTO public.oqs_app_audit(user_id,terminal,windows_user,action,target,outcome,auth_method)
                VALUES(@id,@pc,@windows,@action,@target,@outcome,@method)", "id", id,
                "pc", Environment.MachineName, "windows", Environment.UserName, "action", action,
                "target", target ?? "", "outcome", outcome, "method", method);
        }
        internal void Audit(AppUser actor, string action, string target = "", bool admin = false)
        {
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                try { ValidateSession(c, t, actor, admin); }
                catch (InvalidOperationException)
                {
                    Write(c, t, actor?.Id ?? "", action, target, "denied", "unverified");
                    t.Commit(); throw;
                }
                Write(c, t, actor.Id, action, target, "requested", actor.Method);
                t.Commit();
            }
        }
        internal DataTable Users(AppUser actor)
        {
            Audit(actor, "user.list", admin: true);
            using (var c = Open()) using (var cmd = Command(c, null, @"SELECT user_id AS ID,display_name AS 表示名,
                administrator AS 管理者,enabled AS 有効,(totp_secret IS NOT NULL) AS TOTP FROM public.oqs_app_users ORDER BY user_id"))
            using (var r = cmd.ExecuteReader()) { var table = new DataTable(); table.Load(r); return table; }
        }
        internal DataTable AuditRecords(AppUser actor)
        {
            Audit(actor, "audit.view", admin: true);
            using (var c = Open()) using (var cmd = Command(c, null, @"SELECT * FROM public.oqs_app_audit ORDER BY id DESC LIMIT 1000"))
            using (var r = cmd.ExecuteReader()) { var table = new DataTable(); table.Load(r); return table; }
        }
        internal void DisableUser(AppUser actor, string target)
        {
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c, t); ValidateSession(c, t, actor, true);
                if (target == actor.Id) throw new InvalidOperationException("自分自身は無効化できません。");
                Execute(c, t, "UPDATE public.oqs_app_users SET enabled=false,stamp=@stamp WHERE user_id=@id", "stamp", Stamp(), "id", target);
                Write(c, t, actor.Id, "user.disable", target, "success", actor.Method); t.Commit();
            }
        }
        internal void EnableUser(AppUser actor, string target)
        {
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c, t); ValidateSession(c, t, actor, true);
                Execute(c, t, "UPDATE public.oqs_app_users SET enabled=true,stamp=@stamp WHERE user_id=@id", "stamp", Stamp(), "id", target);
                Write(c, t, actor.Id, "user.enable", target, "success", actor.Method); t.Commit();
            }
        }
        // Admin reset invalidates sessions and clears TOTP; the user must change the temporary password.
        internal void ResetPassword(AppUser actor, string target, string password)
        {
            AuthenticationCrypto.ValidatePassword(password);
            byte[] salt = AuthenticationCrypto.Random(32), material = AuthenticationCrypto.Derive(password, salt);
            try
            {
                using (var c = Open()) using (var t = c.BeginTransaction())
                {
                    Lock(c, t); ValidateSession(c, t, actor, true);
                    if (target == actor.Id) throw new InvalidOperationException("自分のパスワードは認証設定から変更してください。");
                    Execute(c, t, @"UPDATE public.oqs_app_users SET salt=@salt,verifier=@hash,iterations=@iterations,
                        backup_secret=NULL,totp_secret=NULL,last_totp_step=-1,failures=0,locked_until=NULL,stamp=@stamp,must_change_password=true WHERE user_id=@id",
                        "salt", salt, "hash", material.Take(32).ToArray(), "iterations", AuthenticationCrypto.Iterations, "stamp", Stamp(), "id", target);
                    Write(c, t, actor.Id, "user.password_reset_totp_cleared", target, "success", actor.Method); t.Commit();
                }
            }
            finally { Array.Clear(material, 0, material.Length); }
        }
        // Login is reused for reauthentication, so TOTP checks and lockout also apply here.
        internal void ChangeCredentials(AppUser actor, string password, string code, string newPassword, byte[] enrollSecret, string enrollCode, bool disableTotp)
        {
            bool ignored;
            var verified = Login(actor.Id, password, code, out ignored, "reauthenticate");
            if (verified.Stamp != actor.Stamp) throw new InvalidOperationException("認証状態が変更されました。再ログインしてください。");
            AuthenticationCrypto.ValidatePassword(newPassword);
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c, t);
                byte[] oldSalt; string oldSecret, backupSecret; int iterations; DateTime now;
                using (var cmd = Command(c, t, "SELECT *,clock_timestamp() AS server_now FROM public.oqs_app_users WHERE user_id=@id AND stamp=@stamp AND enabled FOR UPDATE", "id", actor.Id, "stamp", actor.Stamp))
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) throw new InvalidOperationException("認証状態が変更されました。");
                    backupSecret = r["backup_secret"] as string; oldSalt = (byte[])r["salt"]; iterations = (int)r["iterations"]; oldSecret = r["totp_secret"] as string;
                    now = ((DateTime)r["server_now"]).ToUniversalTime();
                }
                byte[] oldMaterial = AuthenticationCrypto.Derive(password, oldSalt, iterations);
                byte[] salt = AuthenticationCrypto.Random(32), material = AuthenticationCrypto.Derive(newPassword, salt);
                byte[] secret = null;
                try
                {
                    long step = -1;
                    if (enrollSecret != null)
                    {
                        if (oldSecret != null) throw new InvalidOperationException("既にTOTPが登録されています。");
                        step = AuthenticationCrypto.MatchTotp(enrollSecret, enrollCode, now, -1);
                        if (step < 0) throw new InvalidOperationException("登録用コードが一致しません。時刻と入力内容を確認してください。");
                        secret = (byte[])enrollSecret.Clone();
                    }
                    else if (!disableTotp && oldSecret != null)
                    {
                        secret = AuthenticationCrypto.DecryptSecret(oldSecret, oldMaterial);
                        // Keep the step consumed by reauthentication; password changes must not allow replay.
                        using (var cmd = Command(c, t, "SELECT last_totp_step FROM public.oqs_app_users WHERE user_id=@id", "id", actor.Id)) step = (long)cmd.ExecuteScalar();
                    }
                    if (backupSecret != null)
                    {
                        var key = AuthenticationCrypto.DecryptSecret(backupSecret, oldMaterial);
                        try { Execute(c,t,"UPDATE public.oqs_app_users SET backup_secret=@key WHERE user_id=@id","key",AuthenticationCrypto.EncryptSecret(key,material),"id",actor.Id); }
                        finally { Array.Clear(key,0,key.Length); }
                    }
                    string stamp = Stamp();
                    Execute(c, t, @"UPDATE public.oqs_app_users SET salt=@salt,verifier=@hash,iterations=@iterations,
                        totp_secret=@secret,last_totp_step=@step,must_change_password=false,stamp=@stamp WHERE user_id=@id",
                        "salt", salt, "hash", material.Take(32).ToArray(), "iterations", AuthenticationCrypto.Iterations,
                        "secret", secret == null ? (object)DBNull.Value : AuthenticationCrypto.EncryptSecret(secret, material), "step", step, "stamp", stamp, "id", actor.Id);
                    string action = enrollSecret != null ? "user.totp_enroll" : disableTotp ? "user.totp_disable" : "user.password_change";
                    Write(c, t, actor.Id, action, actor.Id, "success", secret == null ? "password" : "password+totp");
                    t.Commit(); actor.Stamp = stamp; actor.TotpEnabled = secret != null;
                }
                finally
                {
                    Array.Clear(oldMaterial, 0, oldMaterial.Length); Array.Clear(material, 0, material.Length);
                    if (secret != null) Array.Clear(secret, 0, secret.Length);
                }
            }
        }
    }

    internal static class AppAuthentication
    {
        internal static AuthenticationService Service;
        internal static AppUser Current;
        internal static AuthenticationService ConfiguredService()
        {
            var settings = Properties.Settings.Default;
            return new AuthenticationService(new NpgsqlConnectionStringBuilder { Host=settings.PGaddress, Port=settings.PGport,
                Username=settings.PGuser, Password=CommonFunctions.decodePassword(settings.PGpass),
                Database=CommonFunctions.PGdatabaseName, Timeout=5 }.ConnectionString);
        }

        internal static void CheckAccess(string action, string target = "", bool admin = false)
        {
            if (Current != null) { Service.Audit(Current,action,target,admin); return; }
            bool pgMaintenance = action.StartsWith("database.",StringComparison.Ordinal) || action == "backup.settings";
            if (Properties.Settings.Default.DBtype != "pg" && !pgMaintenance) return;
            var service = ConfiguredService();
            try
            {
                if (service.RequiresLogin()) throw new InvalidOperationException("職員認証が有効です。再起動してログインしてください。");
            }
            catch (PostgresException ex) when (ex.SqlState == "42P01" && action == "database.maintenance.open")
            {
                // A DB selected during MDB migration may predate the authentication schema.
                service.Initialize();
                if (service.RequiresLogin()) throw new InvalidOperationException("職員認証が有効です。再起動してログインしてください。");
            }
            catch (PostgresException ex) when (ex.SqlState == "3D000" &&
                (action == "database.maintenance.open" || action == "database.recreate" || action == "database.migrate"))
            {
                // Initial setup may create the target database before it has a policy.
            }
        }
        internal static Task RecordAsync(string action, long patientId = 0) => Task.Run(() =>
            CheckAccess(action, patientId > 0 ? patientId.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""));
        internal static async Task<bool> TryRecordAsync(System.Windows.Forms.IWin32Window owner, string action, long patientId = 0)
        {
            try { await RecordAsync(action, patientId); return true; }
            catch (Exception)
            {
                // Background refresh failures must not repeatedly open modal error dialogs.
                await CommonFunctions.AddLogAsync("[認証] 監査ログの保存・認証確認に失敗したため表示を中止しました。", fileOnly: true);
                return false;
            }
        }
        internal static bool TryAuthorize(System.Windows.Forms.IWin32Window owner, string action, bool admin = false)
        {
            try { CheckAccess(action, admin: admin); return true; }
            catch (Exception)
            {
                System.Windows.Forms.MessageBox.Show(owner, "認証・権限の確認または監査ログの保存に失敗したため、操作を中止しました。", "認証", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return false;
            }
        }
        internal static bool TryAuthorizePatient(System.Windows.Forms.IWin32Window owner, string action, long patientId)
        {
            try { CheckAccess(action, patientId > 0 ? patientId.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""); return true; }
            catch (Exception)
            {
                System.Windows.Forms.MessageBox.Show(owner, "認証確認・監査ログ保存に失敗したため操作を中止しました。"); return false;
            }
        }
    }
}
