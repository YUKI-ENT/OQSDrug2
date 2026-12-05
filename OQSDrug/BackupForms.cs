using System;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;
using Npgsql;

namespace OQSDrug
{
    internal sealed class BackupForm : AuthenticationFormBase
    {
        private readonly TextBox password, otp, phrase, confirm;
        private readonly AuthenticationService keyService;
        private readonly AppUser keyUser;
        private readonly bool admin;
        private readonly string selectedArchive;
        internal enum KeyOperation { Menu, Export, Import, View }
        internal BackupForm(bool admin, string selectedArchive = null, KeyOperation operation = KeyOperation.Menu, AuthenticationService keyService = null, AppUser keyUser = null) : base(selectedArchive != null ? "暗号化バックアップの復元" : admin ? "バックアップ鍵の管理" : "バックアップから復旧")
        {
            this.keyService = keyService ?? AppAuthentication.Service;
            this.keyUser = keyUser ?? AppAuthentication.Current;
            this.admin = admin;
            this.selectedArchive = selectedArchive;
            ClientSize = new System.Drawing.Size(660, 370);
            UseSettingsTheme(operation == KeyOperation.Export ? "復旧用キーファイルの保存" :
                operation == KeyOperation.Import ? "秘密鍵のインポート" :
                operation == KeyOperation.View ? "秘密鍵の表示" : Text);
            if (admin && selectedArchive == null && operation == KeyOperation.Menu)
            {
                var facility = new Label { AutoSize=true, Text="確認中…" };
                var personal = new Label { AutoSize=true, Text="確認中…" };
                Row("バックアップの暗号化", facility);
                Row("自分の復元用秘密鍵", personal);
                Button export = null, view = null;
                export = ActionButton("秘密鍵をエクスポート（ファイルに保存）", () => OpenOperation(KeyOperation.Export));
                var import = ActionButton("秘密鍵をインポート（自分のIDに登録）", () => OpenOperation(KeyOperation.Import));
                view = ActionButton("秘密鍵を表示", () => OpenOperation(KeyOperation.View));
                foreach (var button in new[] { export,import,view })
                {
                    button.Paint += (sender,args) =>
                    {
                        if (button.Enabled) return;
                        var bounds = System.Drawing.Rectangle.Inflate(button.ClientRectangle, -2, -2);
                        using (var brush = new System.Drawing.SolidBrush(button.BackColor))
                            args.Graphics.FillRectangle(brush, bounds);
                        TextRenderer.DrawText(args.Graphics, button.Text, button.Font, bounds,
                            System.Drawing.Color.Gainsboro, TextFormatFlags.HorizontalCenter |
                            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    };
                    button.Image = Properties.Resources.Key;
                    button.TextImageRelation = TextImageRelation.ImageBeforeText;
                }
                async Task RefreshKeys()
                {
                    export.Enabled = view.Enabled = false;
                    try
                    {
                        var state = await Task.Run(() => this.keyService.BackupKeyStatus(this.keyUser));
                        if (IsDisposed) return;
                        facility.Text = state.facility ? "登録済み" : "未登録（鍵ペアを新規作成してください）";
                        facility.Image = state.facility ? Properties.Resources.Lock : null;
                        facility.ImageAlign = System.Drawing.ContentAlignment.MiddleLeft;
                        if (state.facility) facility.Text = "　　 登録済み";
                        personal.Text = state.personal ? "登録済み・復元できます" : "未登録";
                        export.Text = state.facility ? "秘密鍵をエクスポート（ファイルに保存）" : "🔑🔐 鍵ペアを新規作成";
                        export.Image = state.facility ? Properties.Resources.Key : null;
                        export.Enabled = !state.facility || state.personal;
                        view.Enabled = state.personal;
                    }
                    catch (Exception) { facility.Text = personal.Text = "確認できません"; }
                }
                async Task OpenOperation(KeyOperation selected)
                {
                    using (var form = new BackupForm(true,null,selected,this.keyService,this.keyUser)) form.ShowDialog(this);
                    await RefreshKeys();
                }
                Shown += async (s,e) => await RefreshKeys();
                Row("",Status);
                return;
            }
            if (admin)
            {
                password = Input("管理者パスワード",true);
                if (this.keyUser.TotpEnabled) otp = Input("現在のTOTPコード",true);
            }
            if (selectedArchive != null) Row("バックアップ", new Label { Text = Path.GetFileName(selectedArchive), AutoSize = true });
            if (operation == KeyOperation.Export || operation == KeyOperation.Import || !admin) phrase = Input("復旧用パスフレーズ",true);
            if (admin && selectedArchive == null)
            {
                if (operation == KeyOperation.Export) confirm = Input("パスフレーズの確認",true);
                if (operation == KeyOperation.Export) ActionButton("復旧用ファイルを保存（初回は施設鍵を作成）", Create);
                if (operation == KeyOperation.Import) ActionButton("既存の復旧用ファイルを自分の管理者IDに登録", Import);
                if (operation == KeyOperation.View) ActionButton("自分の管理者IDで秘密鍵を表示", async () =>
                {
                    string key = await AdminKey();
                    using (var f = new Form { Text="バックアップ秘密鍵", Width=620, Height=390, StartPosition=FormStartPosition.CenterParent })
                    using (var box = new TextBox { Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Text=key })
                    { f.Controls.Add(box); f.ShowDialog(this); box.Clear(); }
                });
                Row("",Status);
                return;
            }
            Row("", new Label { Text = "復元先はPostgreSQL設定で指定した OQSDrug_data です。", AutoSize = true });
            ActionButton(admin ? "管理者認証でバックアップを復元" : "復旧用ファイルでバックアップを復元",Restore);
            Row("",Status);
        }
        private Task<string> AdminKey(string import=null, Action<string> save=null)
        {
            string pass=password.Text,code=otp?.Text ?? "";
            password.Clear(); otp?.Clear();
            return Task.Run(() => keyService.AdminBackupKey(keyUser,pass,code,import,save));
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
            BackupCipher.ValidatePassphrase(pass);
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
            var settings = Properties.Settings.Default;
            var target = new NpgsqlConnectionStringBuilder {
                Host = settings.PGaddress, Port = settings.PGport, Username = settings.PGuser,
                Password = CommonFunctions.decodePassword(settings.PGpass), Database = CommonFunctions.PGdatabaseName
            };
            string archive=selectedArchive ?? Choose("暗号化バックアップ|*.backup.oqs");
            if (archive==null) return;
            if (!BackupRecovery.ConfirmRestore(this,archive,target)) return;
            string key=admin ? await AdminKey() : await ReadKey();
            if (key==null) return;
            if (admin) await AppAuthentication.RecordAsync("backup.restore");
            await BackupRecovery.RestoreConfirmed(archive,key,target);
            MessageBox.Show(this,"復元しました。復元した職員IDでログインしてください。");
        }
    }
}
