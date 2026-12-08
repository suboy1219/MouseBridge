using System.Diagnostics;

namespace MouseBridge.Platform.Mac;

internal static class MacPower
{
    private const string CaffeinatePath = "/usr/bin/caffeinate";

    public static bool IsDisplayAsleep()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            return MacNative.CGDisplayIsAsleep(MacNative.CGMainDisplayID()) != 0;
        }
        catch (Exception ex)
        {
            Log.Debug($"读取显示器休眠状态失败：{ex.Message}");
            return false;
        }
    }

    public static IDisposable? KeepSystemAwake() => Start("系统空闲休眠抑制", "-i");

    public static IDisposable? WakeDisplay() => Start("显示器唤醒", "-d", "-u");

    private static IDisposable? Start(string description, params string[] options)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        try
        {
            var startInfo = new ProcessStartInfo(CaffeinatePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var option in options)
            {
                startInfo.ArgumentList.Add(option);
            }

            startInfo.ArgumentList.Add("-w");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString());

            var process = Process.Start(startInfo);
            if (process is null)
            {
                Log.Warn($"{description}失败：无法启动 caffeinate");
                return null;
            }

            Log.Debug($"已启用{description}（caffeinate pid {process.Id}）");
            return new CaffeinateAssertion(process, description);
        }
        catch (Exception ex)
        {
            Log.Warn($"{description}失败：{ex.Message}");
            return null;
        }
    }

    private sealed class CaffeinateAssertion : IDisposable
    {
        private Process? _process;
        private readonly string _description;

        public CaffeinateAssertion(Process process, string description)
        {
            _process = process;
            _description = description;
        }

        public void Dispose()
        {
            var process = Interlocked.Exchange(ref _process, null);
            if (process is null)
            {
                return;
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception ex)
            {
                Log.Debug($"停止{_description}失败：{ex.Message}");
            }
            finally
            {
                process.Dispose();
            }
        }
    }
}
