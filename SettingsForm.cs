using System;
using System.Drawing;
using System.Windows.Forms;

namespace EBSBrowser
{
    public class SettingsForm : Form
    {
        private AppConfig config;
        private TextBox txtHomeUrl;
        private NumericUpDown numZoom;
        private NumericUpDown numKeepAlive;
        private TextBox txtTitle;

        private TextBox txtUsername;
        private TextBox txtPassword;
        private CheckBox chkAutoFill;
        private Button btnClearCred;
        private CheckBox chkKeepAliveAllTabs;
        private CheckBox chkAutoRescue;
        private TextBox txtKeepAliveDomains;

        public SettingsForm(AppConfig currentConfig)
        {
            this.config = currentConfig;
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            this.Text = "浏览器与工作台设置 - v" + MainForm.AppVersion;
            this.ClientSize = new Size(560, 570);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.AutoScaleMode = AutoScaleMode.Font;
            this.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point, 134);

            // --- 基础参数 ---
            Label lblTitle = new Label() { Text = "窗口标题:", Location = new Point(25, 23), AutoSize = true };
            txtTitle = new TextBox() { Location = new Point(130, 20), Size = new Size(395, 24), Text = config.AppTitle };

            Label lblUrl = new Label() { Text = "门户首页:", Location = new Point(25, 63), AutoSize = true };
            txtHomeUrl = new TextBox() { Location = new Point(130, 60), Size = new Size(395, 24), Text = config.HomeUrl };

            // 缩放设置独立成行，杜绝高分屏重叠
            Label lblZoom = new Label() { Text = "默认缩放:", Location = new Point(25, 103), AutoSize = true };
            numZoom = new NumericUpDown() { Location = new Point(130, 100), Size = new Size(80, 24), Minimum = 50, Maximum = 250, Value = config.DefaultZoom, Increment = 5 };
            Label lblPercent = new Label() { Text = "%", Location = new Point(215, 103), AutoSize = true };

            // 心跳保活时间独立成行，高分屏文字完整展示不遮挡
            Label lblKeepAlive = new Label() { Text = "保活心跳:", Location = new Point(25, 143), AutoSize = true };
            numKeepAlive = new NumericUpDown() { Location = new Point(130, 140), Size = new Size(80, 24), Minimum = 1, Maximum = 10, Value = Math.Max(1, Math.Min(10, config.KeepAliveMinutes)), Increment = 1 };
            Label lblMinutes = new Label() { Text = "分钟 (系统后台自动向分页发送保活心跳防掉线)", Location = new Point(215, 143), AutoSize = true };

            chkKeepAliveAllTabs = new CheckBox()
            {
                Text = "对所有打开的网页分页发送通用保活心跳（除 EBS/门户外也保活其他系统）",
                Location = new Point(130, 174),
                AutoSize = true,
                Checked = config.KeepAliveAllTabs
            };

            Label lblDomains = new Label() { Text = "指定保活域名:", Location = new Point(25, 207), AutoSize = true };
            txtKeepAliveDomains = new TextBox()
            {
                Location = new Point(130, 204),
                Size = new Size(395, 24),
                Text = config.KeepAliveDomains ?? ""
            };

            chkAutoRescue = new CheckBox()
            {
                Text = "会话失效后自动辅助恢复（静默 SSO 续期 / 自动确认原生【是】弹窗）",
                Location = new Point(130, 237),
                AutoSize = true,
                Checked = config.AutoRescue
            };

            // --- 账号密码安全凭据存储 ---
            GroupBox grpLogin = new GroupBox();
            grpLogin.Text = "门户登录凭据（Windows DPAPI 高强度安全加密保存在本机）";
            grpLogin.Location = new Point(20, 270);
            grpLogin.Size = new Size(515, 225);

            Label lblUser = new Label() { Text = "工号/账号:", Location = new Point(20, 33), AutoSize = true };
            txtUsername = new TextBox() { Location = new Point(110, 30), Size = new Size(380, 24), Text = config.SavedUsername };

            Label lblPwd = new Label() { Text = "登录密码:", Location = new Point(20, 73), AutoSize = true };
            txtPassword = new TextBox() { Location = new Point(110, 70), Size = new Size(380, 24), UseSystemPasswordChar = true };

            // Decrypt password if saved
            if (!string.IsNullOrEmpty(config.SavedPasswordCipher))
            {
                txtPassword.Text = CredentialManager.DecryptPassword(config.SavedPasswordCipher);
            }

            chkAutoFill = new CheckBox()
            {
                Text = "打开门户登录页面时，自动填写账号与密码",
                Location = new Point(110, 108),
                AutoSize = true,
                Checked = config.AutoFillLogin
            };

            btnClearCred = new Button()
            {
                Text = "清空已存密码",
                Location = new Point(110, 140),
                Size = new Size(115, 28)
            };
            btnClearCred.Click += delegate
            {
                txtUsername.Text = "";
                txtPassword.Text = "";
                MessageBox.Show("已清空输入框中的凭据，请点击“保存设置”使其生效。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            Label lblSecurityTip = new Label()
            {
                Text = "安全保障：密码仅限本机当前 Windows 登录账户解密，绝非明文存储。",
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(20, 185),
                Size = new Size(475, 24),
                AutoSize = false
            };

            grpLogin.Controls.Add(lblUser);
            grpLogin.Controls.Add(txtUsername);
            grpLogin.Controls.Add(lblPwd);
            grpLogin.Controls.Add(txtPassword);
            grpLogin.Controls.Add(chkAutoFill);
            grpLogin.Controls.Add(btnClearCred);
            grpLogin.Controls.Add(lblSecurityTip);

            // --- 底部按钮 ---
            Button btnSave = new Button() { Text = "保存设置", DialogResult = DialogResult.OK, Location = new Point(325, 515), Size = new Size(95, 32) };
            btnSave.Click += BtnSave_Click;

            Button btnCancel = new Button() { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(435, 515), Size = new Size(95, 32) };

            this.Controls.Add(lblTitle);
            this.Controls.Add(txtTitle);
            this.Controls.Add(lblUrl);
            this.Controls.Add(txtHomeUrl);
            this.Controls.Add(lblZoom);
            this.Controls.Add(numZoom);
            this.Controls.Add(lblPercent);
            this.Controls.Add(lblKeepAlive);
            this.Controls.Add(numKeepAlive);
            this.Controls.Add(lblMinutes);
            this.Controls.Add(chkKeepAliveAllTabs);
            this.Controls.Add(lblDomains);
            this.Controls.Add(txtKeepAliveDomains);
            this.Controls.Add(chkAutoRescue);
            this.Controls.Add(grpLogin);
            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);

            this.AcceptButton = btnSave;
            this.CancelButton = btnCancel;
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            if (!string.IsNullOrEmpty(txtHomeUrl.Text))
            {
                config.HomeUrl = txtHomeUrl.Text.Trim();
            }
            if (!string.IsNullOrEmpty(txtTitle.Text))
            {
                config.AppTitle = txtTitle.Text.Trim();
            }
            config.DefaultZoom = (int)numZoom.Value;
            config.KeepAliveMinutes = (int)numKeepAlive.Value;
            config.KeepAliveAllTabs = chkKeepAliveAllTabs.Checked;
            config.KeepAliveDomains = (txtKeepAliveDomains.Text ?? "").Trim();
            config.AutoRescue = chkAutoRescue.Checked;
            config.AutoFillLogin = chkAutoFill.Checked;

            // Save encrypted credentials
            config.SavedUsername = txtUsername.Text.Trim();
            string plainPwd = txtPassword.Text;
            if (!string.IsNullOrEmpty(plainPwd))
            {
                config.SavedPasswordCipher = CredentialManager.EncryptPassword(plainPwd);
            }
            else
            {
                config.SavedPasswordCipher = "";
            }

            ConfigManager.Save(config);
            this.Close();
        }
    }
}
