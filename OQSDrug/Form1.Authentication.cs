using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OQSDrug
{
    public partial class Form1
    {
        private void InitializeAuthenticationMenu()
        {
            var user = AppAuthentication.Current;
            if (user == null) { toolStripButtonSettings.Enabled = true; return; }
            var menu = new ToolStripDropDownButton((user.Administrator ? "管理者: " : "ユーザー: ") + user.DisplayName)
            {
                Alignment = ToolStripItemAlignment.Right,
                Overflow = ToolStripItemOverflow.Never,
                ToolTipText = user.DisplayName + " (" + user.Id + ") の設定"
            };
            menu.DropDownItems.Add("パスワード・TOTP設定", null, (s, e) =>
            {
                if (!AppAuthentication.TryAuthorize(this, "credentials.open")) return;
                using (var form = new AuthenticationCredentialsForm(AppAuthentication.Service, AppAuthentication.Current)) form.ShowDialog(this);
            });
            if (AppAuthentication.Current.Administrator)
            {
                menu.DropDownItems.Add("薬歴統計・分析", null, (s, e) =>
                {
                    if (!AppAuthentication.TryAuthorize(this, "analytics.open", true)) return;
                    using (var form = new Analytics.AnalyticsForm()) form.ShowDialog(this);
                });
                menu.DropDownItems.Add("バックアップ鍵の管理", null, (s,e) =>
                {
                    if (!AppAuthentication.TryAuthorize(this,"backup.settings",true)) return;
                    using (var f=new BackupForm(true)) f.ShowDialog(this);
                });
                menu.DropDownItems.Add("ユーザー管理", null, (s, e) =>
                {
                    if (!AppAuthentication.TryAuthorize(this, "users.open", true)) return;
                    using (var form = new AuthenticationUsersForm()) form.ShowDialog(this);
                });
                menu.DropDownItems.Add("監査ログ（最新1000件）", null, async (s, e) =>
                {
                    try
                    {
                        var records = await Task.Run(() => AppAuthentication.Service.AuditRecords(AppAuthentication.Current));
                        using (var form = new Form { Text = "監査ログ（日時はUTC）", Size = new Size(1100, 500), StartPosition = FormStartPosition.CenterParent })
                        {
                            form.Controls.Add(new DataGridView { Dock = DockStyle.Fill, ReadOnly = true,
                                AllowUserToAddRows = false, AllowUserToDeleteRows = false, DataSource = records });
                            form.ShowDialog(this);
                        }
                    }
                    catch (Exception) { MessageBox.Show(this, "監査ログを取得できませんでした。接続・権限を確認してください。"); }
                });
            }
            toolStripButtonExit.Overflow = ToolStripItemOverflow.Never;
            toolStripVersion.Items.Insert(toolStripVersion.Items.IndexOf(toolStripButtonSettings) + 1, menu);
            toolStripButtonSettings.Enabled = AppAuthentication.Current.Administrator;
            FormClosed += (s, e) =>
            {
                try { AppAuthentication.Service.Audit(AppAuthentication.Current, "session.end"); }
                catch (Exception) { /* DB failure must not prevent shutdown. */ }
            };
        }
    }
}
