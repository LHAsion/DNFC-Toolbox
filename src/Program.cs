using System;
using System.Threading;
using System.Windows.Forms;

namespace Dnfclf
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex instance = new Mutex(
                true, "Local\\DNFCLF.WumingToolbox.Compatible.RepeaterDps", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "DNFCLF 已经在运行。", "DNFCLF",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    MessageBox.Show(
                        "程序发生错误：" + e.Exception.Message,
                        "DNFCLF", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.Run(new MainForm());
            }
        }
    }
}
