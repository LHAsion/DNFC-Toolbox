using System;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace Dnfclf
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!EnsureAdministrator())
                return;

            bool createdNew;
            using (Mutex instance = new Mutex(
                true, "Local\\DNFCLF.WumingToolbox.Compatible.RepeaterDps", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "团团DNFC工具箱 已经在运行。", "团团DNFC工具箱",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    MessageBox.Show(
                        "程序发生错误：" + e.Exception.Message,
                        "团团DNFC工具箱", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.Run(new MainForm());
            }
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (identity == null)
                        return false;
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool EnsureAdministrator()
        {
            if (IsAdministrator())
                return true;

            MessageBox.Show(
                "请以管理员方式启动。",
                "团团DNFC工具箱",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }
    }
}
