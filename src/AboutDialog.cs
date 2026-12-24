using System;
using System.Drawing;
using System.Windows.Forms;

namespace Dnfclf
{
    internal sealed class AboutDialog : Form
    {
        public AboutDialog(string version)
        {
            Text = "关于与免责声明";
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(244, 247, 251);
            ClientSize = new Size(560, 300);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            KeyPreview = true;

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 68;
            header.BackColor = Color.FromArgb(20, 29, 47);
            header.Padding = new Padding(22, 0, 22, 0);

            Label title = new Label();
            title.Text = "团团DNFC工具箱";
            title.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
            title.ForeColor = Color.White;
            title.AutoSize = true;
            title.Location = new Point(22, 13);
            header.Controls.Add(title);

            Label meta = new Label();
            meta.Text = "版本 " + (version ?? "1.0.1") + "  ·  开源协议：MIT License";
            meta.Font = new Font("Microsoft YaHei UI", 9f);
            meta.ForeColor = Color.FromArgb(157, 173, 201);
            meta.AutoSize = true;
            meta.Location = new Point(24, 42);
            header.Controls.Add(meta);
            Controls.Add(header);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = 56;
            footer.BackColor = Color.FromArgb(244, 247, 251);
            footer.Padding = new Padding(20, 10, 20, 12);

            Button closeButton = new Button();
            closeButton.Text = "关闭";
            closeButton.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            closeButton.ForeColor = Color.White;
            closeButton.BackColor = Color.FromArgb(25, 154, 177);
            closeButton.FlatStyle = FlatStyle.Flat;
            closeButton.FlatAppearance.BorderSize = 0;
            closeButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(35, 174, 197);
            closeButton.Size = new Size(104, 34);
            closeButton.Dock = DockStyle.Right;
            closeButton.Cursor = Cursors.Hand;
            closeButton.UseVisualStyleBackColor = false;
            closeButton.Click += delegate { Close(); };
            footer.Controls.Add(closeButton);
            Controls.Add(footer);

            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.Padding = new Padding(18, 16, 18, 6);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Color.White;
            card.Padding = new Padding(16, 14, 16, 14);

            Label sectionTitle = new Label();
            sectionTitle.Text = "免责声明 / Disclaimer";
            sectionTitle.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            sectionTitle.ForeColor = Color.FromArgb(28, 38, 58);
            sectionTitle.Dock = DockStyle.Top;
            sectionTitle.Height = 28;
            card.Controls.Add(sectionTitle);

            TextBox content = new TextBox();
            content.Dock = DockStyle.Fill;
            content.Multiline = true;
            content.ReadOnly = true;
            content.BorderStyle = BorderStyle.None;
            content.BackColor = Color.White;
            content.ForeColor = Color.FromArgb(52, 64, 84);
            content.Font = new Font("Microsoft YaHei UI", 9.2f);
            content.ScrollBars = ScrollBars.Vertical;
            content.TabStop = false;
            content.Text =
                "1. 软件性质\r\n" +
                "   本工具（团团DNFC工具箱）为个人开源项目，仅供技术学习与个人辅助统计交流使用，免费提供，禁止用于任何商业或盈利用途。\r\n\r\n" +
                "2. 风险自担\r\n" +
                "   任何第三方辅助工具均可能因游戏版本更新、反作弊策略或用户协议调整而产生兼容性问题或账号风险。是否使用本工具完全由用户自行决定，因使用或无法使用本工具导致的任何直接或间接后果（包括但不限于游戏异常、数据丢失、账号处罚或封禁等），开发者均不承担责任。";
            card.Controls.Add(content);
            card.Controls.SetChildIndex(content, 0);

            body.Controls.Add(card);
            Controls.Add(body);
            Controls.SetChildIndex(body, 0);

            AcceptButton = closeButton;
            CancelButton = closeButton;
        }
    }
}
