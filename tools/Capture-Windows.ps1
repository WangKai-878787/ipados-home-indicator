# Capture-Windows.ps1
# 只读窗口快照 + 截屏：枚举当前所有顶层窗口（默认含子窗口），记录进程、类名、标题、
# 矩形、可见性、WS_EX_*、分层 / cloaked 状态，同时抓一张全屏 PNG。
# 用于排查“屏幕角落出现不明白框”：下次白框再出现时双击同目录的 Capture-Windows.cmd 即可。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File Capture-Windows.ps1
#   powershell -ExecutionPolicy Bypass -File Capture-Windows.ps1 -ProcessId 65660
#   powershell -ExecutionPolicy Bypass -File Capture-Windows.ps1 -All -Output C:\Temp\windows.txt
#
# 说明：只调用 EnumWindows/GetWindowRect 等查询接口，不修改任何窗口或进程。

param(
    [int]$ProcessId = 0,
    [switch]$All,
    [switch]$NoShot,
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;

public static class WinProbe
{
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const int DWMWA_CLOAKED = 14;

    public static string Style(IntPtr h, int index)
    {
        int v = GetWindowLong(h, index);
        return "0x" + ((uint)v).ToString("X8");
    }
    public static int Cloaked(IntPtr h)
    {
        int v;
        int hr = DwmGetWindowAttribute(h, DWMWA_CLOAKED, out v, sizeof(int));
        return hr == 0 ? v : -1;
    }
}
"@

$rows = New-Object System.Collections.Generic.List[string]
$rows.Add("=== Window snapshot " + (Get-Date -Format "yyyy-MM-dd HH:mm:ss") + " ===")
$rows.Add("PID filter: " + $(if ($ProcessId -gt 0) { $ProcessId } else { "(all)" }) + "  child windows: " + $All)
$rows.Add("")

function Add-Window([IntPtr]$h, [string]$kind)
{
    $sbT = New-Object System.Text.StringBuilder 512
    [void][WinProbe]::GetWindowText($h, $sbT, 512)
    $sbC = New-Object System.Text.StringBuilder 256
    [void][WinProbe]::GetClassName($h, $sbC, 256)
    $procId = 0
    [void][WinProbe]::GetWindowThreadProcessId($h, [ref]$procId)
    if ($script:ProcessId -gt 0 -and $procId -ne $script:ProcessId) { return }
    $r = New-Object WinProbe+RECT
    [void][WinProbe]::GetWindowRect($h, [ref]$r)
    $proc = try { (Get-Process -Id $procId -ErrorAction Stop).ProcessName } catch { "?" }
    $owner = [WinProbe]::GetWindow($h, 4)   # GW_OWNER
    $rows.Add(("{0} hwnd=0x{1:X} pid={2} proc={3} class={4} title={5}" -f
        $kind, $h.ToInt64(), $procId, $proc, $sbC.ToString(), $sbT.ToString()))
    $rows.Add(("    rect=({0},{1})-({2},{3}) size={4}x{5} visible={6} owner=0x{7:X} style={8} ex={9} cloaked={10}" -f
        $r.Left, $r.Top, $r.Right, $r.Bottom, ($r.Right - $r.Left), ($r.Bottom - $r.Top),
        [WinProbe]::IsWindowVisible($h), $owner.ToInt64(),
        [WinProbe]::Style($h, [WinProbe]::GWL_STYLE), [WinProbe]::Style($h, [WinProbe]::GWL_EXSTYLE),
        [WinProbe]::Cloaked($h)))
}

$cb = [WinProbe+EnumProc]{
    param($h, $lp)
    Add-Window $h "TOP"
    if ($script:All) {
        $cbChild = [WinProbe+EnumProc]{ param($c, $l) Add-Window $c "  CHILD"; return $true }
        [void][WinProbe]::EnumChildWindows($h, $cbChild, [IntPtr]::Zero)
    }
    return $true
}

[void][WinProbe]::EnumWindows($cb, [IntPtr]::Zero)

$text = $rows -join [Environment]::NewLine
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path ([Environment]::GetFolderPath("Desktop")) ("windows-{0:yyyyMMdd-HHmmss}.txt" -f (Get-Date))
}
[IO.File]::WriteAllText($Output, $text, (New-Object System.Text.UTF8Encoding($true)))
Write-Host $text
Write-Host ""
Write-Host ("Saved: " + $Output)

# 同目录再存一张全屏截图，方便对照“白框在屏幕上的样子”
if (-not $NoShot) {
    try {
        Add-Type -AssemblyName System.Drawing
        Add-Type -AssemblyName System.Windows.Forms
        $vs = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $png = [IO.Path]::ChangeExtension($Output, ".png")
        $bmp = New-Object System.Drawing.Bitmap $vs.Width, $vs.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($vs.Left, $vs.Top, 0, 0, $bmp.Size)
        $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose()
        $bmp.Dispose()
        Write-Host ("Screenshot: " + $png)
    }
    catch {
        Write-Host ("Screenshot failed: " + $_.Exception.Message)
    }
}
