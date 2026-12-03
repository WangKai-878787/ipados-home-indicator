# 构建 Surface(TM) 小白条 Beta 23 的 MSI（per-machine 安装，装到 Program Files，需要 UAC）
# 依赖：dotnet 9 SDK、WiX 5 CLI（dotnet tool install wix --version 5.0.2 --tool-path installer\tools）
# 可重复执行：组件 GUID 由相对路径哈希生成，UpgradeCode 固定，产物路径固定。
# 注意：安装目录、开始菜单、ARP、计划任务都指向/落在受保护位置，安装和卸载需要管理员权限；
#       日常运行仍以普通用户身份进行，配置写在 %LOCALAPPDATA%\SurfaceHomeIndicator，日志统一写在 %ProgramData%\SurfaceXiaoBaiTiao\logs。
param(
    [string]$Version    = "0.0.23",
    [string]$BetaLabel  = "Beta 23",
    [string]$ProductName = "Surface(TM) 小白条 Beta 23",
    [string]$Manufacturer = "Banqiao Holdings",
    [string]$SourceDir  = "",
    [string]$OutFile    = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path          # installer\
$root = Split-Path -Parent $root                                  # repo root
$dist = Join-Path $root "dist"
if (-not $SourceDir) { $SourceDir = Join-Path $dist "HomeIndicatorWinUI" }
if (-not $OutFile)   { $OutFile = Join-Path $dist ("SurfaceXiaoBaiTiao-{0}-beta23-x64.msi" -f $Version) }

# 应用图标源文件：exe 的图标由 csproj 的 <ApplicationIcon> 编译进 PE，
# MSI 这里用它给 ARP（应用和功能）和开始菜单快捷方式提供同一张图，三者保持一致。
$iconFile = Join-Path $root "assets\icon\app-icon.ico"
if (-not (Test-Path $iconFile)) { throw "找不到图标文件 $iconFile" }

# installer\obj 放生成的 wxs。
# 提权助手的任务 XML 不再当文件随包安装：之前组件没被 Feature 收录，装完根本没有 XML，
# schtasks /Create /XML 必败（“登录任务缺失”就是这么来的）。
# 现在 XML 作为内嵌资源编进 exe，安装期 CA 直接调 exe --register-helper-task 现场生成，
# Command 永远指向真实安装路径，自定义安装目录也不会错。
$objDir = Join-Path $root "installer\obj"
New-Item -ItemType Directory -Force -Path $objDir | Out-Null

if (-not (Test-Path (Join-Path $SourceDir "HomeIndicatorWinUI.exe"))) {
    throw "找不到发布目录 $SourceDir，先运行 build.ps1"
}

# 固定用随仓库安装的 WiX 5（v7 需要接受 OSMF EULA，且许可会随时间变化，不适合做可重复构建）
$wixExe = Join-Path $root "installer\tools\wix.exe"
if (-not (Test-Path $wixExe)) {
    $candidate = Join-Path $env:USERPROFILE ".dotnet\tools\wix.exe"
    if (Test-Path $candidate) { $wixExe = $candidate } else { throw "未安装 WiX：dotnet tool install wix --version 5.0.2 --tool-path installer\tools" }
}

$upgradeCode  = "{B5C1B9E2-7B8F-4D3E-9C1A-2F4A6E8D0C31}"
$signature    = "SurfaceXiaoBaiTiao|"
$buildDate    = Get-Date -Format "yyyy-MM-dd"
$buildStamp   = Get-Date -Format "yyyy-MM-dd HH:mm"

function Get-StableGuid([string]$key) {
    $md5 = [System.Security.Cryptography.MD5]::Create()
    try { $bytes = $md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($signature + $key)) }
    finally { $md5.Dispose() }
    return ("{0}-{1}-{2}-{3}-{4}" -f
        ([BitConverter]::ToString($bytes[0..3]) -replace '-', ''),
        ([BitConverter]::ToString($bytes[4..5]) -replace '-', ''),
        ([BitConverter]::ToString($bytes[6..7]) -replace '-', ''),
        ([BitConverter]::ToString($bytes[8..9]) -replace '-', ''),
        ([BitConverter]::ToString($bytes[10..15]) -replace '-', '')).ToUpper()
}
function Get-StableId([string]$prefix, [string]$key) {
    $md5 = [System.Security.Cryptography.MD5]::Create()
    try { $bytes = $md5.ComputeHash([Text.Encoding]::UTF8.GetBytes($signature + $key)) }
    finally { $md5.Dispose() }
    return $prefix + (($bytes[0..5] | ForEach-Object { $_.ToString("x2") }) -join '')
}
function Xml([string]$s) { return [System.Security.SecurityElement]::Escape($s) }

# 需要打包的文件：整份 self-contained 发布目录，排除用户配置、出厂配置与运行日志
# （配置现在落在 %LOCALAPPDATA%\SurfaceHomeIndicator，装到 Program Files 会被当成旧配置误迁移）
$files = Get-ChildItem -LiteralPath $SourceDir -Recurse -File | Where-Object {
    $_.Name -ne "config.ini" -and $_.Name -ne "config.default.ini" -and $_.FullName -notmatch '\\logs\\'
} | Sort-Object FullName

# 目录树（相对路径 -> 绝对路径）
$dirs = @{}
foreach ($f in $files) {
    $rel = $f.FullName.Substring($SourceDir.Length).TrimStart('\')
    $dir = [System.IO.Path]::GetDirectoryName($rel)
    while ($dir) {
        $dirs[$dir] = $true
        $dir = [System.IO.Path]::GetDirectoryName($dir)
    }
}
$dirs = $dirs.Keys | Sort-Object

$sb = New-Object System.Text.StringBuilder
function Add([string]$s) { [void]$sb.AppendLine($s) }

Add '<?xml version="1.0" encoding="utf-8"?>'
Add '<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">'
# ProductCode 必须每次构建唯一：之前按“版本+构建分钟”哈希，同版本同分钟两次构建
# 会得到同一个 ProductCode，Windows Installer 认为“同产品同版本已安装”，
# 直接跳过文件复制，双击新版没有效果。改成每次构建随机 GUID；
# UpgradeCode 保持固定，配合 MajorUpgrade 让新包成为一次真正的升级（卸旧装新）。
$productCode = "{" + [guid]::NewGuid().ToString().ToUpper() + "}"
Add ("  <Package Name=""{0}"" Manufacturer=""{1}"" Version=""{2}"" UpgradeCode=""{3}"" ProductCode=""{4}"" Scope=""perMachine"" Language=""2052"" Codepage=""936"" Compressed=""yes"">" -f (Xml $ProductName), (Xml $Manufacturer), $Version, $upgradeCode, $productCode)
Add ("    <SummaryInformation Manufacturer=""{0}"" Description=""{1} {2} (build {3})"" Codepage=""936"" />" -f (Xml $Manufacturer), (Xml $ProductName), $Version, $buildStamp)
Add ("    <Property Id=""ARPCOMMENTS"" Value=""{0} {1} · 构建 {2} · 本机安装（Program Files） · 卸载会结束进程并删除程序文件、开始菜单、自启项和本机配置"" />" -f (Xml $ProductName), $Version, $buildDate)
Add '    <Property Id="ARPNOMODIFY" Value="1" />'
Add '    <Property Id="ARPNOREPAIR" Value="1" />'
# ARP（设置 → 应用 → 已安装的应用）里的图标，与 exe / 快捷方式同一个 ico。
Add ('    <Icon Id="AppIcon.ico" SourceFile="{0}" />' -f (Xml $iconFile))
Add '    <Property Id="ARPPRODUCTICON" Value="AppIcon.ico" />'
# per-machine：Scope="perMachine" 会由 WiX 自动写入 ALLUSERS=1，ARP 落在 HKLM，安装包会触发 UAC。
# 安装前探测旧的自启通道仅用于日志/排查，安装流程本身已改为写机器级 HKLM\Run。
Add '    <Property Id="LEGACY_RUN_COMMAND">'
Add '      <RegistrySearch Id="RS_LegacyRun" Root="HKCU" Key="Software\Microsoft\Windows\CurrentVersion\Run" Name="SurfaceXiaoBaiTiao" Type="raw" />'
Add '    </Property>'
Add '    <MajorUpgrade AllowSameVersionUpgrades="yes" Schedule="afterInstallValidate" DowngradeErrorMessage="已安装更高版本的 Surface(TM) 小白条，请先卸载。" />'
Add '    <MediaTemplate EmbedCab="yes" />'

# 安装目录：%ProgramFiles%\SurfaceHomeIndicator（受保护位置，安装/卸载需要 UAC）
Add '    <StandardDirectory Id="ProgramFiles64Folder">'
Add '      <Directory Id="INSTALLFOLDER" Name="SurfaceHomeIndicator">'
# 真正嵌套：按“父 -> 子”建树递归输出开/闭标签。
# 之前每个目录都输出自闭合 <Directory ... />，$indent 只是缩进好看，
# 实际全部平铺到 INSTALLFOLDER 下：assets\icon\app-icon-1024.png 装完落到
# ...\icon\app-icon-1024.png，还和 Microsoft.UI.Xaml\Assets 撞名。
# 目录 Id 仍按完整相对路径哈希（Get-StableId 'D_' $d），
# 与组件的 Directory="D_<relDir>" 引用保持一一对应。
$children = @{}
foreach ($d in $dirs) {
    $parent = [System.IO.Path]::GetDirectoryName($d)
    if (-not $children.ContainsKey($parent)) {
        $children[$parent] = New-Object System.Collections.Generic.List[string]
    }
    $children[$parent].Add($d)
}
foreach ($k in @($children.Keys)) { $children[$k].Sort([System.StringComparer]::OrdinalIgnoreCase) }

function Emit-Dir([string]$rel, [int]$depth) {
    $indent = ' ' * (8 + ($depth - 1) * 2)
    $id = Get-StableId 'D_' $rel
    $name = Xml ([System.IO.Path]::GetFileName($rel))
    Add ("{0}<Directory Id=""{1}"" Name=""{2}"">" -f $indent, $id, $name)
    if ($children.ContainsKey($rel)) {
        foreach ($child in $children[$rel]) { Emit-Dir $child ($depth + 1) }
    }
    Add ("{0}</Directory>" -f $indent)
}
foreach ($top in $children[[string]::Empty]) { Emit-Dir $top 1 }
Add '      </Directory>'
Add '    </StandardDirectory>'

# 开始菜单目录
# WiX 5 的 StandardDirectory 不接受 CommonProgramsFolder（构建会报 WIX0021）。
# per-machine 包会写 ALLUSERS=1，此时 MSI 的 ProgramMenuFolder 解析到“所有用户”的
# 公共开始菜单（C:\ProgramData\Microsoft\Windows\Start Menu\Programs），
# 因此所有用户都能在开始菜单里看到并索引到，不再只落在执行安装的那个用户目录里。
Add '    <StandardDirectory Id="ProgramMenuFolder">'
Add ("      <Directory Id=""AppMenuDir"" Name=""{0}"" />" -f (Xml "Surface(TM) 小白条"))
Add '    </StandardDirectory>'

# 文件组件
Add '    <ComponentGroup Id="AppFiles" Directory="INSTALLFOLDER">'
foreach ($f in $files) {
    $rel = $f.FullName.Substring($SourceDir.Length).TrimStart('\')
    $relDir = [System.IO.Path]::GetDirectoryName($rel)
    $fileId = Get-StableId 'F_' $rel
    $compId = Get-StableId 'C_' $rel
    $guid = Get-StableGuid $rel
    $dirAttr = if ($relDir) { " Directory=""" + (Get-StableId 'D_' $relDir) + """" } else { "" }
    Add ("      <Component Id=""{0}""{1} Guid=""{2}"">" -f $compId, $dirAttr, $guid)
    Add ("        <File Id=""{0}"" Source=""{1}"" KeyPath=""yes"" />" -f $fileId, (Xml $f.FullName))
    Add '      </Component>'
}
Add '    </ComponentGroup>'

# 开始菜单快捷方式（不做桌面快捷方式）
Add ('    <Component Id="C_StartMenuShortcut" Directory="AppMenuDir" Guid="' + (Get-StableGuid "StartMenuShortcut") + '">')
Add ("      <Shortcut Id=""S_StartMenu"" Name=""{0}"" Description=""{0} ({1})"" Target=""[INSTALLFOLDER]HomeIndicatorWinUI.exe"" WorkingDirectory=""INSTALLFOLDER"" Icon=""AppIcon.ico"" />" -f (Xml $ProductName), $Version)
Add '      <RemoveFolder Id="RF_AppMenuDir" On="uninstall" />'
Add '      <RemoveFolder Id="RF_InstallFolder" On="uninstall" Directory="INSTALLFOLDER" />'
Add '      <RegistryValue Root="HKLM" Key="Software\SurfaceXiaoBaiTiao\Install" Name="StartMenuShortcut" Type="integer" Value="1" KeyPath="yes" />'
Add '    </Component>'

# 机器级自启：直接写 HKLM\...\Run。安装事务本身已提权，所以“装上就生效”，
# 不依赖用户先手动打开一次程序，也不需要每次登录再弹 UAC。
# 卸载时组件随产品移除，值自动消失。
Add ('    <Component Id="C_MachineRun" Directory="INSTALLFOLDER" Guid="' + (Get-StableGuid "MachineRun") + '">')
Add '      <RegistryValue Root="HKLM" Key="Software\Microsoft\Windows\CurrentVersion\Run" Name="SurfaceXiaoBaiTiao" Type="string" Value="&quot;[INSTALLFOLDER]HomeIndicatorWinUI.exe&quot; --autostart" KeyPath="yes" />'
Add '    </Component>'

# 卸载前先打“墓碑”：主程序 / 重启代理 / 假死自愈看到这个值就直接退出，
# 不会再被拉起来和 MSI 的删除步骤抢文件。键是 HKCU\Software\SurfaceXiaoBaiTiao.State，
# 与安装状态键 HKCU\Software\SurfaceXiaoBaiTiao 同级但不被卸载清理删除，
# 因此卸载完成后残留的入口（如果还有）也起不来；下次安装时再清掉。
# 卸载墓碑必须写在“执行卸载的那个用户”自己的配置单元里。
# 之前的 immediate 版本跑在提权上下文，遇到“标准用户 + 管理员批准”的安装会写进管理员的 HKCU，
# 用户自己的 HKCU 里的旧墓碑反而永远清不掉 —— 那会让之后每次双击都直接静默退出。
# 改成 deferred + Impersonate="yes"，保证读写的是当前用户。
Add '    <CustomAction Id="CA_SetUninstallFlag" Directory="SystemFolder" ExeCommand="reg.exe add &quot;HKCU\Software\SurfaceXiaoBaiTiao.State&quot; /v Uninstalled /t REG_DWORD /d 1 /f" Execute="deferred" Impersonate="yes" Return="ignore" />'
Add '    <CustomAction Id="CA_ClearUninstallFlag" Directory="SystemFolder" ExeCommand="reg.exe delete &quot;HKCU\Software\SurfaceXiaoBaiTiao.State&quot; /v Uninstalled /f" Execute="deferred" Impersonate="yes" Return="ignore" />'

# 从旧 per-user 版本升级时，旧配置在 %LOCALAPPDATA%\Programs\SurfaceHomeIndicator\config.ini，
# 而旧版卸载会整目录删掉。新版本把配置改到 %LOCALAPPDATA%\SurfaceHomeIndicator\，
# 所以在移除旧产品之前先复制一份过去（目标已存在则不动，避免覆盖用户新配置）。
Add '    <CustomAction Id="CA_BackupLegacyConfig" Directory="SystemFolder" ExeCommand="cmd.exe /C if exist &quot;[LocalAppDataFolder]Programs\SurfaceHomeIndicator\config.ini&quot; if not exist &quot;[LocalAppDataFolder]SurfaceHomeIndicator\config.ini&quot; (if not exist &quot;[LocalAppDataFolder]SurfaceHomeIndicator&quot; mkdir &quot;[LocalAppDataFolder]SurfaceHomeIndicator&quot; &amp; copy /Y &quot;[LocalAppDataFolder]Programs\SurfaceHomeIndicator\config.ini&quot; &quot;[LocalAppDataFolder]SurfaceHomeIndicator\config.ini&quot;)" Execute="immediate" Return="ignore" />'

# 安装前结束旧实例，避免旧路径与新装目录两份同时抢热键
Add '    <CustomAction Id="CA_KillOldInstance" Directory="SystemFolder" ExeCommand="taskkill.exe /IM HomeIndicatorWinUI.exe /F" Execute="immediate" Return="ignore" />'

# 旧 per-user 版本可能把自启写在 HKCU\Run（而且可能写在别的用户配置单元里）。
# 机器级值已经写好，这里用 Impersonate="yes" 在“执行安装的那个用户会话”里清掉旧值，
# 避免登录时被拉起两份、第二份又被单实例挡掉造成“闪一下”。
Add '    <CustomAction Id="CA_ClearLegacyUserRun" Directory="SystemFolder" ExeCommand="cmd.exe /C reg.exe delete &quot;HKCU\Software\Microsoft\Windows\CurrentVersion\Run&quot; /v SurfaceXiaoBaiTiao /f &amp; reg.exe delete &quot;HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run&quot; /v SurfaceXiaoBaiTiao /f" Execute="deferred" Impersonate="yes" Return="ignore" />'
# 0.0.6~0.0.9 早期版本可能注册过 HIGHEST 计划任务做自启。新版改用机器级 Run 项，
# 安装期（不只是卸载期）就要把这个旧任务删掉，否则登录时任务和 Run 项各拉一份。
Add '    <CustomAction Id="CA_RemoveLegacyTaskOnInstall" Directory="SystemFolder" ExeCommand="schtasks.exe /Delete /TN SurfaceXiaoBaiTiao /F" Execute="deferred" Impersonate="no" Return="ignore" />'
# 旧版是 per-user（装在 %LOCALAPPDATA%\Programs，快捷方式在用户开始菜单）。
# per-machine 安装无法可靠地跨上下文卸载 per-user 产品（常见 1925），所以不硬删 ARP 条目，
# 而是以“执行安装的用户”身份清掉会并存的三样东西：
#   旧 exe 目录、旧开始菜单快捷方式、旧 HKCU Run / StartupApproved（上一条 CA 已清）。
# 这样即使旧 ARP 条目还在，也没有可执行文件和入口，不会再出现“登录拉起两份”。
Add '    <CustomAction Id="CA_PurgeLegacyPerUser" Directory="SystemFolder" ExeCommand="cmd.exe /C rmdir /s /q &quot;[LocalAppDataFolder]Programs\SurfaceHomeIndicator&quot; &amp; del /q &quot;[AppDataFolder]Microsoft\Windows\Start Menu\Programs\Surface(TM) 小白条\*.lnk&quot; &amp; rmdir /q &quot;[AppDataFolder]Microsoft\Windows\Start Menu\Programs\Surface(TM) 小白条&quot;" Execute="deferred" Impersonate="yes" Return="ignore" />'

# 安装完成后启动程序（仅首次安装）。
# per-machine 安装的 immediate CA 跑在提权上下文里，直接启动会让小白条以管理员身份常驻；
# 因此改成 deferred + Impersonate="yes"：在用户会话里、以普通用户身份拉起。
# Return="asyncNoWait"：安装程序不等待它退出。
Add '    <CustomAction Id="CA_LaunchApp" Directory="INSTALLFOLDER" ExeCommand="&quot;[INSTALLFOLDER]HomeIndicatorWinUI.exe&quot;" Execute="deferred" Impersonate="yes" Return="asyncNoWait" />'

# 提权助手（PowerToys 模型）：安装期注册登录计划任务，之后每次登录由任务以 Highest 拉起常驻助手，
# 主程序通过命名管道调用，不再每次弹 UAC。
# 注册直接调安装好的 exe：--register-helper-task 在 WinUI 初始化前就处理完退出，SYSTEM 会话 0 也能跑；
# 任务 XML 由 exe 用真实安装路径现场生成并校验回读，不再依赖随包安装的静态 XML
# （旧方案的 XML 组件没被 Feature 收录，装完文件不存在，schtasks /Create /XML 必败）。
# exe 会把注册结果追加到 %ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out —— 失败必须有痕迹。
Add '    <CustomAction Id="CA_RegisterElevatedHelper" Directory="SystemFolder" ExeCommand="cmd.exe /C mkdir &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs&quot; 2&gt;nul &amp; schtasks.exe /End /TN &quot;\SurfaceXiaoBaiTiao-ElevatedHelper&quot; /F &gt;nul 2&gt;&amp;1 &amp; schtasks.exe /Delete /TN &quot;\SurfaceXiaoBaiTiao\ElevatedHelper&quot; /F &gt;nul 2&gt;&amp;1 &amp; echo ==== install %DATE% %TIME% ====&gt;&gt; &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out&quot; &amp; &quot;[INSTALLFOLDER]HomeIndicatorWinUI.exe&quot; --register-helper-task" Execute="deferred" Impersonate="no" Return="ignore" />'
# 卸载时删除任务（含 Beta 15 遗留的子目录任务名），避免“卸了但每次登录还起来一个高权限助手”。
Add '    <CustomAction Id="CA_UnregisterElevatedHelper" Directory="SystemFolder" ExeCommand="cmd.exe /C mkdir &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs&quot; 2&gt;nul &amp; schtasks.exe /End /TN &quot;\SurfaceXiaoBaiTiao-ElevatedHelper&quot; /F &gt;&gt; &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out&quot; 2&gt;&amp;1 &amp; schtasks.exe /Delete /TN &quot;\SurfaceXiaoBaiTiao\ElevatedHelper&quot; /F &gt;&gt; &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out&quot; 2&gt;&amp;1 &amp; schtasks.exe /Delete /TN &quot;\SurfaceXiaoBaiTiao-ElevatedHelper&quot; /F &gt;&gt; &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out&quot; 2&gt;&amp;1 &amp; if errorlevel 1 (echo UNREGISTER FAIL &gt;&gt; &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out&quot;) else (echo UNREGISTER OK &gt;&gt; &quot;%ProgramData%\SurfaceXiaoBaiTiao\logs\ca-register.out&quot;)" Execute="deferred" Impersonate="no" Return="ignore" />'

# 卸载时清理自启项（HKCU\Run + StartupApproved），config.ini 不在 MSI 里，因此不会被删
Add '    <CustomAction Id="CA_RemoveRunKey" Directory="SystemFolder" ExeCommand="reg.exe delete &quot;HKCU\Software\Microsoft\Windows\CurrentVersion\Run&quot; /v SurfaceXiaoBaiTiao /f" Execute="deferred" Impersonate="yes" Return="ignore" />'
Add '    <CustomAction Id="CA_RemoveStartupApproved" Directory="SystemFolder" ExeCommand="reg.exe delete &quot;HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run&quot; /v SurfaceXiaoBaiTiao /f" Execute="deferred" Impersonate="yes" Return="ignore" />'
# 0.0.6 起登录自启可能由 HIGHEST 计划任务承担；卸载时一并删掉，避免“卸了但每次登录还起来”。
# per-machine 卸载本身已提权，用 Impersonate="no" 才能稳定删掉别的管理员/用户注册的任务。
Add '    <CustomAction Id="CA_RemoveScheduledTask" Directory="SystemFolder" ExeCommand="schtasks.exe /Delete /TN SurfaceXiaoBaiTiao /F" Execute="deferred" Impersonate="no" Return="ignore" />'

# 卸载前先把进程结束掉，否则 exe 被占用、RemoveFiles 删不掉，卸载会“半成功”：
# 文件留在原地下次还能被启动，用户看到的就是“卸了但条还在”。
# 用 deferred + Impersonate，才能结束“当前用户会话里”的实例；/T 连同看门狗重启出的子进程一起收。
Add '    <CustomAction Id="CA_KillOnUninstall" Directory="SystemFolder" ExeCommand="taskkill.exe /IM HomeIndicatorWinUI.exe /F /T" Execute="deferred" Impersonate="yes" Return="ignore" />'

# 收尾：卸载后不残留能被重新启动的入口或旧配置。
# 拆成两段，避免“提权身份写错配置单元”：
#   - 机器级位置（Program Files、公共开始菜单）必须提权删；
#   - 用户级位置（LOCALAPPDATA 数据/旧安装目录、HKCU 安装状态）必须以当前用户身份删。
# 注意：只删 HKCU\Software\SurfaceXiaoBaiTiao，不删同级的 .State 键——卸载墓碑要留到下次安装。
Add '    <CustomAction Id="CA_PurgeMachine" Directory="SystemFolder" ExeCommand="cmd.exe /C rmdir /s /q &quot;[INSTALLFOLDER]&quot; &amp; rmdir /s /q &quot;[AppMenuDir]&quot;" Execute="deferred" Impersonate="no" Return="ignore" />'
Add '    <CustomAction Id="CA_PurgeUser" Directory="SystemFolder" ExeCommand="cmd.exe /C rmdir /s /q &quot;[LocalAppDataFolder]SurfaceHomeIndicator&quot; &amp; rmdir /s /q &quot;[LocalAppDataFolder]Programs\SurfaceHomeIndicator&quot; &amp; reg.exe delete &quot;HKCU\Software\SurfaceXiaoBaiTiao&quot; /f" Execute="deferred" Impersonate="yes" Return="ignore" />'

Add '    <InstallExecuteSequence>'
Add '      <Custom Action="CA_SetUninstallFlag" Before="CA_KillOnUninstall" Condition="REMOVE~=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE" />'
Add '      <Custom Action="CA_BackupLegacyConfig" Before="InstallValidate" Condition="NOT Installed" />'
Add '      <Custom Action="CA_KillOldInstance" Before="InstallValidate" />'
Add '      <Custom Action="CA_ClearUninstallFlag" After="InstallFiles" Condition="NOT REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_KillOnUninstall" Before="RemoveFiles" Condition="REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_UnregisterElevatedHelper" After="CA_KillOnUninstall" Condition="REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_ClearLegacyUserRun" After="InstallFiles" Condition="NOT REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_RemoveLegacyTaskOnInstall" After="CA_ClearLegacyUserRun" Condition="NOT REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_PurgeLegacyPerUser" After="CA_RemoveLegacyTaskOnInstall" Condition="NOT REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_RemoveRunKey" After="RemoveFiles" Condition="REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_RemoveStartupApproved" After="CA_RemoveRunKey" Condition="REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_RemoveScheduledTask" After="CA_RemoveStartupApproved" Condition="REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_PurgeMachine" After="CA_RemoveScheduledTask" Condition="REMOVE~=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE" />'
Add '      <Custom Action="CA_PurgeUser" After="CA_PurgeMachine" Condition="REMOVE~=&quot;ALL&quot; AND NOT UPGRADINGPRODUCTCODE" />'
# 装完就拉起：首次安装和“从旧版升级”都要恢复运行（升级前 CA_KillOldInstance 已经结束旧实例）。
# 之前这里是 Condition="NOT Installed"，升级时旧实例被结束、新实例又没人拉起，
# 用户看到的就是“装完反而没了，还得自己再点一次”。
# deferred + Impersonate 的 CA 必须排在 InstallFinalize 之前，所以在 InstallFiles 之后拉起。
Add '      <Custom Action="CA_RegisterElevatedHelper" After="InstallFiles" Condition="NOT REMOVE~=&quot;ALL&quot;" />'
Add '      <Custom Action="CA_LaunchApp" After="CA_RegisterElevatedHelper" Condition="NOT REMOVE~=&quot;ALL&quot;" />'
Add '    </InstallExecuteSequence>'
Add '  </Package>'
Add '</Wix>'

$wxs = Join-Path $objDir "product.generated.wxs"
[System.IO.File]::WriteAllText($wxs, $sb.ToString(), (New-Object System.Text.UTF8Encoding($false)))

Write-Host "==> WiX source: $wxs"
Write-Host "==> Files: $($files.Count), dirs: $($dirs.Count), size: $([math]::Round((($files | Measure-Object Length -Sum).Sum)/1MB,1)) MB"

if (Test-Path $OutFile) { Remove-Item $OutFile -Force }
& $wixExe build $wxs -arch x64 -o $OutFile
if ($LASTEXITCODE -ne 0) { throw "wix build failed ($LASTEXITCODE)" }

Write-Host ""
Write-Host "MSI: $OutFile"
Get-Item $OutFile | Select-Object FullName, Length, LastWriteTime | Format-List
