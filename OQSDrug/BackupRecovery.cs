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
        internal (bool facility, bool personal) BackupKeyStatus(AppUser user)
        {
            using (var c = Open())
            using (var cmd = Command(c,null,@"SELECT EXISTS(SELECT 1 FROM public.oqs_backup_config WHERE singleton),
                EXISTS(SELECT 1 FROM public.oqs_app_users WHERE user_id=@id AND backup_secret IS NOT NULL)", "id",user.Id))
            using (var reader = cmd.ExecuteReader())
            {
                reader.Read();
                return (reader.GetBoolean(0),reader.GetBoolean(1));
            }
        }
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
        internal const string ArchiveFilter = "バックアップ (*.backup, *.backup.oqs)|*.backup;*.backup.oqs|その他のPostgreSQLバックアップ|*.dump;*.custom";

        internal static bool ConfirmRestore(System.Windows.Forms.IWin32Window owner, string archive, NpgsqlConnectionStringBuilder target)
        {
            string message = $"ファイル：{Path.GetFileName(archive)}\n復元先：{target.Host}:{target.Port} / {target.Database}\n\n"
                + "ファイルに含まれるテーブルなどが既にある場合、その内容を上書きします。復元しますか？";
            return System.Windows.Forms.MessageBox.Show(owner, message, "復元・上書きの確認",
                System.Windows.Forms.MessageBoxButtons.OKCancel, System.Windows.Forms.MessageBoxIcon.Warning,
                System.Windows.Forms.MessageBoxDefaultButton.Button2) == System.Windows.Forms.DialogResult.OK;
        }
        internal static Task RestoreConfirmed(string archive, string key, NpgsqlConnectionStringBuilder target)
        {
            if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("復旧用の鍵が必要です。");
            return RestoreArchive(archive,key,target,true);
        }
        internal static Task Restore(string archive,string key,NpgsqlConnectionStringBuilder target)
        {
            if (string.IsNullOrEmpty(key)) throw new InvalidOperationException("復旧用の鍵が必要です。");
            return RestoreArchive(archive,key,target);
        }
        internal static Task RestoreLegacy(string archive,NpgsqlConnectionStringBuilder target, Action<long,long> report = null)
        {
            return RestoreArchive(archive,null,target,true,report);
        }
        private static async Task RestoreArchive(string archive,string key,NpgsqlConnectionStringBuilder target,bool overwrite = false, Action<long,long> report = null)
        {
            string exe = await CommonFunctions.FindPgExecutableAsync("pg_restore.exe",target.Host,target.Port,target.Username,target.Password);
            if (exe == null) throw new InvalidOperationException("pg_restore が見つかりません。");
            await Task.Run(() =>
            {
                using (var input = new FileStream(archive,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var proc = new Process())
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(target.Database, @"\A[A-Za-z0-9_]+\z")) throw new InvalidOperationException("復元先DB名を確認してください。");
                    proc.StartInfo = new ProcessStartInfo(exe,"--dbname=" + target.Database + (overwrite ? " --clean --if-exists" : "") + " --single-transaction --exit-on-error --no-owner --no-privileges --no-password") {
                        UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardError=true };
                    CommonFunctions.ConfigurePgTls(proc.StartInfo);
                    var env = proc.StartInfo.EnvironmentVariables;
                    env["PGHOST"]=target.Host; env["PGPORT"]=target.Port.ToString(); env["PGUSER"]=target.Username;
                    env["PGPASSWORD"]=target.Password; env["PGDATABASE"]=target.Database;
                    Task<string> errors = null;
                    try
                    {
                        Func<Stream> startRestore = () =>
                        {
                            if (!overwrite)
                            using (var c = CommonFunctions.CreatePgConnection(target.ConnectionString))
                            {
                                c.Open();
                                using (var q = new NpgsqlCommand(@"SELECT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                                    WHERE n.nspname NOT LIKE 'pg_%' AND n.nspname <> 'information_schema' AND c.relkind IN ('r','p','v','m','S','f'))",c))
                                    if ((bool)q.ExecuteScalar()) throw new InvalidOperationException("復元先には空のデータベースを指定してください。");
                            }
                            proc.Start(); errors = proc.StandardError.ReadToEndAsync();
                            return proc.StandardInput.BaseStream;
                        };
                        if (key == null)
                        {
                            using (var output = startRestore())
                            {
                                long length = input.Length;
                                report?.Invoke(0,length);
                                var buffer = new byte[81920];
                                int count;
                                while ((count = input.Read(buffer,0,buffer.Length)) > 0)
                                {
                                    output.Write(buffer,0,count);
                                    report?.Invoke(input.Position,length);
                                }
                            }
                        }
                        else BackupCipher.Decrypt(input,key,startRestore);
                        proc.WaitForExit(); errors.GetAwaiter().GetResult();
                        if (proc.ExitCode != 0) throw new InvalidOperationException("pg_restore が失敗しました。PostgreSQLのバージョン・復元権限を確認してください。");
                    }
                    finally { if (errors != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(); } }
                }
            });
        }
    }
}
