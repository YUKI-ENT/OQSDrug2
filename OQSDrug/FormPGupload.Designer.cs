namespace OQSDrug
{
    partial class FormPGupload
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(FormPGupload));
            this.buttonMigrate = new System.Windows.Forms.Button();
            this.textBoxStatus = new System.Windows.Forms.TextBox();
            this.labelServer = new System.Windows.Forms.Button();
            this.labelDB = new System.Windows.Forms.Button();
            this.label1 = new System.Windows.Forms.Label();
            this.textBoxMDB = new System.Windows.Forms.TextBox();
            this.buttonSelectMDB = new System.Windows.Forms.Button();
            this.groupBox1 = new System.Windows.Forms.GroupBox();
            this.label2 = new System.Windows.Forms.Label();
            this.buttonCreate = new System.Windows.Forms.Button();
            this.groupBox2 = new System.Windows.Forms.GroupBox();
            this.label3 = new System.Windows.Forms.Label();
            this.buttonClose = new System.Windows.Forms.Button();
            this.buttonDump = new System.Windows.Forms.Button();
            this.buttonImportSGML = new System.Windows.Forms.Button();
            this.groupBox3 = new System.Windows.Forms.GroupBox();
            this.buttonListContent = new System.Windows.Forms.Button();
            this.label4 = new System.Windows.Forms.Label();
            this.groupBox4 = new System.Windows.Forms.GroupBox();
            this.buttonPGDumpFolderSelect = new System.Windows.Forms.Button();
            this.textBoxPGDumpFolder = new System.Windows.Forms.TextBox();
            this.buttonBackupKeys = new System.Windows.Forms.Button();
            this.checkBoxIncludeMasters = new System.Windows.Forms.CheckBox();
            this.checkBoxScheduleDump = new System.Windows.Forms.CheckBox();
            this.label5 = new System.Windows.Forms.Label();
            this.connectionGroup = new System.Windows.Forms.GroupBox();
            this.tlsCheck = new System.Windows.Forms.CheckBox();
            this.tlsFile = new System.Windows.Forms.TextBox();
            this.tlsBrowse = new System.Windows.Forms.Button();
            this.hostLabel = new System.Windows.Forms.Label();
            this.hostBox = new System.Windows.Forms.TextBox();
            this.portLabel = new System.Windows.Forms.Label();
            this.portBox = new System.Windows.Forms.TextBox();
            this.userLabel = new System.Windows.Forms.Label();
            this.userBox = new System.Windows.Forms.TextBox();
            this.passLabel = new System.Windows.Forms.Label();
            this.passBox = new System.Windows.Forms.TextBox();
            this.saveConnection = new System.Windows.Forms.Button();
            this.restoreBackup = new System.Windows.Forms.Button();
            this.setupToggle = new System.Windows.Forms.Button();
            this.groupBox1.SuspendLayout();
            this.groupBox2.SuspendLayout();
            this.groupBox3.SuspendLayout();
            this.groupBox4.SuspendLayout();
            this.connectionGroup.SuspendLayout();
            this.SuspendLayout();
            // 
            // buttonMigrate
            // 
            this.buttonMigrate.Enabled = false;
            this.buttonMigrate.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonMigrate.Location = new System.Drawing.Point(6, 134);
            this.buttonMigrate.Name = "buttonMigrate";
            this.buttonMigrate.Size = new System.Drawing.Size(544, 38);
            this.buttonMigrate.TabIndex = 0;
            this.buttonMigrate.Text = "データ移行開始";
            this.buttonMigrate.TextImageRelation = System.Windows.Forms.TextImageRelation.TextBeforeImage;
            this.buttonMigrate.UseVisualStyleBackColor = true;
            this.buttonMigrate.Click += new System.EventHandler(this.buttonMigrate_Click);
            // 
            // textBoxStatus
            // 
            this.textBoxStatus.Location = new System.Drawing.Point(574, 144);
            this.textBoxStatus.Multiline = true;
            this.textBoxStatus.Name = "textBoxStatus";
            this.textBoxStatus.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.textBoxStatus.Size = new System.Drawing.Size(341, 557);
            this.textBoxStatus.TabIndex = 1;
            // 
            // labelServer
            // 
            this.labelServer.Enabled = false;
            this.labelServer.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.labelServer.Font = new System.Drawing.Font("Meiryo UI", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.labelServer.Location = new System.Drawing.Point(12, 160);
            this.labelServer.Name = "labelServer";
            this.labelServer.Size = new System.Drawing.Size(275, 30);
            this.labelServer.TabIndex = 4;
            this.labelServer.Text = "PostgreSQLサーバー確認中...";
            this.labelServer.UseVisualStyleBackColor = true;
            // 
            // labelDB
            // 
            this.labelDB.Enabled = false;
            this.labelDB.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.labelDB.Font = new System.Drawing.Font("Meiryo UI", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.labelDB.Location = new System.Drawing.Point(293, 160);
            this.labelDB.Name = "labelDB";
            this.labelDB.Size = new System.Drawing.Size(255, 30);
            this.labelDB.TabIndex = 5;
            this.labelDB.Text = "OQSDrug_dataデータベース確認中...";
            this.labelDB.UseVisualStyleBackColor = true;
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Font = new System.Drawing.Font("Meiryo UI", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.label1.Location = new System.Drawing.Point(35, 84);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(75, 17);
            this.label1.TabIndex = 6;
            this.label1.Text = "移行元mdb";
            // 
            // textBoxMDB
            // 
            this.textBoxMDB.Font = new System.Drawing.Font("Meiryo UI", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.textBoxMDB.Location = new System.Drawing.Point(38, 104);
            this.textBoxMDB.Name = "textBoxMDB";
            this.textBoxMDB.Size = new System.Drawing.Size(482, 24);
            this.textBoxMDB.TabIndex = 7;
            // 
            // buttonSelectMDB
            // 
            this.buttonSelectMDB.Font = new System.Drawing.Font("ＭＳ Ｐゴシック", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonSelectMDB.Location = new System.Drawing.Point(526, 104);
            this.buttonSelectMDB.Name = "buttonSelectMDB";
            this.buttonSelectMDB.Size = new System.Drawing.Size(24, 23);
            this.buttonSelectMDB.TabIndex = 8;
            this.buttonSelectMDB.Text = "...";
            this.buttonSelectMDB.UseVisualStyleBackColor = true;
            this.buttonSelectMDB.Click += new System.EventHandler(this.buttonSelectMDB_Click);
            // 
            // groupBox1
            // 
            this.groupBox1.Controls.Add(this.label2);
            this.groupBox1.Controls.Add(this.buttonCreate);
            this.groupBox1.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.groupBox1.Location = new System.Drawing.Point(12, 232);
            this.groupBox1.Name = "groupBox1";
            this.groupBox1.Size = new System.Drawing.Size(556, 90);
            this.groupBox1.TabIndex = 9;
            this.groupBox1.TabStop = false;
            this.groupBox1.Text = "新規作成";
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Font = new System.Drawing.Font("Meiryo UI", 9.75F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.label2.ForeColor = System.Drawing.Color.Red;
            this.label2.Location = new System.Drawing.Point(35, 20);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(479, 17);
            this.label2.TabIndex = 10;
            this.label2.Text = "新規にPostgreSQL上にデータベースを作成しますので、既存のデータが消去されます！";
            this.label2.TextAlign = System.Drawing.ContentAlignment.TopCenter;
            // 
            // buttonCreate
            // 
            this.buttonCreate.Enabled = false;
            this.buttonCreate.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonCreate.Location = new System.Drawing.Point(6, 40);
            this.buttonCreate.Name = "buttonCreate";
            this.buttonCreate.Size = new System.Drawing.Size(544, 38);
            this.buttonCreate.TabIndex = 9;
            this.buttonCreate.Text = "データベース/テーブル新規作成";
            this.buttonCreate.TextImageRelation = System.Windows.Forms.TextImageRelation.TextBeforeImage;
            this.buttonCreate.UseVisualStyleBackColor = true;
            this.buttonCreate.Click += new System.EventHandler(this.buttonCreate_Click);
            // 
            // groupBox2
            // 
            this.groupBox2.Controls.Add(this.label3);
            this.groupBox2.Controls.Add(this.textBoxMDB);
            this.groupBox2.Controls.Add(this.buttonMigrate);
            this.groupBox2.Controls.Add(this.buttonSelectMDB);
            this.groupBox2.Controls.Add(this.label1);
            this.groupBox2.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.groupBox2.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.groupBox2.Location = new System.Drawing.Point(12, 328);
            this.groupBox2.Name = "groupBox2";
            this.groupBox2.Size = new System.Drawing.Size(556, 182);
            this.groupBox2.TabIndex = 10;
            this.groupBox2.TabStop = false;
            this.groupBox2.Text = "mdbからデータ移行";
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Font = new System.Drawing.Font("Meiryo UI", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.label3.ForeColor = System.Drawing.Color.Red;
            this.label3.Location = new System.Drawing.Point(35, 24);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(462, 51);
            this.label3.TabIndex = 11;
            this.label3.Text = "既存のOQSDrug_data.mdbをPostgreSQLにアップロードします。\r\n既存のPostgreSQL上のデータが上書き消去されます！\r\n数時間かかる場" +
    "合もあり、その間は他のクライアントでOQSDrugを起動しないでください。";
            // 
            // buttonClose
            // 
            this.buttonClose.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonClose.Location = new System.Drawing.Point(775, 711);
            this.buttonClose.Name = "buttonClose";
            this.buttonClose.Size = new System.Drawing.Size(129, 41);
            this.buttonClose.TabIndex = 11;
            this.buttonClose.Text = "閉じる";
            this.buttonClose.UseVisualStyleBackColor = true;
            this.buttonClose.Click += new System.EventHandler(this.buttonClose_Click);
            // 
            // buttonDump
            // 
            this.buttonDump.Enabled = false;
            this.buttonDump.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonDump.Location = new System.Drawing.Point(6, 57);
            this.buttonDump.Name = "buttonDump";
            this.buttonDump.Size = new System.Drawing.Size(223, 38);
            this.buttonDump.TabIndex = 11;
            this.buttonDump.Text = "バックアップ";
            this.buttonDump.TextImageRelation = System.Windows.Forms.TextImageRelation.TextBeforeImage;
            this.buttonDump.UseVisualStyleBackColor = true;
            this.buttonDump.Click += new System.EventHandler(this.buttonDump_Click);
            // 
            // buttonImportSGML
            // 
            this.buttonImportSGML.Enabled = false;
            this.buttonImportSGML.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonImportSGML.Location = new System.Drawing.Point(281, 57);
            this.buttonImportSGML.Name = "buttonImportSGML";
            this.buttonImportSGML.Size = new System.Drawing.Size(269, 38);
            this.buttonImportSGML.TabIndex = 12;
            this.buttonImportSGML.Text = "バックアップの復元";
            this.buttonImportSGML.TextImageRelation = System.Windows.Forms.TextImageRelation.TextBeforeImage;
            this.buttonImportSGML.UseVisualStyleBackColor = true;
            this.buttonImportSGML.Click += new System.EventHandler(this.buttonImportSGML_Click);
            // 
            // groupBox3
            // 
            this.groupBox3.Controls.Add(this.buttonListContent);
            this.groupBox3.Controls.Add(this.label4);
            this.groupBox3.Controls.Add(this.buttonImportSGML);
            this.groupBox3.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.groupBox3.Location = new System.Drawing.Point(12, 516);
            this.groupBox3.Name = "groupBox3";
            this.groupBox3.Size = new System.Drawing.Size(556, 107);
            this.groupBox3.TabIndex = 13;
            this.groupBox3.TabStop = false;
            this.groupBox3.Text = "インポート";
            // 
            // buttonListContent
            // 
            this.buttonListContent.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonListContent.Location = new System.Drawing.Point(6, 57);
            this.buttonListContent.Name = "buttonListContent";
            this.buttonListContent.Size = new System.Drawing.Size(269, 38);
            this.buttonListContent.TabIndex = 14;
            this.buttonListContent.Text = "旧形式の内容表示";
            this.buttonListContent.TextImageRelation = System.Windows.Forms.TextImageRelation.TextBeforeImage;
            this.buttonListContent.UseVisualStyleBackColor = true;
            this.buttonListContent.Click += new System.EventHandler(this.buttonListContent_Click);
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Font = new System.Drawing.Font("Meiryo UI", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.label4.Location = new System.Drawing.Point(35, 24);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(396, 30);
            this.label4.TabIndex = 13;
            this.label4.Text = "暗号化バックアップは、指定した空のDBに復元します。\r\n旧形式の薬剤添付文書・バックアップのインポートは、接続中のDBを上書きします。";
            // 
            // groupBox4
            // 
            this.groupBox4.Controls.Add(this.buttonPGDumpFolderSelect);
            this.groupBox4.Controls.Add(this.textBoxPGDumpFolder);
            this.groupBox4.Controls.Add(this.buttonBackupKeys);
            this.groupBox4.Controls.Add(this.checkBoxIncludeMasters);
            this.groupBox4.Controls.Add(this.checkBoxScheduleDump);
            this.groupBox4.Controls.Add(this.label5);
            this.groupBox4.Controls.Add(this.buttonDump);
            this.groupBox4.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.groupBox4.Location = new System.Drawing.Point(12, 642);
            this.groupBox4.Name = "groupBox4";
            this.groupBox4.Size = new System.Drawing.Size(556, 146);
            this.groupBox4.TabIndex = 14;
            this.groupBox4.TabStop = false;
            this.groupBox4.Text = "バックアップ";
            // 
            // buttonPGDumpFolderSelect
            // 
            this.buttonPGDumpFolderSelect.Font = new System.Drawing.Font("ＭＳ Ｐゴシック", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.buttonPGDumpFolderSelect.Location = new System.Drawing.Point(526, 104);
            this.buttonPGDumpFolderSelect.Name = "buttonPGDumpFolderSelect";
            this.buttonPGDumpFolderSelect.Size = new System.Drawing.Size(24, 23);
            this.buttonPGDumpFolderSelect.TabIndex = 12;
            this.buttonPGDumpFolderSelect.Text = "...";
            this.buttonPGDumpFolderSelect.UseVisualStyleBackColor = true;
            this.buttonPGDumpFolderSelect.Click += new System.EventHandler(this.buttonPGDumpFolderSelect_Click);
            // 
            // textBoxPGDumpFolder
            // 
            this.textBoxPGDumpFolder.Font = new System.Drawing.Font("Meiryo UI", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.textBoxPGDumpFolder.Location = new System.Drawing.Point(125, 104);
            this.textBoxPGDumpFolder.Name = "textBoxPGDumpFolder";
            this.textBoxPGDumpFolder.Size = new System.Drawing.Size(395, 23);
            this.textBoxPGDumpFolder.TabIndex = 15;
            // 
            // buttonBackupKeys
            // 
            this.buttonBackupKeys.Location = new System.Drawing.Point(436, 57);
            this.buttonBackupKeys.Name = "buttonBackupKeys";
            this.buttonBackupKeys.Size = new System.Drawing.Size(114, 38);
            this.buttonBackupKeys.TabIndex = 16;
            this.buttonBackupKeys.Text = "鍵の管理";
            this.buttonBackupKeys.Click += new System.EventHandler(this.buttonBackupKeys_Click);
            // 
            // checkBoxIncludeMasters
            // 
            this.checkBoxIncludeMasters.AutoSize = true;
            this.checkBoxIncludeMasters.Location = new System.Drawing.Point(239, 64);
            this.checkBoxIncludeMasters.Name = "checkBoxIncludeMasters";
            this.checkBoxIncludeMasters.Size = new System.Drawing.Size(161, 24);
            this.checkBoxIncludeMasters.TabIndex = 17;
            this.checkBoxIncludeMasters.Text = "薬剤マスターを含める";
            this.checkBoxIncludeMasters.CheckedChanged += new System.EventHandler(this.checkBoxIncludeMasters_CheckedChanged);
            // 
            // checkBoxScheduleDump
            // 
            this.checkBoxScheduleDump.AutoSize = true;
            this.checkBoxScheduleDump.Location = new System.Drawing.Point(6, 101);
            this.checkBoxScheduleDump.Name = "checkBoxScheduleDump";
            this.checkBoxScheduleDump.Size = new System.Drawing.Size(113, 24);
            this.checkBoxScheduleDump.TabIndex = 14;
            this.checkBoxScheduleDump.Text = "自動 保存先";
            this.checkBoxScheduleDump.UseVisualStyleBackColor = true;
            this.checkBoxScheduleDump.CheckedChanged += new System.EventHandler(this.checkBoxScheduleDump_CheckedChanged);
            // 
            // label5
            // 
            this.label5.AutoSize = true;
            this.label5.Font = new System.Drawing.Font("Meiryo UI", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.label5.Location = new System.Drawing.Point(35, 24);
            this.label5.Name = "label5";
            this.label5.Size = new System.Drawing.Size(471, 30);
            this.label5.TabIndex = 13;
            this.label5.Text = "薬歴・健診歴・職員・監査ログなどを暗号化して保存します。\r\n自動バックアップは、取り込みを行っているPCでのみ有効で、3時間毎に実行し、7日間保存します。";
            // 
            // connectionGroup
            // 
            this.connectionGroup.Controls.Add(this.tlsCheck);
            this.connectionGroup.Controls.Add(this.tlsFile);
            this.connectionGroup.Controls.Add(this.tlsBrowse);
            this.connectionGroup.Controls.Add(this.hostLabel);
            this.connectionGroup.Controls.Add(this.hostBox);
            this.connectionGroup.Controls.Add(this.portLabel);
            this.connectionGroup.Controls.Add(this.portBox);
            this.connectionGroup.Controls.Add(this.userLabel);
            this.connectionGroup.Controls.Add(this.userBox);
            this.connectionGroup.Controls.Add(this.passLabel);
            this.connectionGroup.Controls.Add(this.passBox);
            this.connectionGroup.Controls.Add(this.saveConnection);
            this.connectionGroup.Controls.Add(this.restoreBackup);
            this.connectionGroup.Location = new System.Drawing.Point(12, 8);
            this.connectionGroup.Name = "connectionGroup";
            this.connectionGroup.Size = new System.Drawing.Size(894, 120);
            this.connectionGroup.TabIndex = 0;
            this.connectionGroup.TabStop = false;
            this.connectionGroup.Text = "PostgreSQL接続設定";
            // 
            // tlsCheck
            // 
            this.tlsCheck.Location = new System.Drawing.Point(10, 78);
            this.tlsCheck.Name = "tlsCheck";
            this.tlsCheck.Size = new System.Drawing.Size(190, 28);
            this.tlsCheck.TabIndex = 0;
            this.tlsCheck.Text = "TLSでサーバー証明書を検証";
            // 
            // tlsFile
            // 
            this.tlsFile.Location = new System.Drawing.Point(210, 78);
            this.tlsFile.Name = "tlsFile";
            this.tlsFile.ReadOnly = true;
            this.tlsFile.Size = new System.Drawing.Size(440, 19);
            this.tlsFile.TabIndex = 1;
            // 
            // tlsBrowse
            // 
            this.tlsBrowse.Location = new System.Drawing.Point(665, 78);
            this.tlsBrowse.Name = "tlsBrowse";
            this.tlsBrowse.Size = new System.Drawing.Size(160, 28);
            this.tlsBrowse.TabIndex = 2;
            this.tlsBrowse.Text = "CA証明書を選択…";
            // 
            // hostLabel
            // 
            this.hostLabel.Location = new System.Drawing.Point(10, 22);
            this.hostLabel.Name = "hostLabel";
            this.hostLabel.Size = new System.Drawing.Size(60, 20);
            this.hostLabel.TabIndex = 3;
            this.hostLabel.Text = "サーバー";
            // 
            // hostBox
            // 
            this.hostBox.Location = new System.Drawing.Point(10, 44);
            this.hostBox.Name = "hostBox";
            this.hostBox.Size = new System.Drawing.Size(157, 19);
            this.hostBox.TabIndex = 4;
            // 
            // portLabel
            // 
            this.portLabel.Location = new System.Drawing.Point(178, 22);
            this.portLabel.Name = "portLabel";
            this.portLabel.Size = new System.Drawing.Size(50, 20);
            this.portLabel.TabIndex = 5;
            this.portLabel.Text = "Port";
            // 
            // portBox
            // 
            this.portBox.Location = new System.Drawing.Point(178, 44);
            this.portBox.Name = "portBox";
            this.portBox.Size = new System.Drawing.Size(55, 19);
            this.portBox.TabIndex = 6;
            // 
            // userLabel
            // 
            this.userLabel.Location = new System.Drawing.Point(245, 22);
            this.userLabel.Name = "userLabel";
            this.userLabel.Size = new System.Drawing.Size(85, 20);
            this.userLabel.TabIndex = 7;
            this.userLabel.Text = "ユーザー名";
            // 
            // userBox
            // 
            this.userBox.Location = new System.Drawing.Point(245, 44);
            this.userBox.Name = "userBox";
            this.userBox.Size = new System.Drawing.Size(130, 19);
            this.userBox.TabIndex = 8;
            // 
            // passLabel
            // 
            this.passLabel.Location = new System.Drawing.Point(387, 22);
            this.passLabel.Name = "passLabel";
            this.passLabel.Size = new System.Drawing.Size(80, 20);
            this.passLabel.TabIndex = 9;
            this.passLabel.Text = "パスワード";
            // 
            // passBox
            // 
            this.passBox.Location = new System.Drawing.Point(387, 44);
            this.passBox.Name = "passBox";
            this.passBox.Size = new System.Drawing.Size(140, 19);
            this.passBox.TabIndex = 10;
            this.passBox.UseSystemPasswordChar = true;
            // 
            // saveConnection
            // 
            this.saveConnection.Location = new System.Drawing.Point(542, 36);
            this.saveConnection.Name = "saveConnection";
            this.saveConnection.Size = new System.Drawing.Size(140, 32);
            this.saveConnection.TabIndex = 11;
            this.saveConnection.Text = "接続確認して保存";
            // 
            // restoreBackup
            // 
            this.restoreBackup.Enabled = false;
            this.restoreBackup.Location = new System.Drawing.Point(692, 36);
            this.restoreBackup.Name = "restoreBackup";
            this.restoreBackup.Size = new System.Drawing.Size(185, 32);
            this.restoreBackup.TabIndex = 12;
            this.restoreBackup.Text = "バックアップから復元";
            // 
            // setupToggle
            // 
            this.setupToggle.Font = new System.Drawing.Font("Meiryo UI", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(128)));
            this.setupToggle.Location = new System.Drawing.Point(12, 196);
            this.setupToggle.Name = "setupToggle";
            this.setupToggle.Size = new System.Drawing.Size(556, 30);
            this.setupToggle.TabIndex = 1;
            this.setupToggle.Text = "▶ 初期設定（新規作成・MDBからデータ移行）";
            this.setupToggle.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // FormPGupload
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.AutoScroll = true;
            this.ClientSize = new System.Drawing.Size(928, 764);
            this.Controls.Add(this.connectionGroup);
            this.Controls.Add(this.setupToggle);
            this.Controls.Add(this.groupBox4);
            this.Controls.Add(this.groupBox3);
            this.Controls.Add(this.buttonClose);
            this.Controls.Add(this.groupBox2);
            this.Controls.Add(this.groupBox1);
            this.Controls.Add(this.textBoxStatus);
            this.Controls.Add(this.labelDB);
            this.Controls.Add(this.labelServer);
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.Name = "FormPGupload";
            this.Text = "PostgreSQL設定";
            this.Load += new System.EventHandler(this.FormPGupload_Load);
            this.groupBox1.ResumeLayout(false);
            this.groupBox1.PerformLayout();
            this.groupBox2.ResumeLayout(false);
            this.groupBox2.PerformLayout();
            this.groupBox3.ResumeLayout(false);
            this.groupBox3.PerformLayout();
            this.groupBox4.ResumeLayout(false);
            this.groupBox4.PerformLayout();
            this.connectionGroup.ResumeLayout(false);
            this.connectionGroup.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Button buttonMigrate;
        private System.Windows.Forms.TextBox textBoxStatus;
        private System.Windows.Forms.Button labelServer;
        private System.Windows.Forms.Button labelDB;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.TextBox textBoxMDB;
        private System.Windows.Forms.Button buttonSelectMDB;
        private System.Windows.Forms.GroupBox groupBox1;
        private System.Windows.Forms.GroupBox groupBox2;
        private System.Windows.Forms.Button buttonCreate;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.Button buttonClose;
        private System.Windows.Forms.Button buttonDump;
        private System.Windows.Forms.Button buttonImportSGML;
        private System.Windows.Forms.GroupBox groupBox3;
        private System.Windows.Forms.Label label4;
        private System.Windows.Forms.GroupBox groupBox4;
        private System.Windows.Forms.Label label5;
        private System.Windows.Forms.Button buttonPGDumpFolderSelect;
        private System.Windows.Forms.TextBox textBoxPGDumpFolder;
        private System.Windows.Forms.Button buttonBackupKeys;
        private System.Windows.Forms.CheckBox checkBoxIncludeMasters;
        private System.Windows.Forms.CheckBox checkBoxScheduleDump;
        private System.Windows.Forms.Button buttonListContent;
        private System.Windows.Forms.GroupBox connectionGroup;
        private System.Windows.Forms.Label hostLabel;
        private System.Windows.Forms.TextBox hostBox;
        private System.Windows.Forms.Label portLabel;
        private System.Windows.Forms.TextBox portBox;
        private System.Windows.Forms.Label userLabel;
        private System.Windows.Forms.TextBox userBox;
        private System.Windows.Forms.Label passLabel;
        private System.Windows.Forms.TextBox passBox;
        private System.Windows.Forms.Button saveConnection;
        private System.Windows.Forms.Button restoreBackup;
        private System.Windows.Forms.CheckBox tlsCheck;
        private System.Windows.Forms.TextBox tlsFile;
        private System.Windows.Forms.Button tlsBrowse;
        private System.Windows.Forms.Button setupToggle;
    }
}