using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;

namespace OQSDrug
{
    internal sealed partial class AuthenticationService
    {
        internal string AdminBackupKey(AppUser user, string password, string code, string import = null, Action<string> save = null)
        {
            bool change;
            var verified = Login(user.Id, password, code, out change, "backup.reauthenticate");
            using (var c = Open()) using (var t = c.BeginTransaction())
            {
                Lock(c,t);
                ValidateSession(c,t,user,true);
                if (verified.Stamp != user.Stamp || change) throw new InvalidOperationException("再ログインしてください。");
                string existing;
                using (var q = Command(c,t,"SELECT public_key FROM public.oqs_backup_config WHERE singleton")) existing = q.ExecuteScalar() as string;
                byte[] salt;
                string wrapped;
                int iterations;
                using (var q = Command(c,t,"SELECT salt,iterations,backup_secret FROM public.oqs_app_users WHERE user_id=@id","id",user.Id))
                using (var r = q.ExecuteReader())
                {
                    r.Read(); salt = (byte[])r[0]; iterations = r.GetInt32(1); wrapped = r[2] as string;
                }
                var material = AuthenticationCrypto.Derive(password,salt,iterations);
                try
                {
                    string key = import;
                    if (save != null && existing == null) key = import = BackupCipher.NewKey();
                    if (import != null)
                    {
                        string pub = BackupCipher.PublicKey(import);
                        if (existing != null && existing != pub) throw new InvalidOperationException("設定済みの施設鍵と一致しません。");
                        if (existing == null) Execute(c,t,"INSERT INTO public.oqs_backup_config(singleton,public_key) VALUES(true,@key)","key",pub);
                        Execute(c,t,"UPDATE public.oqs_app_users SET backup_secret=@key WHERE user_id=@id","id",user.Id,"key",AuthenticationCrypto.EncryptSecret(System.Text.Encoding.UTF8.GetBytes(key),material));
                    }
                    else
                    {
                        if (wrapped == null) throw new InvalidOperationException("この管理者には鍵が登録されていません。復旧用キーファイルを登録してください。");
                        key = System.Text.Encoding.UTF8.GetString(AuthenticationCrypto.DecryptSecret(wrapped,material));
                    }
                    // Publish the recovery file before committing a newly generated facility key.
                    save?.Invoke(key);
                    Write(c,t,user.Id,save != null ? "backup.key_export" : import == null ? "backup.key_use" : "backup.key_register","","success",user.Method);
                    t.Commit(); return key;
                }
                finally { Array.Clear(material,0,material.Length); }
            }
        }
    }
    internal static class BackupRecovery
    {
        internal static async Task Restore(string archive,string key,NpgsqlConnectionStringBuilder target)
        {
            string exe = await CommonFunctions.FindPgExecutableAsync("pg_restore.exe",target.Host,target.Port,target.Username,target.Password);
            if (exe == null) throw new InvalidOperationException("pg_restore が見つかりません。");
            await Task.Run(() =>
            {
                using (var input = new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var proc = new Process())
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(target.Database, @"\A[A-Za-z0-9_]+\z")) throw new InvalidOperationException("復元先DB名を確認してください。");
                    proc.StartInfo = new ProcessStartInfo(exe,"--dbname=" + target.Database + " --single-transaction --exit-on-error --no-owner --no-privileges --no-password") {
                        UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardError=true };
                    var env = proc.StartInfo.EnvironmentVariables;
                    env["PGHOST"]=target.Host; env["PGPORT"]=target.Port.ToString(); env["PGUSER"]=target.Username;
                    env["PGPASSWORD"]=target.Password; env["PGDATABASE"]=target.Database;
                    Task<string> errors = null;
                    try
                    {
                        BackupCipher.Decrypt(input,key,() =>
                        {
                            using (var c = new NpgsqlConnection(target.ConnectionString))
                            {
                                c.Open();
                                using (var q = new NpgsqlCommand(@"SELECT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                                    WHERE n.nspname NOT LIKE 'pg_%' AND n.nspname <> 'information_schema' AND c.relkind IN ('r','p','v','m','S','f'))",c))
                                    if ((bool)q.ExecuteScalar()) throw new InvalidOperationException("復元先には空のデータベースを指定してください。");
                            }
                            proc.Start(); errors = proc.StandardError.ReadToEndAsync();
                            return proc.StandardInput.BaseStream;
                        });
                        proc.WaitForExit(); errors.GetAwaiter().GetResult();
                        if (proc.ExitCode != 0) throw new InvalidOperationException("pg_restore が失敗しました。PostgreSQLのバージョン・復元権限を確認してください。");
                    }
                    finally { if (errors != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(); } }
                }
            });
        }
    }
}
