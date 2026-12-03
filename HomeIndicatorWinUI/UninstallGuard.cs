using System;
using Microsoft.Win32;

namespace HomeIndicatorWinUI
{
    /// <summary>
    /// 卸载墓碑。MSI 在卸载开始前写 HKCU\Software\SurfaceXiaoBaiTiao.State\Uninstalled=1，
    /// 安装成功后再清掉；卸载清理只删 HKCU\Software\SurfaceXiaoBaiTiao，不动这个兄弟键。
    /// 主程序、--restart-after 代理、假死自愈线程在启动/重启前都要先看这个值：
    /// 卸载过程中被任何机制拉起的实例直接退出，不会把刚结束的进程和刚删掉的入口重新造回来。
    /// </summary>
    public static class UninstallGuard
    {
        private const string KeyPath = @"Software\SurfaceXiaoBaiTiao.State";
        private const string ValueName = "Uninstalled";

        public static bool IsUninstalling()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k == null) return false;
                    object v = k.GetValue(ValueName);
                    if (v is int) return (int)v != 0;
                    if (v is long) return (long)v != 0;
                    return false;
                }
            }
            catch { return false; }
        }
    }
}
