# LinguaLite 打包脚本
# 用法：
#   powershell -ExecutionPolicy Bypass -File build.ps1              # 打包到 dist\LinguaLite
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Shortcut    # 打包并重建桌面快捷方式
param(
    [switch]$Shortcut
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

# 1) 找到「带 SDK 的 dotnet」：PATH 里的 dotnet.exe 有可能只是运行时外壳（没有 SDK）
function Find-DotnetWithSdk {
    $candidates = @()
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    $candidates += (Join-Path $env:USERPROFILE ".dotnet-sdk8\dotnet.exe")
    $candidates += (Join-Path $env:USERPROFILE ".dotnet\dotnet.exe")
    $candidates += "C:\Program Files\dotnet\dotnet.exe"
    foreach ($c in $candidates) {
        if (-not $c -or -not (Test-Path $c)) { continue }
        $sdks = & $c --list-sdks 2>$null
        if ($sdks) { return $c }
    }
    return $null
}

$dotnet = Find-DotnetWithSdk
if (-not $dotnet) { throw "未找到带 SDK 的 dotnet，请先安装 .NET 8 SDK（https://dotnet.microsoft.com/download/dotnet/8.0）。" }
Write-Host "使用 SDK 宿主：$dotnet"

# 2) 关掉正在运行的实例，否则 dll 被占用无法覆盖
Get-Process -Name LinguaLite -ErrorAction SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force }
Start-Sleep -Seconds 1

# 3) 发布框架依赖版（不打包运行时，体积小；需要系统已安装 .NET Desktop Runtime 8）
$out = Join-Path $root "dist\LinguaLite"
& $dotnet publish "LinguaLite.csproj" -c Release -o $out --nologo
if ($LASTEXITCODE -ne 0) { throw "打包失败（dotnet publish 退出码 $LASTEXITCODE）。" }

Copy-Item (Join-Path $root "README.md") -Destination $out -Force -ErrorAction SilentlyContinue

$exe = Join-Path $out "LinguaLite.exe"

# 4) 可选：桌面快捷方式
if ($Shortcut) {
    $link = Join-Path ([Environment]::GetFolderPath("Desktop")) "LinguaLite.lnk"
    $shell = New-Object -ComObject WScript.Shell
    $sc = $shell.CreateShortcut($link)
    $sc.TargetPath = $exe
    $sc.WorkingDirectory = $out
    $sc.IconLocation = "$exe,0"
    $sc.Description = "LinguaLite - 轻量级大模型翻译"
    $sc.Save()
    Write-Host "快捷方式：$link"
}

$size = [math]::Round(((Get-Item $exe).Length + (Get-Item (Join-Path $out "LinguaLite.dll")).Length) / 1KB, 0)
Write-Host ""
Write-Host "打包完成：$exe  （约 $size KB，另有 config.json 会在首次运行时生成在同目录）"
