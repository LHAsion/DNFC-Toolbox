using System;
using System.Drawing;
using System.Windows.Forms;

namespace Dnfclf
{
    public sealed class KeyCaptureForm : Form
    {
        private readonly Label hintLabel;

        public KeySpec SelectedKey { get; private set; }

        public KeyCaptureForm()
        {
            Text = "添加连发键位";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(420, 146);
            BackColor = Color.FromArgb(246, 248, 252);
            Font = new Font("Microsoft YaHei UI", 9f);
            KeyPreview = true;
            TopMost = true;

            Label title = new Label();
            title.Text = "请按下一个要绑定的按键";
            title.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(28, 39, 61);
            title.AutoSize = true;
            title.Location = new Point(28, 25);
            Controls.Add(title);

            hintLabel = new Label();
            hintLabel.Text = "支持字母、数字、方向键、编辑键和 F1–F12；按 Esc 取消。";
            hintLabel.ForeColor = Color.FromArgb(94, 108, 134);
            hintLabel.AutoSize = true;
            hintLabel.Location = new Point(30, 69);
            Controls.Add(hintLabel);

            Label waiting = new Label();
            waiting.Text = "等待按键…";
            waiting.ForeColor = Color.FromArgb(22, 132, 153);
            waiting.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            waiting.AutoSize = true;
            waiting.Location = new Point(30, 105);
            Controls.Add(waiting);
            Shown += delegate { Activate(); Focus(); };
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            KeySpec spec = KeyCatalog.FromWinFormsKey(e.KeyCode);
            if (spec == null)
                return;
            SelectedKey = spec;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
