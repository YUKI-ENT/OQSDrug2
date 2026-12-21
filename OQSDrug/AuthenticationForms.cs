using Npgsql;
using QRCoder;
using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OQSDrug
{
    internal class AuthenticationFormBase : Form
    {
        protected readonly TableLayoutPanel Panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(16) };
        protected readonly Label Status = new Label { AutoSize = true, ForeColor = Color.DarkRed, MaximumSize = new Size(480, 0) };
        protected AuthenticationFormBase(string title)
        {
            Text = title; Font = new Font("Meiryo UI", 9); ClientSize = new Size(560, 470);
            StartPosition = FormStartPosition.CenterScreen; MinimizeBox = false; MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            Panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
            Panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(Panel);
            FormClosing += (s, e) => { if (!Panel.Enabled && DialogResult == DialogResult.None) e.Cancel = true; };
        }
        protected void UseSettingsTheme(string heading)
        {
            Panel.BackColor = Color.White;
            var title = new Label { Text = heading, AutoSize = true, ForeColor = Color.MidnightBlue,
                Font = new Font(Font.FontFamily, 15, FontStyle.Bold), Margin = new Padding(0, 0, 0, 10) };
            int row = Panel.RowCount++;
            Panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Panel.Controls.Add(title, 0, row);
            Panel.SetColumnSpan(title, 2);
            Shown += (s,e) => {
                foreach (var button in Panel.Controls.OfType<Button>().Where(b => b.DialogResult != DialogResult.Cancel))
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.BackColor = Color.FromArgb(36,81,120);
                    button.ForeColor = Color.White;
                }
                FitSettingsHeight();
            };
            Status.TextChanged += (s,e) => FitSettingsHeight();
        }
        protected void FitSettingsHeight()
        {
            if (!Visible) return;
            int height = Panel.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
            var area = Screen.FromControl(this).WorkingArea;
            ClientSize = new Size(ClientSize.Width, Math.Min(height, area.Height - (Height - ClientSize.Height)));
            if (Bottom > area.Bottom) Top = area.Bottom - Height;
        }
        protected void Row(string label, Control control)
        {
            int row = Panel.RowCount++;
            Panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Panel.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 9, 6, 6) }, 0, row);
            control.Dock = DockStyle.Top; control.Margin = new Padding(0, 5, 0, 5);
            Panel.Controls.Add(control, 1, row);
        }
        protected TextBox Input(string label, bool password = false)
        {
            var input = new TextBox { UseSystemPasswordChar = password, MaxLength = password ? 256 : 100 };
            Row(label, input); return input;
        }
        protected Button ActionButton(string text, Func<Task> action)
        {
            var button = new Button { Text = text, AutoSize = true };
            Row("", button);
            button.Click += async (s, e) =>
            {
                Panel.Enabled = false; Status.Text = "処理中…";
                try { await action(); Status.Text = "完了しました。"; }
                catch (PostgresException ex) when (ex.SqlState == "23505") { Status.Text = "そのユーザーIDは既に使われています。"; }
                catch (InvalidOperationException ex) { Status.Text = ex.Message; }
                catch (Exception) { Status.Text = "処理に失敗しました。接続・DB権限を確認してください。"; }
                finally { if (!IsDisposed) Panel.Enabled = true; }
            };
            return button;
        }
    }

    internal sealed class AuthenticationLoginForm : AuthenticationFormBase
    {
        private readonly TextBox id, password, code;
        private readonly Button login, setup;
        internal AppUser VerifiedUser { get; private set; }
        private readonly AuthenticationService administratorService;
        internal AuthenticationLoginForm() : this(null) { }
        internal AuthenticationLoginForm(AuthenticationService administratorService) : base("OQSDrug — ログイン")
        {
            this.administratorService = administratorService;
            ClientSize = new Size(530, 345);
            Row("", new Label { Text = "ログイン", Font = new Font(Font.FontFamily, 15, FontStyle.Bold), ForeColor = Color.MidnightBlue, AutoSize = true });
            id = Input("ユーザーID"); id.MaxLength = 64;
            password = Input("パスワード", true);
            code = Input("TOTPコード", true); code.MaxLength = 6;
            var codeLabel = Panel.GetControlFromPosition(0, Panel.GetRow(code));
            codeLabel.Visible = code.Visible = false;
            id.TextChanged += (s,e) => { codeLabel.Visible = code.Visible = false; code.Clear(); };
            password.TextChanged += (s,e) => { codeLabel.Visible = code.Visible = false; code.Clear(); };
            login = ActionButton("ログイン", LoginAsync); AcceptButton = login;
            login.FlatStyle = FlatStyle.Flat; login.BackColor = Color.FromArgb(36, 81, 120); login.ForeColor = Color.White;
            setup = ActionButton("初回管理者を登録", async () =>
            {
                var service = await ConnectAsync();
                if (!await Task.Run(() => service.NeedsSetup())) throw new InvalidOperationException("管理者は登録済みです。ログインしてください。");
                using (var form = new AuthenticationCreateUserForm(service, null)) form.ShowDialog(this);
                await RefreshSetupAsync();
            });
            setup.Enabled = false;
            Shown += async (s,e) => await RefreshSetupAsync();
            if (administratorService == null) ActionButton("バックアップから復旧・PostgreSQL設定", async () =>
            {
                using (var form = new FormPGupload(true)) form.ShowDialog(this);
                code.Visible = codeLabel.Visible = false; code.Clear();
                await RefreshSetupAsync();
            });
            Row("", Status);
            FormClosed += (s, e) => { password.Clear(); code.Clear(); };
        }
        private async Task RefreshSetupAsync()
        {
            setup.Enabled = false;
            try { var service = await ConnectAsync(false); setup.Enabled = await Task.Run(() => service.NeedsSetup()); }
            catch (Exception) { Status.Text = "PostgreSQLの接続設定を確認してください。"; }
        }
        private async Task<AuthenticationService> ConnectAsync(bool initialize = true)
        {
            if (administratorService != null) return administratorService;
            if (Properties.Settings.Default.DBtype != "pg") throw new InvalidOperationException("認証にはPostgreSQLが必要です。接続設定を確認してください。");
            var builder = new NpgsqlConnectionStringBuilder {
                Host = Properties.Settings.Default.PGaddress, Port = Properties.Settings.Default.PGport,
                Username = Properties.Settings.Default.PGuser, Password = CommonFunctions.decodePassword(Properties.Settings.Default.PGpass),
                Database = CommonFunctions.PGdatabaseName, Timeout = 5, CommandTimeout = 15 };
            var service = new AuthenticationService(builder.ConnectionString);
            if (initialize) await Task.Run(() => service.Initialize());
            return service;
        }
        private async Task LoginAsync()
        {
            var service = await ConnectAsync();
            string userId = id.Text, pass = password.Text, otp = code.Visible ? code.Text : null;
            bool change = false;
            AppUser user;
            try { user = await Task.Run(() => service.Login(userId, pass, otp, out change)); }
            catch (AuthenticationService.TotpRequiredException)
            {
                Panel.Controls.Cast<Control>().First(c => Panel.GetColumn(c) == 0 && Panel.GetRow(c) == Panel.GetRow(code)).Visible = true;
                code.Visible = true;
                BeginInvoke(new Action(() => code.Focus()));
                throw new InvalidOperationException("認証アプリの6桁のコードを入力してください。");
            }
            password.Clear(); code.Clear();
            if (change)
            {
                using (var form = new AuthenticationCredentialsForm(service, user, true))
                    if (form.ShowDialog(this) != DialogResult.OK) throw new InvalidOperationException("ログインには仮パスワードの変更が必要です。");
            }
            if (administratorService != null && !user.Administrator) throw new InvalidOperationException("管理者でログインしてください。");
            VerifiedUser = user;
            if (administratorService == null) { AppAuthentication.Service = service; AppAuthentication.Current = user; }
            DialogResult = DialogResult.OK; Close();
        }
    }

    internal sealed class AuthenticationCreateUserForm : AuthenticationFormBase
    {
        internal AuthenticationCreateUserForm(AuthenticationService service, AppUser actor) : base(actor == null ? "初回管理者登録" : "ユーザー登録")
        {
            var id = Input("ユーザーID"); id.MaxLength = 64;
            var name = Input("表示名");
            var pass = Input("仮パスワード", true); var confirmation = Input("パスワード確認", true);
            var admin = new CheckBox { Text = "管理者", Checked = actor == null, Enabled = actor != null, AutoSize = true }; Row("権限", admin);
            Row("", new Label { Text = actor == null ? $"初回設置時に、信頼できる端末から登録してください。\nパスワードは{AuthenticationCrypto.MinimumPasswordLength}文字以上です。" : $"パスワードは{AuthenticationCrypto.MinimumPasswordLength}文字以上です。\n利用者は初回ログイン時に変更します。", AutoSize = true });
            AcceptButton = ActionButton("登録", async () =>
            {
                if (pass.Text != confirmation.Text) throw new InvalidOperationException("確認用パスワードが一致しません。");
                string userId = id.Text, displayName = name.Text, password = pass.Text; bool administrator = admin.Checked;
                await Task.Run(() => service.CreateUser(actor, userId, displayName, password, administrator));
                DialogResult = DialogResult.OK; Close();
            });
            Row("", Status); FormClosed += (s, e) => { pass.Clear(); confirmation.Clear(); };
        }
    }

    internal sealed class AuthenticationCredentialsForm : AuthenticationFormBase
    {
        private byte[] secret;
        internal AuthenticationCredentialsForm(AuthenticationService service, AppUser user, bool forceChange = false) : base("パスワード・TOTP設定 — " + user.DisplayName)
        {
            ClientSize = new Size(620, 620);
            UseSettingsTheme("パスワード・TOTP設定");
            var passwordMenu = new Button { AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            Row("", passwordMenu);
            var totpMenu = new Button { AutoSize = true, TextAlign = ContentAlignment.MiddleLeft };
            Row("", totpMenu);
            var current = Input("現在のパスワード", true);
            var currentCode = Input("現在のTOTPコード", true); currentCode.MaxLength = 6; currentCode.Enabled = user.TotpEnabled;
            var password = Input("新パスワード", true); var confirmation = Input("新パスワード確認", true);
            var enroll = new CheckBox { Text = "TOTPを登録する", Enabled = !user.TotpEnabled, AutoSize = true }; Row("TOTP", enroll);
            var disable = new CheckBox { Text = "TOTPを解除する", Enabled = user.TotpEnabled && !forceChange, AutoSize = true }; Row("", disable);
            var qr = new PictureBox { Visible = false, SizeMode = PictureBoxSizeMode.CenterImage };
            Row("", qr);
            var key = new TextBox { ReadOnly = true, Multiline = true, Height = 48, Visible = false }; Row("登録キー", key);
            var instructions = new Label { Text = "認証アプリでQRコードを読み取るか、登録キーを手動入力してください。", AutoSize = true };
            Row("", instructions);
            var enrollmentCode = Input("登録確認コード", true); enrollmentCode.Enabled = false; enrollmentCode.MaxLength = 6;
            enroll.CheckedChanged += (s, e) =>
            {
                if (secret != null) Array.Clear(secret, 0, secret.Length);
                secret = enroll.Checked ? AuthenticationCrypto.Random(20) : null;
                key.Text = secret == null ? "" : AuthenticationCrypto.Base32(secret);
                var previous = qr.Image;
                qr.Image = null;
                previous?.Dispose();
                if (enroll.Checked)
                {
                    string uri = "otpauth://totp/OQSDrug:" + Uri.EscapeDataString(user.Id)
                        + "?secret=" + key.Text + "&issuer=OQSDrug&algorithm=SHA1&digits=6&period=30";
                    using (var generator = new QRCodeGenerator())
                    using (var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M))
                    using (var code = new QRCode(data))
                        qr.Image = code.GetGraphic(4);
                    qr.Height = qr.Image.Height;
                }
                ShowRow(qr, enroll.Checked);
                ShowRow(key, enroll.Checked); ShowRow(instructions, enroll.Checked); ShowRow(enrollmentCode, enroll.Checked);
                enrollmentCode.Enabled = enroll.Checked; enrollmentCode.Clear();
                FitSettingsHeight();
            };
            var save = ActionButton("保存", async () =>
            {
                if (password.Text != confirmation.Text) throw new InvalidOperationException("新パスワードの確認が一致しません。");
                if (forceChange && (password.Text.Length == 0 || password.Text == current.Text)) throw new InvalidOperationException("仮パスワードとは異なる新パスワードを入力してください。");
                string oldPass = current.Text, oldCode = currentCode.Text, newPass = password.Text.Length == 0 ? current.Text : password.Text, newCode = enrollmentCode.Text;
                bool clear = disable.Checked;
                await Task.Run(() => service.ChangeCredentials(user, oldPass, oldCode, newPass, secret, newCode, clear));
                DialogResult = DialogResult.OK; Close();
            });
            AcceptButton = save;
            var close = new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, AutoSize = true };
            Row("", close);
            CancelButton = close;

            bool changing = forceChange, configuringTotp = false;
            void ShowRow(Control control, bool visible)
            {
                control.Visible = visible;
                Panel.Controls.Cast<Control>().First(c => Panel.GetRow(c) == Panel.GetRow(control) && Panel.GetColumn(c) == 0).Visible = visible;
            }
            bool ValidCode(TextBox field) => field.Text.Length == 6 && field.Text.All(c => c >= '0' && c <= '9');
            void UpdateSave()
            {
                bool ready = changing && password.Text.Length >= AuthenticationCrypto.MinimumPasswordLength
                    && password.Text == confirmation.Text && password.Text != current.Text;
                bool totpReady = configuringTotp && (disable.Checked || (enroll.Checked && ValidCode(enrollmentCode)));
                save.Enabled = current.TextLength > 0 && (!user.TotpEnabled || ValidCode(currentCode)) && (ready || totpReady);
            }
            void UpdateSections()
            {
                passwordMenu.Text = (changing ? "▼ " : "▶ ") + "パスワードの変更";
                totpMenu.Text = (configuringTotp ? "▼ " : "▶ ") + "TOTPの登録・解除";
                ShowRow(password, changing); ShowRow(confirmation, changing);
                ShowRow(enroll, configuringTotp && !user.TotpEnabled);
                ShowRow(disable, configuringTotp && user.TotpEnabled);
                if (!changing) { password.Clear(); confirmation.Clear(); }
                if (!configuringTotp) { enroll.Checked = false; disable.Checked = false; }
                ShowRow(qr, enroll.Checked); ShowRow(key, enroll.Checked);
                ShowRow(instructions, enroll.Checked); ShowRow(enrollmentCode, enroll.Checked);
                ShowRow(current, changing || configuringTotp);
                ShowRow(currentCode, user.TotpEnabled && (changing || configuringTotp));
                FitSettingsHeight();
                UpdateSave();
            }
            passwordMenu.Enabled = !forceChange;
            totpMenu.Visible = !forceChange;
            passwordMenu.Click += (s, e) => { changing = !changing; configuringTotp = false; UpdateSections(); };
            totpMenu.Click += (s, e) => { configuringTotp = !configuringTotp; changing = false; UpdateSections(); };
            foreach (var input in new[] { current, currentCode, password, confirmation, enrollmentCode })
                input.TextChanged += (s, e) => UpdateSave();
            enroll.CheckedChanged += (s, e) => UpdateSave();
            disable.CheckedChanged += (s, e) => UpdateSave();
            UpdateSections();
            Row("", Status);
            FormClosed += (s, e) =>
            {
                if (secret != null) Array.Clear(secret, 0, secret.Length);
                qr.Image?.Dispose();
                key.Clear(); current.Clear(); currentCode.Clear(); password.Clear(); confirmation.Clear(); enrollmentCode.Clear();
            };
        }
    }

    internal sealed class AuthenticationUsersForm : Form
    {
        private readonly DataGridView grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        internal AuthenticationUsersForm()
        {
            Text = "ユーザー管理"; Size = new Size(760, 420); StartPosition = FormStartPosition.CenterParent;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            Controls.Add(grid); Controls.Add(buttons);
            AddButton(buttons, "更新", RefreshUsers);
            AddButton(buttons, "追加", async () => { using (var f = new AuthenticationCreateUserForm(AppAuthentication.Service, AppAuthentication.Current)) f.ShowDialog(this); await RefreshUsers(); });
            AddButton(buttons, "無効化", async () =>
            {
                string target = Selected();
                if (MessageBox.Show(this, target + " を無効化しますか？", "確認", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                await Task.Run(() => AppAuthentication.Service.DisableUser(AppAuthentication.Current, target)); await RefreshUsers();
            });
            AddButton(buttons, "仮パスワード再発行", async () =>
            {
                string target = Selected();
                using (var f = new AuthenticationResetForm(target)) f.ShowDialog(this);
                await RefreshUsers();
            });
            AddButton(buttons, "再有効化", async () =>
            {
                string target = Selected();
                if (MessageBox.Show(this, target + " を再有効化しますか？", "確認", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                await Task.Run(() => AppAuthentication.Service.EnableUser(AppAuthentication.Current, target)); await RefreshUsers();
            });
            Shown += async (s, e) => await Run(RefreshUsers);
        }
        private string Selected()
        {
            if (grid.CurrentRow == null) throw new InvalidOperationException("ユーザーを選択してください。");
            return Convert.ToString(grid.CurrentRow.Cells["ID"].Value);
        }
        private async Task RefreshUsers() { grid.DataSource = await Task.Run(() => AppAuthentication.Service.Users(AppAuthentication.Current)); }
        private void AddButton(FlowLayoutPanel panel, string text, Func<Task> action)
        {
            var b = new Button { Text = text, AutoSize = true }; panel.Controls.Add(b);
            b.Click += async (s, e) => await Run(action);
        }
        private async Task Run(Func<Task> action)
        {
            Enabled = false;
            try { await action(); }
            catch (InvalidOperationException ex) { MessageBox.Show(this, ex.Message); }
            catch (Exception) { MessageBox.Show(this, "処理に失敗しました。接続・権限を確認してください。"); }
            finally { if (!IsDisposed) Enabled = true; }
        }
    }

    internal sealed class AuthenticationResetForm : AuthenticationFormBase
    {
        internal AuthenticationResetForm(string target) : base("仮パスワード再発行 — " + target)
        {
            Row("", new Label { Text = "本人確認後に実行してください。\nTOTP登録を解除し、他端末のセッションも無効にします。", AutoSize = true });
            var password = Input("仮パスワード", true); var confirm = Input("確認", true);
            ActionButton("再発行", async () =>
            {
                if (password.Text != confirm.Text) throw new InvalidOperationException("確認が一致しません。");
                string value = password.Text;
                await Task.Run(() => AppAuthentication.Service.ResetPassword(AppAuthentication.Current, target, value));
                DialogResult = DialogResult.OK; Close();
            });
            Row("", Status); FormClosed += (s, e) => { password.Clear(); confirm.Clear(); };
        }
    }
}
