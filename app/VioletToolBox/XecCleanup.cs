using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace WpfApp1;

/// <summary>
/// XECTool 退出时的清理：结束本工具启动的 adb / fastboot / scrcpy 进程，并删除桌面上的
/// “Smart Tool Download” 目录（与旧版关闭窗口的清理行为保持一致）。
/// </summary>
internal static class XecCleanup
{
    public static async Task RunAsync()
    {
        foreach (string args in new[]
                 {
                     "/f /im adb.exe",
                     "/f /im fastboot.exe",
                     "/f /im scrcpy.exe",
                     "/f /im scrcpy-server.exe"
                 })
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using Process? process = Process.Start(startInfo);
                process?.WaitForExit(3000);
            }
            catch
            {
                // 清理失败不应阻止程序退出。
            }
        }

        try
        {
            string downloadPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "Smart Tool Download");
            if (Directory.Exists(downloadPath))
                Directory.Delete(downloadPath, true);
        }
        catch
        {
            // 忽略删除失败。
        }

        await Task.Delay(300).ConfigureAwait(false);
    }
}
