using Microsoft.Win32;
namespace DeskIsle;

static class LoginStart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "DeskIsle";
    internal static string Command(string exe) => $"\"{exe}\" --startup";
    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return string.Equals(key?.GetValue(Name) as string, Command(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);
        }
    }
    public static void Set(bool enable)
    {
        var exe = Environment.ProcessPath!;
        if (!Path.GetFileName(exe).Equals("DeskIsle.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请从发布版 DeskIsle.exe 配置开机启动。");
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        if (enable) key.SetValue(Name, Command(exe), RegistryValueKind.String);
        else if (Enabled) key.DeleteValue(Name, false);
        if (Enabled != enable) throw new IOException("无法更新当前用户的开机启动项。");
    }
}
