using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using OQSDrug;

// The service is compiled directly so tests need no production UI or real app settings.
namespace OQSDrug
{
    public static class CommonFunctions
    {
        public const string PGdatabaseName = "oqs_auth_tests";
        public static string decodePassword(string value) => value;
        public static NpgsqlConnection CreatePgConnection(string value, string caFile) => new NpgsqlConnection(value);
        public static Task AddLogAsync(string message, bool fileOnly = false) => Task.CompletedTask;
    }
}

internal static class AuthenticationTests
{
    private static string connection;
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidOperationException) { return; }
        throw new Exception(message);
    }
    private static object Sql(string sql)
    {
        using (var c = new NpgsqlConnection(connection))
        { c.Open(); using (var cmd = new NpgsqlCommand(sql, c)) return cmd.ExecuteScalar(); }
    }
    private static DateTime Now() => ((DateTime)Sql("SELECT clock_timestamp()")).ToUniversalTime();
    private static long Step() => (long)(Now() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / 30;
    public static int Main()
    {
        try { Crypto(); Integration(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Crypto()
    {
        byte[] secret = Encoding.ASCII.GetBytes("12345678901234567890");
        long[] seconds = { 59, 1111111109, 1111111111, 1234567890, 2000000000, 20000000000 };
        string[] expected = { "94287082", "07081804", "14050471", "89005924", "69279037", "65353130" };
        for (int i = 0; i < seconds.Length; i++) Require(AuthenticationCrypto.Totp(secret, seconds[i] / 30, 8) == expected[i], "RFC 6238 test vector failed");
        Require(AuthenticationCrypto.Base32(Encoding.ASCII.GetBytes("foobar")) == "MZXW6YTBOI", "Base32 failed");
        var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        long step = (long)(time - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / 30;
        Require(AuthenticationCrypto.MatchTotp(secret, AuthenticationCrypto.Totp(secret, step), time, step) == -1, "Replay accepted");
        Require(AuthenticationCrypto.MatchTotp(secret, AuthenticationCrypto.Totp(secret, step + 2), time, -1) == -1, "Wide time drift accepted");
        Require(AuthenticationCrypto.MatchTotp(secret, "１２３４５６", time, -1) == -1, "Non-ASCII code accepted");
        byte[] material = AuthenticationCrypto.Derive("Strong test password!", new byte[32]);
        string encrypted = AuthenticationCrypto.EncryptSecret(secret, material);
        Require(AuthenticationCrypto.Equal(secret, AuthenticationCrypto.DecryptSecret(encrypted, material)), "Secret round trip failed");
        byte[] changed = Convert.FromBase64String(encrypted); changed[20] ^= 1;
        bool rejected = false;
        try { AuthenticationCrypto.DecryptSecret(Convert.ToBase64String(changed), material); }
        catch (System.Security.Cryptography.CryptographicException) { rejected = true; }
        Require(rejected, "Tampered TOTP ciphertext accepted");
        material[40] ^= 1; rejected = false;
        try { AuthenticationCrypto.DecryptSecret(encrypted, material); }
        catch (System.Security.Cryptography.CryptographicException) { rejected = true; }
        Require(rejected, "Wrong encryption key accepted");
        Console.WriteLine("PASS: RFC 6238 vectors, drift, replay, Base32, encryption authentication");
    }
    private static void BackupRoundTrip()
    {
        var app=System.Reflection.Assembly.LoadFrom(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"OQSDrug.exe"));
        var common=app.GetType("OQSDrug.CommonFunctions");
        var cipher=app.GetType("OQSDrug.BackupCipher");
        var recovery=app.GetType("OQSDrug.BackupRecovery");
        var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
        var source=new NpgsqlConnectionStringBuilder(connection);
        var serviceType=app.GetType("OQSDrug.AuthenticationService");
        var instance=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
        var service=Activator.CreateInstance(serviceType,instance,null,new object[]{connection},null);
        var user=serviceType.GetMethod("Login",instance).Invoke(service,new object[]{"admin","Admin password 123!","",false,"test.reauthenticate"});
        var manage=serviceType.GetMethod("AdminBackupKey",instance);
        string exported=null;
        Action<string> save=value=>exported=value;
        string probe=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N")+".backup");
        Action dumpProbe=() => Require(((Task<bool>)common.GetMethod("RunPgDumpAsync").Invoke(null,new object[]{
            probe+".oqs",source.Host,source.Port,source.Username,source.Database,"",System.Threading.CancellationToken.None,true})).GetAwaiter().GetResult(),"Plain dump failed");
        try
        {
            Sql("UPDATE oqs_auth_policy SET required=false");
            dumpProbe();
            using (var stream=System.IO.File.OpenRead(probe))
            {
                byte[] header=new byte[5];
                Require(stream.Read(header,0,5)==5 && Encoding.ASCII.GetString(header)=="PGDMP","Expected PostgreSQL custom archive");
            }
            Sql("CREATE DATABASE oqs_progress_test");
            var progressTarget = new NpgsqlConnectionStringBuilder(connection) { Database = "oqs_progress_test" };
            long transferred = -1;
            Action<long,long> progress = (position,length) => {
                Require(position >= transferred && position <= length,"Invalid restore progress");
                transferred = position;
            };
            ((Task)recovery.GetMethod("RestoreLegacy",flags).Invoke(null,new object[]{probe,progressTarget,progress})).GetAwaiter().GetResult();
            Require(transferred == new System.IO.FileInfo(probe).Length,"Incomplete restore progress");
            Console.WriteLine("PASS: legacy restore reports monotonic bytes through EOF");
            System.IO.File.Delete(probe);
            Sql("UPDATE oqs_auth_policy SET required=true");
            Reject(dumpProbe,"Authenticated facility created a plaintext dump");
            Sql("UPDATE oqs_auth_policy SET required=false");
            Sql("ALTER TABLE oqs_backup_config RENAME TO unavailable_keys");
            try { dumpProbe(); throw new Exception("Unknown key state allowed a dump"); }
            catch (PostgresException ex) when (ex.SqlState=="42P01") { }
            finally { Sql("ALTER TABLE unavailable_keys RENAME TO oqs_backup_config"); }
            Require(!System.IO.File.Exists(probe),"Failed check published a plaintext file");
        }
        finally { if(System.IO.File.Exists(probe)) System.IO.File.Delete(probe); }
        string key=(string)manage.Invoke(service,new object[]{user,"Admin password 123!","",null,save});
        Require(key==exported && key==(string)manage.Invoke(service,new object[]{user,"Admin password 123!","",null,null}),"Admin key recovery failed");
        Sql("CREATE TABLE public.drug_code_map(id integer); INSERT INTO public.drug_code_map VALUES (123); CREATE TABLE public.sgml_test(id integer); INSERT INTO public.sgml_test VALUES (456)");
        string file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N")+".backup.oqs");
        try
        {
            var dump=(Task<bool>)common.GetMethod("RunPgDumpAsync").Invoke(null,new object[]{file,source.Host,source.Port,source.Username,source.Database,"",System.Threading.CancellationToken.None,true});
            Require(dump.GetAwaiter().GetResult(),"Encrypted pg_dump failed");
            string wrapped=(string)cipher.GetMethod("ProtectKey",flags).Invoke(null,new object[]{key,"Test recovery passphrase"});
            bool wrongPhraseRejected=false;
            try { cipher.GetMethod("Unlock",flags).Invoke(null,new object[]{wrapped,"Wrong recovery passphrase"}); }
            catch(System.Reflection.TargetInvocationException e) when(e.InnerException is System.Security.Cryptography.CryptographicException)
            { wrongPhraseRejected=true; }
            Require(wrongPhraseRejected,"Incorrect recovery passphrase accepted");
            string unlocked=(string)cipher.GetMethod("Unlock",flags).Invoke(null,new object[]{wrapped,"Test recovery passphrase"});
            Sql("CREATE DATABASE oqs_auth_restored");
            source.Database="oqs_auth_restored";
            var restore=recovery.GetMethod("Restore",flags);
            ((Task)restore.Invoke(null,new object[]{file,unlocked,source})).GetAwaiter().GetResult();
            using(var c=new NpgsqlConnection(source.ConnectionString))
            {
                c.Open();
                using(var q=new NpgsqlCommand("SELECT (SELECT id FROM drug_code_map)=123 AND (SELECT id FROM sgml_test)=456",c))
                    Require((bool)q.ExecuteScalar(),"Full backup missing master rows");
            }
            var restored=new AuthenticationService(source.ConnectionString);
            bool change;
            Require(restored.Login("admin","Admin password 123!","",out change).Administrator,"Restored login failed");
            Reject(()=>((Task)restore.Invoke(null,new object[]{file,unlocked,source})).GetAwaiter().GetResult(),"Nonempty target accepted");
            using(var f=System.IO.File.Open(file,System.IO.FileMode.Open,System.IO.FileAccess.ReadWrite))
            { f.Position=f.Length-1;int last=f.ReadByte();f.Position--;f.WriteByte((byte)(last^1)); }
            bool rejected=false;
            try { ((Task)restore.Invoke(null,new object[]{file,unlocked,source})).GetAwaiter().GetResult(); }
            catch(System.IO.InvalidDataException) { rejected=true; }
            Require(rejected,"Tampered archive accepted");
            System.IO.File.Delete(file);
            var original=new NpgsqlConnectionStringBuilder(connection);
            var compact=(Task<bool>)common.GetMethod("RunPgDumpAsync").Invoke(null,new object[]{file,original.Host,original.Port,original.Username,original.Database,"",System.Threading.CancellationToken.None,false});
            Require(compact.GetAwaiter().GetResult(),"Backup excluding masters failed");
            Sql("CREATE DATABASE oqs_auth_compact");
            source.Database="oqs_auth_compact";
            ((Task)restore.Invoke(null,new object[]{file,unlocked,source})).GetAwaiter().GetResult();
            using(var c=new NpgsqlConnection(source.ConnectionString))
            {
                c.Open();
                using(var q=new NpgsqlCommand("SELECT to_regclass('public.drug_code_map') IS NULL AND to_regclass('public.sgml_test') IS NULL AND EXISTS(SELECT 1 FROM oqs_app_users) AND EXISTS(SELECT 1 FROM oqs_app_audit)",c))
                    Require((bool)q.ExecuteScalar(),"Compact backup contents differ from selection");
            }
            Console.WriteLine("PASS: restored full and compact backups with selected master contents");
            Console.WriteLine("PASS: encrypted pg_dump, independent key recovery, pg_restore, restored admin login, tamper and populated DB rejection");
        }
        finally { if(System.IO.File.Exists(file)) System.IO.File.Delete(file); }
    }
    private static void Integration()
    {
        connection = Environment.GetEnvironmentVariable("OQSDRUG_AUTH_TEST_CONNECTION");
        if (string.IsNullOrEmpty(connection)) throw new Exception("Run through Run-AuthenticationTests.ps1 with a dedicated temporary cluster.");
        Require(new NpgsqlConnectionStringBuilder(connection).Database == "oqs_auth_tests", "Refusing non-test database");
        var bootstrap = new NpgsqlConnectionStringBuilder(connection) { Database = "postgres" };
        using (var c = new NpgsqlConnection(bootstrap.ConnectionString))
        {
            c.Open(); using (var cmd = new NpgsqlCommand("CREATE DATABASE oqs_auth_tests", c)) cmd.ExecuteNonQuery();
        }
        Require(Convert.ToInt64(Sql("SELECT count(*) FROM information_schema.tables WHERE table_schema='public'")) == 0, "Refusing a non-empty database");
        var a = new AuthenticationService(connection); var b = new AuthenticationService(connection);
        a.Initialize(); b.Initialize();
        Require(!a.RequiresLogin(), "New facility should start in normal mode");
        Require(a.NeedsSetup(), "Expected bootstrap");
        // Simultaneous first-run clients must create exactly one initial administrator.
        int created = 0;
        var attempts = Enumerable.Range(0, 2).Select(i => Task.Run(() =>
        {
            try { (i == 0 ? a : b).CreateUser(null, "admin", "管理者", "Admin password 123!", true); System.Threading.Interlocked.Increment(ref created); }
            catch (InvalidOperationException) { }
        })).ToArray();
        Task.WaitAll(attempts); Require(created == 1, "Bootstrap race created multiple administrators");
        bool change;
        var admin = a.Login("admin", "Admin password 123!", "", out change);
        Require(admin.Administrator && !change && !a.NeedsSetup(), "Admin login failed");
        Sql("DROP TABLE oqs_auth_policy");
        a.Initialize();
        Require(b.RequiresLogin(),"Existing authenticated facility lost login protection");
        a.SetLoginRequired(admin,false);
        Require(!b.RequiresLogin(),"Other client did not see disabled policy");
        Reject(()=>b.Audit(admin,"test.stale"),"Changed policy kept old session");
        admin = a.Login("admin","Admin password 123!","",out change);
        a.SetLoginRequired(admin,true);
        Require(b.RequiresLogin(),"Other client did not see enabled policy");
        admin = a.Login("admin","Admin password 123!","",out change);
        a.CreateUser(admin, "alice", "利用者", "Temporary pass 123!", false);
        var alice = b.Login("alice", "Temporary pass 123!", "", out change);
        Require(change, "Temporary password was not flagged");
        Reject(() => b.Audit(alice, "view.test"), "Temporary password session authorized");
        b.ChangeCredentials(alice, "Temporary pass 123!", "", "Alice password 123!", null, "", false);
        alice = a.Login("alice", "Alice password 123!", "", out change);
        Require(!change, "Password change did not clear requirement");
        Reject(() => a.SetLoginRequired(alice,false), "Ordinary user disabled facility login");
        Reject(() => a.Users(alice), "Ordinary user listed users");
        a.Audit(alice, "view.drug_history", "12345");
        Require(Convert.ToInt64(Sql("SELECT count(*) FROM oqs_app_audit WHERE user_id='alice' AND action='view.drug_history' AND target='12345'")) == 1, "Audit event missing");
        Console.WriteLine("PASS: concurrent bootstrap, shared users, forced password change, role checks, patient audit");

        byte[] secret = Encoding.ASCII.GetBytes("12345678901234567890");
        b.ChangeCredentials(alice, "Alice password 123!", "", "Alice password 123!", secret, AuthenticationCrypto.Totp(secret, Step()), false);
        Require(alice.TotpEnabled, "Enrollment not reflected");
        Reject(() => a.Login("alice", "Alice password 123!", "", out change), "TOTP bypassed with blank code");
        string code = AuthenticationCrypto.Totp(secret, Step() + 1);
        var secondSession = b.Login("alice", "Alice password 123!", code, out change);
        Reject(() => a.Login("alice", "Alice password 123!", code, out change), "Cross-client TOTP replay accepted");
        // Move only the consumed-counter test fixture back to exercise another reauthentication without waiting.
        Sql("UPDATE oqs_app_users SET last_totp_step=-1 WHERE user_id='alice'");
        a.ChangeCredentials(secondSession, "Alice password 123!", AuthenticationCrypto.Totp(secret, Step()), "New Alice password!", null, "", false);
        Reject(() => a.Audit(alice, "view.test"), "Old session survived password change");
        secondSession = b.Login("alice", "New Alice password!", AuthenticationCrypto.Totp(secret, Step() + 1), out change);
        Require(secondSession.TotpEnabled, "Password change lost TOTP");
        Console.WriteLine("PASS: encrypted TOTP shared across clients, required code, replay refusal, password re-encryption, session invalidation");

        a.ResetPassword(admin, "alice", "Reset password 123!");
        Reject(() => b.Audit(secondSession, "view.test"), "Admin reset left session valid");
        alice = b.Login("alice", "Reset password 123!", "", out change);
        Require(change && !alice.TotpEnabled, "Reset did not require change / clear TOTP");
        a.ChangeCredentials(alice, "Reset password 123!", "", "Final password 123!", null, "", false);
        for (int i = 0; i < 5; i++) Reject(() => b.Login("alice", "incorrect password", "", out change), "Wrong password accepted");
        Reject(() => a.Login("alice", "Final password 123!", "", out change), "Lockout bypassed on another client");
        Sql("UPDATE oqs_app_users SET locked_until=clock_timestamp()-interval '1 second' WHERE user_id='alice'");
        alice = a.Login("alice", "Final password 123!", "", out change);
        a.DisableUser(admin, "alice");
        Reject(() => b.Audit(alice, "view.test"), "Disabled session authorized");
        Reject(() => b.Login("alice", "Final password 123!", "", out change), "Disabled account logged in");
        a.EnableUser(admin, "alice");
        alice = b.Login("alice", "Final password 123!", "", out change);
        b.Audit(alice, "view.after_reenable");
        Require(Convert.ToInt64(Sql("SELECT count(*) FROM oqs_app_audit WHERE outcome='denied'")) > 0, "Access denial was not recorded");
        Reject(() => a.DisableUser(admin, "admin"), "Administrator disabled itself");
        bool immutable = false;
        try { Sql("DELETE FROM oqs_app_audit"); } catch (PostgresException) { immutable = true; }
        Require(immutable, "Audit deletion allowed");
        immutable = false;
        try { Sql("TRUNCATE oqs_app_audit"); } catch (PostgresException) { immutable = true; }
        Require(immutable, "Audit truncation allowed");
        Require(!a.AuditRecords(admin).Columns.Contains("password"), "Audit contains credentials");
        BackupRoundTrip();
        // An unavailable audit table must stop the protected operation.
        Sql("ALTER TABLE oqs_app_audit RENAME TO oqs_app_audit_unavailable");
        bool failedClosed = false;
        try { a.Audit(admin, "view.test"); } catch (PostgresException) { failedClosed = true; }
        Require(failedClosed, "Missing audit storage was ignored");
        Sql("ALTER TABLE oqs_app_audit_unavailable RENAME TO oqs_app_audit");
        Console.WriteLine("PASS: admin recovery, account disable, shared lockout, immutable audit, audit failure closes access");
    }
}
