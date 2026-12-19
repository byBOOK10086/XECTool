using System.Windows.Forms;

namespace XECToolLauncher;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 保持整个主程序生命周期内的单实例。登录器隐藏后仍持有该互斥量，
        // 这样用户误双击两次不会出现两个主窗口；主程序退出后互斥量随进程释放。
        using var mutex = new Mutex(initiallyOwned: true, name: @"Local\XECTool.Launcher", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "XECTool 已在运行。\n请切换到已打开的主界面；关闭主界面后再次打开即可重新登录。",
                "XECTool",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new LoginForm());
    }
}
