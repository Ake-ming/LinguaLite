# 反复开关「翻译设置」面板，配合 sample.py 采样（用于验证内存台阶不累积）。
# 用法：在 性能测试 目录里  powershell -File cycle.ps1 [-ProcessName LinguaLite]
param([string]$ProcessName = 'LinguaLite')

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$flag = Join-Path $root 'scenario.txt'

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class WinApi {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
}
'@

# 窗口句柄按进程名现查，不要写死（换机器/重启就变了）
$proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } |
        Select-Object -First 1
if (-not $proc) { throw "没有找到带可见窗口的 $ProcessName 进程，先启动被测程序。" }
$hwnd = $proc.MainWindowHandle

function Set-Foreground([IntPtr]$h) {
    [WinApi]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 150
}

for ($i = 1; $i -le 5; $i++) {
    "0${i}-settings-cycle-${i}-open" | Set-Content -LiteralPath $flag -Encoding UTF8 -NoNewline
    Set-Foreground $hwnd
    [System.Windows.Forms.SendKeys]::SendWait('^,')
    Start-Sleep -Seconds 4

    "0${i}-settings-cycle-${i}-closed" | Set-Content -LiteralPath $flag -Encoding UTF8 -NoNewline
    Set-Foreground $hwnd
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
    Start-Sleep -Seconds 4
}
'06-after-settings-cycles' | Set-Content -LiteralPath $flag -Encoding UTF8 -NoNewline
Write-Output 'cycles done'
