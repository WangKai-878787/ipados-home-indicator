$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$appProj = Join-Path $root "HomeIndicatorWinUI\HomeIndicatorWinUI.csproj"
$testProj = Join-Path $root "tests\WinUITest\WinUITest.csproj"
$dist = Join-Path $root "dist"

Write-Host "==> Build WinUI3 app (Release, win-x64) ..."
dotnet build $appProj -c Release -r win-x64
if ($LASTEXITCODE -ne 0) { throw "build app failed" }

Write-Host "==> Build self-test tool (Release, win-x64) ..."
dotnet build $testProj -c Release -r win-x64
if ($LASTEXITCODE -ne 0) { throw "build test tool failed" }

$appOut = Join-Path $root "HomeIndicatorWinUI\bin\Release\net9.0-windows10.0.19041.0\win-x64"
$testOut = Join-Path $root "tests\WinUITest\bin\Release\net9.0-windows10.0.19041.0\win-x64"

# app output folder already contains the self-contained Windows App SDK runtime; copy whole folder
$distApp = Join-Path $dist "HomeIndicatorWinUI"
$distTest = Join-Path $dist "WinUITest"
New-Item -ItemType Directory -Force -Path $distApp, $distTest | Out-Null
# 用 robocopy 镜像：Copy-Item -Exclude 在目标已存在时会跳过文件，
# 导致 dist 里的 .xbf/.dll 一直是旧版本（表现为改了 XAML 却仍按老界面解析）。
robocopy $appOut $distApp /E /XF config.ini config.default.ini /XD logs /NFL /NDL /NJH /NJS /NP | Out-Null
Copy-Item $testOut\* $distTest -Recurse -Force

$cfgSrc = Join-Path $root "HomeIndicatorWinUI\config.ini"
$cfgDst = Join-Path $distApp "config.ini"
# 只在首次安装时放种子配置。已有 config.ini 是用户数据，构建绝不能覆盖，
# 否则每次构建都会把用户调好的参数打回旧模板。
if ((Test-Path $cfgSrc) -and -not (Test-Path $cfgDst)) { Copy-Item $cfgSrc $cfgDst -Force }

# config.default.ini 是出厂默认，可以随构建刷新；用户 config.ini 仍然绝不覆盖。
if (Test-Path -LiteralPath (Join-Path $root "HomeIndicatorWinUI\config.default.ini")) {
    Copy-Item -LiteralPath (Join-Path $root "HomeIndicatorWinUI\config.default.ini") -Destination (Join-Path $distApp "config.default.ini") -Force
}

# 更新日志随包安装到程序目录，内容与关于页一致；统一用 UTF-8 BOM，记事本等工具打开不乱码。
$changelogSrc = Join-Path $root "CHANGELOG.md"
if (Test-Path -LiteralPath $changelogSrc) {
    $text = [System.IO.File]::ReadAllText($changelogSrc, [System.Text.Encoding]::UTF8)
    [System.IO.File]::WriteAllText((Join-Path $distApp "CHANGELOG.md"), $text, (New-Object System.Text.UTF8Encoding($true)))
}

# 白框排查工具随包安装到程序目录的 tools\ 下：只读脚本，不参与运行，
# 下次屏幕上再出现不明白框时，双击 Capture-Windows.cmd 即可抓窗口清单 + 截屏。
$toolsSrc = Join-Path $root "tools"
if (Test-Path -LiteralPath $toolsSrc) {
    $toolsDst = Join-Path $distApp "tools"
    New-Item -ItemType Directory -Force -Path $toolsDst | Out-Null
    Copy-Item -LiteralPath (Join-Path $toolsSrc "Capture-Windows.ps1") -Destination $toolsDst -Force
    Copy-Item -LiteralPath (Join-Path $toolsSrc "Capture-Windows.cmd") -Destination $toolsDst -Force
}

Write-Host ""
Write-Host "Build done:"
Get-ChildItem $distApp -Filter *.exe | Format-Table Name, Length, LastWriteTime
Write-Host "App: $distApp\HomeIndicatorWinUI.exe"
Write-Host "Test: $distTest\WinUITest.exe"
