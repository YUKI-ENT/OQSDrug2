using System;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;
using Npgsql;

namespace OQSDrug
{
    internal sealed class BackupForm : AuthenticationFormBase
    {
        private readonly TextBox password, otp, phrase, confirm, host, port, dbUser, dbPass;
        private readonly bool admin;
        private readonly string selectedArchive;
        internal BackupForm(bool admin, string selectedArchive = null) : base(selectedArchive != null ? "暗号化バックアップの復元" : admin ? "バックアップ鍵の管理・復元" : "バックアップから復旧")
        {
            this.admin = admin;
            this.selectedArchive = selectedArchive;
            ClientSize = new System.Drawing.Size(680, admin && selectedArchive == null ? 720 : 480);
            if (admin)
            {
                password = Input("管理者パスワード",true);
                otp = Input("登録済みTOTP",true);
            }
            if (selectedArchive != null) Row("バックアップ", new Label { Text = Path.GetFileName(selectedArchive), AutoSize = true });
            else phrase = Input("復旧用パスフレーズ",true);
            if (admin && selectedArchive == null)
            {
                confirm = Input("新規作成時の確認",true);
                ActionButton("復旧用ファイルを保存（初回は施設鍵を作成）", Create);
                ActionButton("既存の復旧用ファイルを自分の管理者IDに登録", Import);
                ActionButton("自分の管理者IDで秘密鍵を表示", async () =>
                {
                    string key = await AdminKey();
                    using (var f = new Form { Text="バックアップ秘密鍵", Width=620, Height=390, StartPosition=FormStartPosition.CenterParent })
                    using (var box = new TextBox { Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=key })
                    { f.Controls.Add(box); f.ShowDialog(this); box.Clear(); }
                });
            }
            Row("",new Label { Text="復元先に空の OQSDrug_data を用意し、そのDB接続情報を入力してください。", AutoSize=true });
            host = Input("復元先サーバー"); host.Text=Properties.Settings.Default.PGaddress;
            port = Input("ポート"); port.Text=Properties.Settings.Default.PGport.ToString();
            dbUser = Input("復元先DBユーザー"); dbUser.Text=Properties.Settings.Default.PGuser;
            dbPass = Input("復元先DBパスワード",true);
            ActionButton(admin ? "管理者認証でバックアップを復元" : "復旧用ファイルでバックアップを復元",Restore);
            Row("",Status);
        }
        private Task<string> AdminKey(string import=null, Action<string> save=null)
        {
            string pass=password.Text,code=otp.Text;
            password.Clear(); otp.Clear();
            return Task.Run(() => AppAuthentication.Service.AdminBackupKey(AppAuthentication.Current,pass,code,import,save));
        }
        private string Choose(string filter)
        {
            using (var dlg=new OpenFileDialog { Filter=filter })
                return dlg.ShowDialog(this)==DialogResult.OK ? dlg.FileName : null;
        }
        private async Task<string> ReadKey()
        {
            string file=Choose("復旧用キーファイル|*.oqskey");
            if (file==null) return null;
            string pass=phrase.Text;
            phrase.Clear();
            return await Task.Run(() =>
            {
                if (new FileInfo(file).Length>16384) throw new InvalidOperationException("キーファイルを確認してください。");
                try { return BackupCipher.Unlock(File.ReadAllText(file),pass); }
                catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException || ex is FormatException || ex is InvalidDataException)
                { throw new InvalidOperationException("キーファイルまたはパスフレーズが一致しません。"); }
            });
        }
        private async Task Import()
        {
            string key=await ReadKey();
            if (key!=null) await AdminKey(key);
        }
        private async Task Create()
        {
            string pass=phrase.Text;
            AuthenticationCrypto.ValidatePassword(pass);
            if (pass!=confirm.Text) throw new InvalidOperationException("復旧用パスフレーズの確認が一致しません。");
            using (var dlg=new SaveFileDialog { Filter="復旧用キーファイル|*.oqskey",FileName="OQSDrug-recovery.oqskey" })
            {
                if (dlg.ShowDialog(this)!=DialogResult.OK) return;
                string path=dlg.FileName;
                phrase.Clear(); confirm.Clear();
                await AdminKey(save: secret =>
                {
                    string envelope=BackupCipher.ProtectKey(secret,pass);
                    using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                    {
                        using (var writer=new StreamWriter(file,System.Text.Encoding.UTF8,1024,true))
                            writer.Write(envelope);
                        file.Flush(true);
                        file.Position=0;
                        using (var reader=new StreamReader(file))
                            if (BackupCipher.Unlock(reader.ReadToEnd(),pass)!=secret)
                                throw new IOException("復旧用キーファイルの書き込みを確認できません。");
                    }
                });
                MessageBox.Show(this,"施設鍵を登録しました。復旧用キーファイルとパスフレーズは別々に保管してください。");
            }
        }
        private async Task Restore()
        {
            int number;
            if (!int.TryParse(port.Text,out number) || number<1 || number>65535) throw new InvalidOperationException("ポートを確認してください。");
            var target=new NpgsqlConnectionStringBuilder { Host=host.Text.Trim(),Port=number,Username=dbUser.Text.Trim(),Password=dbPass.Text,Database=CommonFunctions.PGdatabaseName };
            string archive=selectedArchive ?? Choose("暗号化バックアップ|*.backup.oqs");
            if (archive==null) return;
            if (MessageBox.Show(this,target.Host+" / "+target.Database+" に復元しますか？","復元先確認",MessageBoxButtons.YesNo)!=DialogResult.Yes) return;
            string key=admin ? await AdminKey() : await ReadKey();
            if (key==null) return;
            if (admin) await AppAuthentication.RecordAsync("backup.restore");
            await BackupRecovery.Restore(archive,key,target);
            MessageBox.Show(this,"復元しました。ログイン画面で復元先への接続を設定し、復元した職員IDでログインしてください。");
        }
    }
}
