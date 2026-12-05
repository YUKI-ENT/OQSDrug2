using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Configuration;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using System.Xml.Serialization;
using System.Xml.XPath;
using static OQSDrug.CommonFunctions;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Button;

namespace OQSDrug
{
    public partial class Form2 : Form
    {
        private Form1 form1;
        private int filePatientLinkIndex;
        private System.Windows.Forms.CheckBox checkBoxInteractionCheck;
        private System.Windows.Forms.CheckBox checkBoxInteractionErrorPopup;
        private Label labelInteractionCheck;
        private System.Windows.Forms.CheckBox checkBoxImportNotification;
        private System.Windows.Forms.CheckBox checkBoxStopOnAccessProcess;
        private Label labelAccessProcessWarning;

        public Form2(Form1 parentForm)
        {
            AppAuthentication.CheckAccess("settings.enter", admin: true);
            InitializeComponent();
            if (Properties.Settings.Default.DBtype == "pg")
            {
                var policy = new System.Windows.Forms.CheckBox { Text = "職員ログインを使用する", AutoSize = true,
                    Location = new Point(150, 62), AutoCheck = false };
                groupBox1.Controls.Add(policy);
                var service = AppAuthentication.ConfiguredService();
                policy.Checked = service.RequiresLogin();
                policy.Click += (s,e) =>
                {
                    try
                    {
                        bool enable = !policy.Checked;
                        if (!enable && AppAuthentication.Current?.Administrator != true)
                            throw new InvalidOperationException("解除には管理者ログインが必要です。");
                        using (var login = new AuthenticationLoginForm(service))
                        {
                            if (login.ShowDialog(this) != DialogResult.OK) return;
                            if (!enable && login.VerifiedUser.Id != AppAuthentication.Current.Id)
                                throw new InvalidOperationException("ログイン中の管理者で確認してください。");
                            service.SetLoginRequired(login.VerifiedUser,enable);
                        }
                        MessageBox.Show(this,"職員ログインの設定を変更しました。再起動してください。");
                        Application.Exit();
                    }
                    catch (Exception) { MessageBox.Show(this,"設定を変更できません。接続と管理者権限を確認してください。"); }
                };
            }
            checkBoxImportNotification = new System.Windows.Forms.CheckBox
            {
                Name = "checkBoxImportNotification", Text = "取込完了時にWindowsの通知を表示する",
                AutoSize = true, Location = new Point(16, 340), TabIndex = 100,
                Checked = Properties.Settings.Default.ImportNotificationEnabled
            };
            tabPageMain.Controls.Add(checkBoxImportNotification);
            checkBoxStopOnAccessProcess = new System.Windows.Forms.CheckBox
            {
                Name = "checkBoxStopOnAccessProcess",
                Text = "Access起動時はdatadyna.mdbの取込を停止する（推奨）",
                AutoSize = true, Location = new Point(16, 368), TabIndex = 101,
                Checked = Properties.Settings.Default.StopOnAccessProcess
            };
            toolTipSetting.SetToolTip(checkBoxStopOnAccessProcess,
                "MDB読み取りでT_資格確認結果表示を使用するときに適用します。\r\n"
                + "ON: Accessアプリの種類を問わず、起動を検知すると取得動作を停止します。\r\n"
                + "OFF: 他のAccessアプリを起動しても停止しません。ダイナミクスの自動識別は行いません。");
            labelAccessProcessWarning = new Label
            {
                Name = "labelAccessProcessWarning", AutoSize = false,
                Location = new Point(32, 392), Size = new Size(535, 38),
                Text = "解除する場合は、このPCでダイナミクスを起動しないでください。\r\n"
                    + "datadyna.mdbへの同時アクセスによるデータ破損のリスクがあります。"
            };
            tabPageMain.Controls.Add(checkBoxStopOnAccessProcess);
            tabPageMain.Controls.Add(labelAccessProcessWarning);
            checkBoxInteractionCheck = new System.Windows.Forms.CheckBox { Name = "checkBoxInteractionCheck", Text = "相互作用チェックを行う（COM連携の場合のみ）",
                AutoSize = true, Location = new Point(20, 200), Checked = Properties.Settings.Default.InteractionCheckEnabled,
                Visible = radioButtonDynamicsCom.Checked };
            labelInteractionCheck = new Label { AutoSize = true, Location = new Point(20, 252),
                Text = "当日ダイナの「外来加算」押下時に他院薬を照合します（COM連携とPostgreSQLが必要）", Visible = radioButtonDynamicsCom.Checked };
            checkBoxInteractionErrorPopup = new System.Windows.Forms.CheckBox
            {
                Name = "checkBoxInteractionErrorPopup", Text = "エラーメッセージポップアップ",
                AutoSize = true, Location = new Point(40, 226),
                Checked = Properties.Settings.Default.InteractionErrorPopupEnabled,
                Visible = radioButtonDynamicsCom.Checked, Enabled = checkBoxInteractionCheck.Checked
            };
            checkBoxInteractionCheck.CheckedChanged += (s, e) =>
                checkBoxInteractionErrorPopup.Enabled = checkBoxInteractionCheck.Checked;
            tabPageViewer.Controls.Add(checkBoxInteractionErrorPopup);
            tabPageViewer.Controls.Add(checkBoxInteractionCheck);
            tabPageViewer.Controls.Add(labelInteractionCheck);
            InitializePmdaDocumentSettingsTab();
            form1 = parentForm; // Form1のインスタンスを受け取る
        }

        private void Form2_Load(object sender, EventArgs e)
        {
            initForm();
        }
            
        private void initForm()
        {
            // 設定値を読み込む
            textBoxOQSDrugData.Text = Properties.Settings.Default.OQSDrugData;
            textBoxDatadyna.Text = Properties.Settings.Default.Datadyna;
            radioButtonDynamicsCom.Checked = Properties.Settings.Default.DynamicsUseCom;
            radioButtonDynamicsMdb.Checked = !Properties.Settings.Default.DynamicsUseCom;
            checkBoxStopOnAccessProcess.Checked = Properties.Settings.Default.StopOnAccessProcess;
            UpdateDynamicsSourceControls();
            textBoxOQSFolder.Text = Properties.Settings.Default.OQSFolder;
            
            textBoxMCode.Text = Properties.Settings.Default.MCode;

            comboBoxTimerSecond.Items.AddRange(new object[] { 10, 30, 60 });
            int TimerInterval = Properties.Settings.Default.TimerInterval;
            // 該当する値を選択
            if (comboBoxTimerSecond.Items.Contains(TimerInterval))
            {
                comboBoxTimerSecond.SelectedItem = TimerInterval;
            }
            else
            {
                comboBoxTimerSecond.SelectedItem = 30;
            }

            //PDFはやめる
            Properties.Settings.Default.DrugFileCategory = 4;
            // YZspan: 初期値は既定で設定ファイル側に持たせる。ここではUIに選択肢を用意する。
            Properties.Settings.Default.KensinFileCategory = 0;
            Properties.Settings.Default.Save();

            // YZspan 選択肢（12,24,36,48,60）を用意
            comboBoxYZspan.Items.AddRange(new object[] { 12, 24, 36, 48, 60 });
            int savedYZ = Properties.Settings.Default.YZspan;
            if (comboBoxYZspan.Items.Contains(savedYZ))
            {
                comboBoxYZspan.SelectedItem = savedYZ;
            }
            else
            {
                comboBoxYZspan.SelectedItem = 24; // デフォルト
            }

            comboBoxYZRequeryHours.Items.AddRange(new object[] {3,6,12, 24 });
            int savedYZRequery = Properties.Settings.Default.YZRequeryHours;
            if (comboBoxYZRequeryHours.Items.Contains(savedYZRequery))
            {
                comboBoxYZRequeryHours.SelectedItem = savedYZRequery;
            }
            else
            {
                comboBoxYZRequeryHours.SelectedItem = 12; // デフォルト
            }

            textBoxTemprs.Text = Properties.Settings.Default.temprs;

            checkBoxTopmost.Checked = Properties.Settings.Default.ViewerTopmost;

            checkBoxMinimumStart.Checked = Properties.Settings.Default.MinimumStart;

            int savedIndex = Properties.Settings.Default.RSBID;
            if (savedIndex >= 0 && savedIndex < comboBoxRSBID.Items.Count)
            {
                comboBoxRSBID.SelectedIndex = savedIndex;
            }
            else
            {
                comboBoxRSBID.SelectedIndex = 0;
            }

            filePatientLinkIndex = comboBoxRSBID.SelectedIndex;
            UpdateDynamicsSourceControls();

            checkBoxKeepXml.Checked = Properties.Settings.Default.KeepXml;

            checkBoxRSBreloadXml.Checked = Properties.Settings.Default.RSBXml;
            checkBoxRSBXmlConvertToShiftJis.Checked = Properties.Settings.Default.RSBXmlConvertToShiftJis;
            textBoxRSBxmlURL.Text = Properties.Settings.Default.RSBXmlURL;
            checkBoxKeepXml_CheckedChanged(this, EventArgs.Empty);

            //comboBoxDynaTable.SelectedItem = Properties.Settings.Default.DynaTable;

            comboBoxViewSpan.Items.AddRange(new object[] { 0, 1, 3, 6, 12 });
            if (comboBoxViewSpan.Items.Contains(Properties.Settings.Default.ViewerSpan))
            {
                comboBoxViewSpan.SelectedItem = Properties.Settings.Default.ViewerSpan;
            }
            else
            {
                comboBoxViewSpan.SelectedIndex = 3;
            }

            checkBoxOmitMyOrg.Checked = Properties.Settings.Default.OmitMyOrg;

            checkBoxAutoStart.Checked = Properties.Settings.Default.AutoStart;


            checkBoxLLMHttps.Checked = Properties.Settings.Default.LLMuseHttps;
            textBoxLLMserver.Text = Properties.Settings.Default.LLMserver;
            textBoxLLMport.Text = Properties.Settings.Default.LLMport.ToString();
            textBoxLLMtimeout.Text = Properties.Settings.Default.LLMtimeout.ToString();
            textBoxLLMapikey.Text = decodePassword(Properties.Settings.Default.LLMapikey);

            checkBoxAI.Checked = Properties.Settings.Default.AIauto;

            checkBoxBulkHoumonAutoEnabled.Checked = Properties.Settings.Default.BulkHoumonAutoEnabled;
            numericUpDownBulkHoumonConsentDaysBack.Value = ClampNumericValue(
                numericUpDownBulkHoumonConsentDaysBack,
                Properties.Settings.Default.BulkHoumonConsentDaysBack);
            numericUpDownBulkHoumonConsentDaysForward.Value = ClampNumericValue(
                numericUpDownBulkHoumonConsentDaysForward,
                Properties.Settings.Default.BulkHoumonConsentDaysForward);
            numericUpDownBulkHoumonPollIntervalSeconds.Value = ClampNumericValue(
                numericUpDownBulkHoumonPollIntervalSeconds,
                Properties.Settings.Default.BulkHoumonPollIntervalSeconds);
            numericUpDownBulkHoumonAutoIntervalMinutes.Value = ClampNumericValue(
                numericUpDownBulkHoumonAutoIntervalMinutes,
                Properties.Settings.Default.BulkHoumonAutoIntervalMinutes);
            numericUpDownBulkHoumonMaxRetryCount.Value = ClampNumericValue(
                numericUpDownBulkHoumonMaxRetryCount,
                Properties.Settings.Default.BulkHoumonMaxRetryCount);
            checkBoxBulkOnlineAutoEnabled.Checked = Properties.Settings.Default.BulkOnlineAutoEnabled;
            radioButtonBulkOnlineConsentDates.Checked = Properties.Settings.Default.BulkOnlineUseConsentDates;
            radioButtonBulkOnlineExaminationDates.Checked = !Properties.Settings.Default.BulkOnlineUseConsentDates;
            numericUpDownBulkOnlineConsentDaysBack.Value = ClampNumericValue(
                numericUpDownBulkOnlineConsentDaysBack,
                Properties.Settings.Default.BulkOnlineConsentDaysBack);
            numericUpDownBulkOnlineConsentDaysForward.Value = ClampNumericValue(
                numericUpDownBulkOnlineConsentDaysForward,
                Properties.Settings.Default.BulkOnlineConsentDaysForward);
            numericUpDownBulkOnlineExaminationDaysBack.Value = ClampNumericValue(
                numericUpDownBulkOnlineExaminationDaysBack,
                Properties.Settings.Default.BulkOnlineExaminationDaysBack);
            numericUpDownBulkOnlineExaminationDaysForward.Value = ClampNumericValue(
                numericUpDownBulkOnlineExaminationDaysForward,
                Properties.Settings.Default.BulkOnlineExaminationDaysForward);
            numericUpDownBulkOnlinePollIntervalSeconds.Value = ClampNumericValue(
                numericUpDownBulkOnlinePollIntervalSeconds,
                Properties.Settings.Default.BulkOnlinePollIntervalSeconds);
            numericUpDownBulkOnlineAutoIntervalMinutes.Value = ClampNumericValue(
                numericUpDownBulkOnlineAutoIntervalMinutes,
                Properties.Settings.Default.BulkOnlineAutoIntervalMinutes);
            numericUpDownBulkOnlineMaxRetryCount.Value = ClampNumericValue(
                numericUpDownBulkOnlineMaxRetryCount,
                Properties.Settings.Default.BulkOnlineMaxRetryCount);
            checkBoxBulkMedicalAidAutoEnabled.Checked = Properties.Settings.Default.BulkMedicalAidAutoEnabled;
            numericUpDownBulkMedicalAidMonthBack.Value = ClampNumericValue(
                numericUpDownBulkMedicalAidMonthBack,
                Properties.Settings.Default.BulkMedicalAidMonthBack);
            numericUpDownBulkMedicalAidMonthForward.Value = ClampNumericValue(
                numericUpDownBulkMedicalAidMonthForward,
                Properties.Settings.Default.BulkMedicalAidMonthForward);
            numericUpDownBulkMedicalAidPollIntervalSeconds.Value = ClampNumericValue(
                numericUpDownBulkMedicalAidPollIntervalSeconds,
                Properties.Settings.Default.BulkMedicalAidPollIntervalSeconds);
            numericUpDownBulkMedicalAidAutoIntervalMinutes.Value = ClampNumericValue(
                numericUpDownBulkMedicalAidAutoIntervalMinutes,
                Properties.Settings.Default.BulkMedicalAidAutoIntervalMinutes);
            numericUpDownBulkMedicalAidMaxRetryCount.Value = ClampNumericValue(
                numericUpDownBulkMedicalAidMaxRetryCount,
                Properties.Settings.Default.BulkMedicalAidMaxRetryCount);
            comboBoxBulkStatusWindowMode.Items.Clear();
            comboBoxBulkStatusWindowMode.Items.AddRange(new object[]
            {
                "表示しない",
                "最小化で表示",
                "通常表示"
            });
            int bulkStatusWindowMode = Properties.Settings.Default.BulkStatusWindowMode;
            if (bulkStatusWindowMode < 0 || bulkStatusWindowMode >= comboBoxBulkStatusWindowMode.Items.Count)
            {
                bulkStatusWindowMode = 1;
            }
            comboBoxBulkStatusWindowMode.SelectedIndex = bulkStatusWindowMode;
            checkBoxBulkAutoSendToFaceEnabled.Checked = Properties.Settings.Default.BulkAutoSendToFaceEnabled;


            //LLM Model list
            // 設定から既定モデル名を取得
            var def = (Properties.Settings.Default.LLMmodel ?? "").Trim();

            // 表示用バインディング
            comboBoxLLMModels.DisplayMember = "Name";
            comboBoxLLMModels.ValueMember = "Name";

            // 既定があればそれだけ先に見せる（未設定ならプレースホルダ）
            List<ModelInfo> _models = null;
            if (!string.IsNullOrWhiteSpace(def))
                _models = new List<ModelInfo> { new ModelInfo { Name = def } };
            else
                _models = new List<ModelInfo> { new ModelInfo { Name = "(モデル未設定)" } };

            comboBoxLLMModels.DataSource = null;            // 念のため
            comboBoxLLMModels.DataSource = _models;
            comboBoxLLMModels.SelectedIndex = 0;

            if (Properties.Settings.Default.DBtype != "pg")
            {
                radioButtonMDB.Checked = true;
                radioButtonPG.Checked = false;

                textBoxOQSDrugData.Enabled = true;
                buttonOQSDrugData.Enabled = true;
                labelMDB1.Enabled = true;
                labelPG1.Enabled = false;
                labelPG2.Enabled = false;
                labelPG3.Enabled = false;
                labelPG4.Enabled = false;
                labelLLMserver.Enabled = false;
                labelLLMport.Enabled = false;
                labelLLMmodel.Enabled = false;
                labelLLMtimeout.Enabled = false;
                labelLLMapikey.Enabled = false;

                textBoxLLMserver.Enabled = false;
                textBoxLLMport.Enabled = false;
                checkBoxLLMHttps.Enabled = false;
                //textBoxLLMmodel.Enabled = false ;
                textBoxLLMtimeout.Enabled = false;
                textBoxLLMapikey.Enabled = false;
                comboBoxLLMModels.Enabled = false;
                buttonGetModels.Enabled = false;

                checkBoxAI.Enabled = false ;
            }
            else
            {
                radioButtonMDB.Checked = false;
                radioButtonPG.Checked = true;

                textBoxOQSDrugData.Enabled = false;
                buttonOQSDrugData.Enabled = false;
                labelMDB1.Enabled = false;
                labelPG1.Enabled = true;
                labelPG2.Enabled = true;
                labelPG3.Enabled = true;
                labelPG4.Enabled = true;
                labelLLMserver.Enabled = true;
                labelLLMport.Enabled = true;
                labelLLMmodel.Enabled = true;
                labelLLMtimeout.Enabled = true;
                labelLLMapikey.Enabled = true;

                textBoxLLMserver.Enabled = true;
                textBoxLLMport.Enabled = true;
                checkBoxLLMHttps.Enabled = true;
                //textBoxLLMmodel.Enabled = true;
                textBoxLLMtimeout.Enabled = true;
                textBoxLLMapikey.Enabled = true;
                comboBoxLLMModels.Enabled = true;
                buttonGetModels.Enabled = true;

                checkBoxAI.Enabled = true;
            }

            //DIviewer
            if(Properties.Settings.Default.DIviewer == "RSB")
            {
                radioButtonRSB.Checked = true;
                radioButtonSGML.Checked = false;
            }
            else
            {
                radioButtonRSB.Checked = false;
                radioButtonSGML.Checked = true;
            }

            LoadPmdaDocumentSettings();

        }

        private bool SaveSettings()
        {
            if (!AppAuthentication.TryAuthorize(this, "settings.save", true)) return false;
            bool accessProcessGuardChanged = Properties.Settings.Default.StopOnAccessProcess != checkBoxStopOnAccessProcess.Checked;
            Properties.Settings.Default.OQSDrugData = textBoxOQSDrugData.Text;
            Properties.Settings.Default.Datadyna =textBoxDatadyna.Text;
            Properties.Settings.Default.DynamicsUseCom = radioButtonDynamicsCom.Checked;
            Properties.Settings.Default.StopOnAccessProcess = checkBoxStopOnAccessProcess.Checked;
            Properties.Settings.Default.InteractionCheckEnabled = checkBoxInteractionCheck.Checked;
            Properties.Settings.Default.InteractionErrorPopupEnabled = checkBoxInteractionErrorPopup.Checked;
            Properties.Settings.Default.OQSFolder = textBoxOQSFolder.Text;
            

            Properties.Settings.Default.MCode = textBoxMCode.Text;

            Properties.Settings.Default.TimerInterval = Convert.ToUInt16(comboBoxTimerSecond.SelectedItem.ToString());

          
            Properties.Settings.Default.temprs = textBoxTemprs.Text;

            Properties.Settings.Default.ViewerTopmost = checkBoxTopmost.Checked ;

            Properties.Settings.Default.MinimumStart = checkBoxMinimumStart.Checked;

            Properties.Settings.Default.RSBID = radioButtonDynamicsCom.Checked
                ? filePatientLinkIndex : comboBoxRSBID.SelectedIndex;

            Properties.Settings.Default.KeepXml = checkBoxKeepXml.Checked;
            Properties.Settings.Default.RSBXml = checkBoxRSBreloadXml.Checked;
            Properties.Settings.Default.RSBXmlConvertToShiftJis = checkBoxRSBXmlConvertToShiftJis.Checked;
            Properties.Settings.Default.RSBXmlURL = textBoxRSBxmlURL.Text;

            //Properties.Settings.Default.DynaTable = comboBoxDynaTable.SelectedItem.ToString();

            Properties.Settings.Default.ViewerSpan = Convert.ToInt16(comboBoxViewSpan.SelectedItem.ToString());

            // 薬剤取得期間
            if (comboBoxYZspan.SelectedItem != null)
            {
                Properties.Settings.Default.YZspan = Convert.ToInt16(comboBoxYZspan.SelectedItem.ToString());
            }

            if (comboBoxYZRequeryHours.SelectedItem != null)
            {
                Properties.Settings.Default.YZRequeryHours = Convert.ToInt16(comboBoxYZRequeryHours .SelectedItem.ToString());
            }


            Properties.Settings.Default.OmitMyOrg = checkBoxOmitMyOrg.Checked;

            Properties.Settings.Default.AutoStart = checkBoxAutoStart.Checked;
            Properties.Settings.Default.ImportNotificationEnabled = checkBoxImportNotification.Checked;


            if(radioButtonMDB.Checked)
            {
                Properties.Settings.Default.DBtype = "mdb";
            }
            else
            {
                Properties.Settings.Default.DBtype = "pg";
            }

            Properties.Settings.Default.AIauto = checkBoxAI.Checked;
            Properties.Settings.Default.LLMuseHttps = checkBoxLLMHttps.Checked;
            Properties.Settings.Default.LLMserver = textBoxLLMserver.Text;
            Properties.Settings.Default.LLMport = Convert.ToInt32(textBoxLLMport.Text);
            Properties.Settings.Default.LLMtimeout = Convert.ToInt16(textBoxLLMtimeout.Text);
            string modelName = comboBoxLLMModels.Text?.Trim() ?? string.Empty;
            if (!string.Equals(modelName, "(モデル未設定)", StringComparison.Ordinal))
                Properties.Settings.Default.LLMmodel = modelName;
            Properties.Settings.Default.LLMapikey = encodePassword(textBoxLLMapikey.Text ?? string.Empty);

            Properties.Settings.Default.BulkHoumonAutoEnabled = checkBoxBulkHoumonAutoEnabled.Checked;
            Properties.Settings.Default.BulkHoumonConsentDaysBack = Decimal.ToInt32(numericUpDownBulkHoumonConsentDaysBack.Value);
            Properties.Settings.Default.BulkHoumonConsentDaysForward = Decimal.ToInt32(numericUpDownBulkHoumonConsentDaysForward.Value);
            Properties.Settings.Default.BulkHoumonPollIntervalSeconds = Decimal.ToInt32(numericUpDownBulkHoumonPollIntervalSeconds.Value);
            Properties.Settings.Default.BulkHoumonAutoIntervalMinutes = Decimal.ToInt32(numericUpDownBulkHoumonAutoIntervalMinutes.Value);
            Properties.Settings.Default.BulkHoumonMaxRetryCount = Decimal.ToInt32(numericUpDownBulkHoumonMaxRetryCount.Value);
            Properties.Settings.Default.BulkOnlineAutoEnabled = checkBoxBulkOnlineAutoEnabled.Checked;
            Properties.Settings.Default.BulkOnlineUseConsentDates = radioButtonBulkOnlineConsentDates.Checked;
            Properties.Settings.Default.BulkOnlineConsentDaysBack = Decimal.ToInt32(numericUpDownBulkOnlineConsentDaysBack.Value);
            Properties.Settings.Default.BulkOnlineConsentDaysForward = Decimal.ToInt32(numericUpDownBulkOnlineConsentDaysForward.Value);
            Properties.Settings.Default.BulkOnlineExaminationDaysBack = Decimal.ToInt32(numericUpDownBulkOnlineExaminationDaysBack.Value);
            Properties.Settings.Default.BulkOnlineExaminationDaysForward = Decimal.ToInt32(numericUpDownBulkOnlineExaminationDaysForward.Value);
            Properties.Settings.Default.BulkOnlinePollIntervalSeconds = Decimal.ToInt32(numericUpDownBulkOnlinePollIntervalSeconds.Value);
            Properties.Settings.Default.BulkOnlineAutoIntervalMinutes = Decimal.ToInt32(numericUpDownBulkOnlineAutoIntervalMinutes.Value);
            Properties.Settings.Default.BulkOnlineMaxRetryCount = Decimal.ToInt32(numericUpDownBulkOnlineMaxRetryCount.Value);
            Properties.Settings.Default.BulkMedicalAidAutoEnabled = checkBoxBulkMedicalAidAutoEnabled.Checked;
            Properties.Settings.Default.BulkMedicalAidMonthBack = Decimal.ToInt32(numericUpDownBulkMedicalAidMonthBack.Value);
            Properties.Settings.Default.BulkMedicalAidMonthForward = Decimal.ToInt32(numericUpDownBulkMedicalAidMonthForward.Value);
            Properties.Settings.Default.BulkMedicalAidPollIntervalSeconds = Decimal.ToInt32(numericUpDownBulkMedicalAidPollIntervalSeconds.Value);
            Properties.Settings.Default.BulkMedicalAidAutoIntervalMinutes = Decimal.ToInt32(numericUpDownBulkMedicalAidAutoIntervalMinutes.Value);
            Properties.Settings.Default.BulkMedicalAidMaxRetryCount = Decimal.ToInt32(numericUpDownBulkMedicalAidMaxRetryCount.Value);
            Properties.Settings.Default.BulkStatusWindowMode = comboBoxBulkStatusWindowMode.SelectedIndex >= 0
                ? comboBoxBulkStatusWindowMode.SelectedIndex
                : 1;
            Properties.Settings.Default.BulkAutoSendToFaceEnabled = checkBoxBulkAutoSendToFaceEnabled.Checked;

            Properties.Settings.Default.DIviewer = (radioButtonRSB.Checked) ? "RSB" : "SGML"; 
            SavePmdaDocumentSettings();

            Properties.Settings.Default.Save();
            if (accessProcessGuardChanged)
                _ = AddLogAsync(Properties.Settings.Default.StopOnAccessProcess
                    ? "[設定] Access起動時のdatadyna.mdb取込停止を有効にしました。"
                    : "[設定] Access起動時のdatadyna.mdb取込停止を解除しました。ダイナミクスの自動識別は行いません。");
            return true;
        }

        private void buttonOQSDrugData_Click(object sender, EventArgs e)
        {
            // ファイル選択ダイアログの設定
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "MDB files (*.mdb)|*.mdb|All files (*.*)|*.*";
            openFileDialog.Title = "OQSDrug_data.mdbを選択してください";

            // ダイアログを表示して結果を確認
            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                // 選択したファイルパスをテキストボックスに設定
                textBoxOQSDrugData.Text = openFileDialog.FileName;
            }
            
        }

        private void DynamicsSource_CheckedChanged(object sender, EventArgs e)
        {
            UpdateDynamicsSourceControls();
        }

        private void UpdateDynamicsSourceControls()
        {
            bool useCom = radioButtonDynamicsCom.Checked;
            if (checkBoxStopOnAccessProcess != null) checkBoxStopOnAccessProcess.Enabled = !useCom;
            if (labelAccessProcessWarning != null) labelAccessProcessWarning.Enabled = !useCom;
            if (checkBoxInteractionCheck != null) checkBoxInteractionCheck.Visible = useCom;
            if (labelInteractionCheck != null) labelInteractionCheck.Visible = useCom;
            if (checkBoxInteractionErrorPopup != null) checkBoxInteractionErrorPopup.Visible = useCom;
            if (useCom)
            {
                if (comboBoxRSBID.SelectedIndex >= 0 && comboBoxRSBID.SelectedIndex < 5)
                    filePatientLinkIndex = comboBoxRSBID.SelectedIndex;
                if (!comboBoxRSBID.Items.Contains("COM連携")) comboBoxRSBID.Items.Add("COM連携");
                comboBoxRSBID.SelectedItem = "COM連携";
            }
            else if (comboBoxRSBID.Items.Contains("COM連携"))
            {
                comboBoxRSBID.Items.Remove("COM連携");
                comboBoxRSBID.SelectedIndex = filePatientLinkIndex;
            }
            comboBoxRSBID.Enabled = !useCom;
            textBoxDatadyna.Enabled = !useCom;
            buttonDatadyna.Enabled = !useCom;
            label17.Text = useCom
                ? "起動中の電カルから取得します。MDBの場所の指定は不要です。\r\n電カル未起動時は、タイマーで接続を再確認します。"
                : "電カル稼働PCではクライアントダイナ、それ以外はdatadyna.mdbを指定。\r\nクライアント更新でファイル名が変わった場合は再指定してください。";
        }

        private void buttonDatadyna_Click(object sender, EventArgs e)
        {
            // ファイル選択ダイアログの設定
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "MDB files (*.mdb)|*.mdb|All files (*.*)|*.*";
            openFileDialog.Title = "Datadyna.mdbを選択してください";

            // ダイアログを表示して結果を確認
            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                // 選択したファイルパスをテキストボックスに設定
                textBoxDatadyna.Text = openFileDialog.FileName;
            }
        }

        private void buttonOQSFolder_Click(object sender, EventArgs e)
        {
            // フォルダ選択ダイアログを開く
            using (FolderBrowserDialog folderDialog = new FolderBrowserDialog())
            {
                folderDialog.Description = "OQSフォルダを選択してください";
                folderDialog.ShowNewFolderButton = true;

                // ダイアログを表示して結果を確認
                if (folderDialog.ShowDialog() == DialogResult.OK)
                {
                    // 選択したフォルダパスをテキストボックスに設定
                    textBoxOQSFolder.Text = folderDialog.SelectedPath;
                }
            }
        }

                        
        private void buttonCancel_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("設定を保存せずに閉じますがよろしいですか？", "確認", MessageBoxButtons.OKCancel) == DialogResult.OK)
            {
                this.Close();
            }
        }

        private void buttonSaveExit_Click(object sender, EventArgs e)
        {
            if (!SaveSettings()) return;

            this.Close();
        }


        private void buttonSave_Click(object sender, EventArgs e)
        {
            if (!SaveSettings()) return;
            // 確認のためメッセージ表示
            MessageBox.Show("設定が保存されました");
        }

        private void buttonViewerPositionReset_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("薬歴フォームを閉じて、位置をリセットします", "", MessageBoxButtons.OKCancel) == DialogResult.OK)
            {
                // Form1からForm3を取得して閉じる
                if (form1.formDIInstance != null && !form1.formDIInstance.IsDisposed)
                {
                    form1.formDIInstance.Close();
                }
                Properties.Settings.Default.ViewerBounds = new Rectangle(100, 100, 800, 600);

                if (form1.formTKKInstance != null && !form1.formTKKInstance.IsDisposed)
                {
                    form1.formTKKInstance.Close();
                }
                Properties.Settings.Default.TKKBounds = new Rectangle(100, 100, 500, 600);
                MessageBox.Show("リセットしました");
            }
        }

        /// <summary>
        /// 現在の設定をXMLファイルにエクスポート（保存）
        /// </summary>
        private void buttonExport_Click(object sender, EventArgs e)
        {
            if (!AppAuthentication.TryAuthorize(this, "settings.export", true)) return;
            string settingsFilePath;

            SaveFileDialog op = new SaveFileDialog();
            op.Title = "設定の保存先";
            op.FileName = "OQSDrug.config";
            op.InitialDirectory = System.Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            op.Filter = "configファイル(*.config)|*.config|すべてのファイル(*.*)|*.*";
            op.FilterIndex = 1;
            op.RestoreDirectory = true;
            op.CheckFileExists = false;
            op.CheckPathExists = true;

            if (op.ShowDialog(this) == DialogResult.OK)
            {
                settingsFilePath = op.FileName;
                Properties.Settings.Default.Save();
                var config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
                config.SaveAs(settingsFilePath);
                MessageBox.Show("設定を保存しました");
            }
            op.Dispose();
        }
        private void buttonImport_Click(object sender, EventArgs e)
        {
            if (!AppAuthentication.TryAuthorize(this, "settings.import", true)) return;
            OpenFileDialog op = new OpenFileDialog();
            op.Title = "設定ファイルの読込";
            op.FileName = "OQSDrug.config";
            op.InitialDirectory = System.Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            op.Filter = "configファイル(*.config)|*.config|すべてのファイル(*.*)|*.*";
            op.FilterIndex = 1;
            op.RestoreDirectory = true;
            op.CheckFileExists = false;
            op.CheckPathExists = true;

            if (op.ShowDialog(this) == DialogResult.OK)
            {
                string settingsFilePath = op.FileName;
                Properties.Settings appSettings = Properties.Settings.Default;

                try
                {
                    var config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);

                    string appSettingsXmlName = Properties.Settings.Default.Context["GroupName"].ToString();
                    // returns "MyApplication.Properties.Settings";

                    // Open settings file as XML
                    var import = XDocument.Load(settingsFilePath);
                    // Get the whole XML inside the settings node
                    var settings = import.XPathSelectElements("//" + appSettingsXmlName);

                    config.GetSectionGroup("userSettings")
                        .Sections[appSettingsXmlName]
                        .SectionInformation
                        .SetRawXml(settings.Single().ToString());
                    config.Save(ConfigurationSaveMode.Modified);
                    ConfigurationManager.RefreshSection("userSettings");

                    appSettings.Reload();
                    initForm();

                    MessageBox.Show("設定を読み込みました");
                }
                catch (Exception ex) // Should make this more specific
                {
                    // Could not import settings.
                    appSettings.Reload(); // from last set saved, not defaults
                    MessageBox.Show(ex.ToString());
                }
            }

            op.Dispose();

        }

       
        private void checkBoxKeepXml_CheckedChanged(object sender, EventArgs e)
        {
            checkBoxRSBreloadXml.Enabled = checkBoxKeepXml.Checked;
            checkBoxRSBXmlConvertToShiftJis.Enabled = checkBoxKeepXml.Checked;
            textBoxRSBxmlURL.Enabled = checkBoxKeepXml.Checked;

            if(!checkBoxKeepXml.Checked )
            {
                checkBoxRSBreloadXml.Checked = false;
                checkBoxRSBXmlConvertToShiftJis.Checked = false;
            }
        }

        
        private void buttonPGupload_Click(object sender, EventArgs e)
        {
            if (!SaveSettings()) return;

            try
            {
                using (var uploadForm = new FormPGupload()) uploadForm.ShowDialog(this);
            }
            catch (InvalidOperationException ex) { MessageBox.Show(this,ex.Message); }
            catch (Exception) { MessageBox.Show(this,"PostgreSQLの接続・認証設定を確認できません。"); }

        }

        private void SetDBtype()
        {
            if (radioButtonMDB.Checked)
            {
                textBoxOQSDrugData.Enabled = true;
                buttonOQSDrugData.Enabled = true;
                labelMDB1.Enabled = true;
                labelPG1.Enabled = false;
                labelPG2.Enabled = false;
                labelPG3.Enabled = false;
                labelPG4.Enabled = false;


                checkBoxAI.Enabled = false;
                textBoxLLMserver.Enabled = false;
                textBoxLLMport.Enabled = false;
                checkBoxLLMHttps.Enabled = false;
                buttonGetModels.Enabled = false;
                comboBoxLLMModels.Enabled = false;
                textBoxLLMtimeout.Enabled = false;
                textBoxLLMapikey.Enabled = false;

                labelLLMserver.Enabled = false;
                labelLLMmodel.Enabled = false;
                labelLLMport.Enabled = false;
                labelLLMtimeout.Enabled = false;
                labelLLMapikey.Enabled = false;

            }
            else
            {
                textBoxOQSDrugData.Enabled = false;
                buttonOQSDrugData.Enabled = false;
                labelMDB1.Enabled = false;
                labelPG1.Enabled = true;
                labelPG2.Enabled = true;
                labelPG3.Enabled = true;
                labelPG4.Enabled = true;


                checkBoxAI.Enabled = true;
                textBoxLLMserver.Enabled = true;
                textBoxLLMport.Enabled = true;
                checkBoxLLMHttps.Enabled = true;
                buttonGetModels.Enabled = true;
                comboBoxLLMModels.Enabled = true;
                textBoxLLMtimeout.Enabled = true;
                textBoxLLMapikey.Enabled = true;

                labelLLMserver.Enabled = true;
                labelLLMmodel.Enabled = true;
                labelLLMport.Enabled = true;
                labelLLMtimeout.Enabled = true;
                labelLLMapikey.Enabled = true;
            }
        }

        private void radioButtonMDB_CheckedChanged(object sender, EventArgs e)
        {
            SetDBtype();
        }

        private void radioButtonPG_CheckedChanged(object sender, EventArgs e)
        {
            SetDBtype();
        }

        private void textBoxLLMserver_TextChanged(object sender, EventArgs e)
        {
            string server = textBoxLLMserver.Text.TrimStart();
            if (server.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                checkBoxLLMHttps.Checked = true;
            else if (server.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                checkBoxLLMHttps.Checked = false;
        }

        private void checkBoxLLMHttps_Click(object sender, EventArgs e)
        {
            string server = textBoxLLMserver.Text.TrimStart();
            string oldPrefix = checkBoxLLMHttps.Checked ? "http://" : "https://";
            if (server.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string newPrefix = checkBoxLLMHttps.Checked ? "https://" : "http://";
                textBoxLLMserver.Text = newPrefix + server.Substring(oldPrefix.Length);
            }
        }

        private void checkBoxAI_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBoxAI.Checked)
            {
                if (textBoxLLMserver.Text.Length == 0 || textBoxLLMport.Text.Length == 0)
                {
                    MessageBox.Show("AI自動検索機能を利用するときは、先にLLMサーバーのBase URLとポートを設定してください");
                    checkBoxAI.Checked = false;
                }
            }
        }

        private async void buttonGetModels_Click(object sender, EventArgs e)
        {
            // 入力チェック
            if (string.IsNullOrWhiteSpace(textBoxLLMserver.Text) || string.IsNullOrWhiteSpace(textBoxLLMport.Text))
            {
                MessageBox.Show("LLMサーバーのアドレスとポートを設定してから実行してください");
                return;
            }

            // 設定保存（サーバー/ポート）
            if (!SaveSettings()) return;

            // URL 組み立て
            string baseUrl = CommonFunctions.BuildLlmBaseUrl(
                textBoxLLMserver.Text,
                Convert.ToInt32(textBoxLLMport.Text),
                checkBoxLLMHttps.Checked);

            // UI保護
            buttonGetModels.Enabled = false;
            Cursor prev = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;

            try
            {
                // モデル一覧取得
                List<ModelInfo> modelList = await CommonFunctions.GetLlmModelsAsync(baseUrl);

                await CommonFunctions.SetModelsToComboBox(comboBoxLLMModels, modelList, Properties.Settings.Default.LLMmodel);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"モデル一覧の取得に失敗しました。\n{ex.Message}", "LLM APIエラー");
            }
            finally
            {
                buttonGetModels.Enabled = true;
                Cursor.Current = prev;
            }
        }

        private void comboBoxLLMModels_SelectionChangeCommitted(object sender, EventArgs e)
        {
            var selected = comboBoxLLMModels.SelectedItem as ModelInfo;
            if (selected != null)
            {
                Properties.Settings.Default.LLMmodel = selected.Name;   // ValueMemberをDigestにして保存したいならここをDigestに
                Properties.Settings.Default.Save();
                
            }
        }

        private static decimal ClampNumericValue(NumericUpDown control, int value)
        {
            decimal decimalValue = value;
            if (decimalValue < control.Minimum)
            {
                return control.Minimum;
            }

            if (decimalValue > control.Maximum)
            {
                return control.Maximum;
            }

            return decimalValue;
        }
    }
}
