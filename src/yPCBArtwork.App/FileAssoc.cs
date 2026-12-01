// yPCBArtwork - .ypcb 파일 연결 (현재 사용자만, 관리자 권한 필요 없음)
//  HKCU\Software\Classes\.ypcb → yPCBArtwork.Project → shell\open\command = "exe" "%1"
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace YPcb.App;

static class FileAssoc
{
    public const string Ext = ".ypcb";
    const string ProgId = "yPCBArtwork.Project";
    const string Classes = @"Software\Classes\";

    static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    /// <summary>지금 .ypcb 가 이 프로그램(이 exe 경로)으로 연결돼 있는지</summary>
    public static bool IsRegistered()
    {
        try
        {
            using var ext = Registry.CurrentUser.OpenSubKey(Classes + Ext);
            if (ext?.GetValue("") as string != ProgId) return false;
            using var cmd = Registry.CurrentUser.OpenSubKey(Classes + ProgId + @"\shell\open\command");
            var v = cmd?.GetValue("") as string ?? "";
            return v.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static void Register()
    {
        string exe = ExePath;
        using (var ext = Registry.CurrentUser.CreateSubKey(Classes + Ext))
        {
            ext.SetValue("", ProgId);
            ext.SetValue("Content Type", "application/x-ypcb");
            using var owp = ext.CreateSubKey("OpenWithProgids"); owp.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        using (var pk = Registry.CurrentUser.CreateSubKey(Classes + ProgId))
        {
            pk.SetValue("", "yPCBArtwork 프로젝트");
            using (var ic = pk.CreateSubKey("DefaultIcon")) ic.SetValue("", $"\"{exe}\",0");
            using (var cmd = pk.CreateSubKey(@"shell\open\command")) cmd.SetValue("", $"\"{exe}\" \"%1\"");
            using (var sh = pk.CreateSubKey(@"shell\open")) sh.SetValue("FriendlyAppName", "yPCBArtwork");
        }
        // '연결 프로그램' 목록에 보이게
        using (var app = Registry.CurrentUser.CreateSubKey(Classes + @"Applications\" + Path.GetFileName(exe)))
        {
            app.SetValue("FriendlyAppName", "yPCBArtwork");
            using var st = app.CreateSubKey("SupportedTypes"); st.SetValue(Ext, "");
            using var cmd = app.CreateSubKey(@"shell\open\command"); cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        Notify();
    }

    public static void Unregister()
    {
        try
        {
            using (var ext = Registry.CurrentUser.OpenSubKey(Classes + Ext, true))
            {
                if (ext != null)
                {
                    if (ext.GetValue("") as string == ProgId) ext.DeleteValue("", false);
                    using var owp = ext.OpenSubKey("OpenWithProgids", true); owp?.DeleteValue(ProgId, false);
                }
            }
            // 다른 값이 남지 않았으면 .ypcb 키도 지움
            using (var ext = Registry.CurrentUser.OpenSubKey(Classes + Ext))
                if (ext != null && ext.ValueCount <= 1 && ext.GetValue("") == null && (ext.GetSubKeyNames().Length == 0 || ext.GetSubKeyNames().All(n => n == "OpenWithProgids")))
                { ext.Close(); Registry.CurrentUser.DeleteSubKeyTree(Classes + Ext, false); }
            Registry.CurrentUser.DeleteSubKeyTree(Classes + ProgId, false);
            Registry.CurrentUser.DeleteSubKeyTree(Classes + @"Applications\" + Path.GetFileName(ExePath), false);
        }
        finally { Notify(); }
    }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
    static void Notify() { try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }   // SHCNE_ASSOCCHANGED
}
