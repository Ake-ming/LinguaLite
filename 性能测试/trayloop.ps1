# 反复「收进托盘 → 托盘单击恢复」，配合 sample.py 采样（验证托盘往返不涨内存）。
# 用法：在 性能测试 目录里  powershell -File trayloop.ps1 [-ProcessName LinguaLite]
param([string]$ProcessName = 'LinguaLite')

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$flag = Join-Path $root 'scenario3.txt'

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TrayApi {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string title);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
}
'@

$wmTray = 0x8000 + 0x21
$lbtnUp = [IntPtr]0x0202

# 主窗口句柄按进程名现查，不要写死
$proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } |
        Select-Object -First 1
if (-not $proc) { throw "没有找到带可见窗口的 $ProcessName 进程，先启动被测程序。" }
$main = $proc.MainWindowHandle

for ($i = 1; $i -le 4; $i++) {
    # 1) 用程序自己的 Alt+F4 收起（触发 HideToTray + ScheduleTrayTrim）
    "T${i}-cycle-${i}-hide" | Set-Content -LiteralPath $flag -Encoding UTF8 -NoNewline
    [TrayApi]::SetForegroundWindow($main) | Out-Null
    Start-Sleep -Milliseconds 200
    [System.Windows.Forms.SendKeys]::SendWait('%{F4}')
    Start-Sleep -Seconds 6

    # 2) 用程序自己的托盘单击恢复（触发 RestoreFromTray）
    "T${i}-cycle-${i}-show" | Set-Content -LiteralPath $flag -Encoding UTF8 -NoNewline
    $sink = [TrayApi]::FindWindowW('LinguaLiteTraySink', $null)
    [TrayApi]::PostMessageW($sink, $wmTray, [IntPtr]::Zero, $lbtnUp) | Out-Null
    Start-Sleep -Seconds 6
}
'S05-after-tray-loops-idle' | Set-Content -LiteralPath $flag -Encoding UTF8 -NoNewline
Write-Output 'tray loops done'
