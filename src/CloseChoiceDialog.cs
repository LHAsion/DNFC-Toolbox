using System;
using System.Drawing;
using System.Windows.Forms;

namespace Dnfclf
{
    internal enum CloseChoice
    {
        Cancel,
        Exit,
        MinimizeToTray
    }

    internal sealed class CloseChoiceDialog : Form
    {
        private readonly Button exitButton;
        private readonly Button trayButton;

        public CloseChoice Choice { get; private set; }

        public CloseChoiceDialog()
        {
            Text = "团团DNFC工具箱";
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Color.FromArgb(244, 247, 251);
            ClientSize = new Size(430, 168);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;

            Label title = new Label();
            title.Text = "关闭 团团DNFC工具箱";
            title.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(28, 38, 58);
            title.AutoSize = true;
            title.Location = new Point(22, 18);
            Controls.Add(title);

            Label hint = new Label();
            hint.Text = "请选择要执行的操作：";
            hint.ForeColor = Color.FromArgb(101, 115, 140);
            hint.AutoSize = true;
            hint.Location = new Point(23, 53);
            Controls.Add(hint);

            exitButton = CreateChoiceButton(
                "1. 退出软件",
                new Point(22, 94),
                Color.FromArgb(190, 57, 71));
            exitButton.Click += OnExitClicked;
            Controls.Add(exitButton);

            trayButton = CreateChoiceButton(
                "2. 最小化到小图标",
                new Point(218, 94),
                Color.FromArgb(25, 154, 177));
            trayButton.Click += OnTrayClicked;
            Controls.Add(trayButton);

            AcceptButton = trayButton;
            Choice = CloseChoice.Cancel;
        }

        private static Button CreateChoiceButton(
            string text,
            Point location,
            Color accent)
        {
            Button button = new Button();
            button.Text = text;
            button.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            button.ForeColor = Color.White;
            button.BackColor = accent;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor =
                ControlPaint.Light(accent, 0.12f);
            button.Location = location;
            button.Size = new Size(188, 42);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private void OnExitClicked(object sender, EventArgs e)
        {
            Choice = CloseChoice.Exit;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void OnTrayClicked(object sender, EventArgs e)
        {
            Choice = CloseChoice.MinimizeToTray;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                Choice = CloseChoice.Cancel;
                DialogResult = DialogResult.Cancel;
                Close();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (DialogResult == DialogResult.None)
                Choice = CloseChoice.Cancel;
            base.OnFormClosing(e);
        }
    }
}
