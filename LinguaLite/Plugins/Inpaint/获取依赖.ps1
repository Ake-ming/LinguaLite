<#
  为「文字擦除」插件准备依赖（只在需要重新编译 / 首次搭建时才用）。

  需要下载两样东西，加起来约 105 MB：
    1) Microsoft.ML.OnnxRuntime 1.20.1          —— 原生 onnxruntime.dll（约 11 MB）+ 托管绑定
    2) Microsoft.ML.OnnxRuntime.Managed 1.20.1  —— 托管绑定 Microsoft.ML.OnnxRuntime.dll（约 200 KB）

  用法：
    powershell -ExecutionPolicy Bypass -File 获取依赖.ps1

  为什么不用 PackageReference：这一包的 nupkg 有 100+ MB（含所有平台的原生库），
  国内直接 restore 基本拉不动；这里改成「下载 nupkg → 解到 .pkg\ → 项目按路径引用」，
  只解一次，之后离线也能编。
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$pkg = Join-Path $root '.pkg'
$proxy = 'http://127.0.0.1:7897'   # Clash 默认混合端口；没有代理就留空

New-Item -ItemType Directory -Force -Path $pkg | Out-Null

function Get-NuGetPackage([string]$id, [string]$version, [string]$targetDir) {
    $file = Join-Path $pkg "$id.$version.nupkg"
    if (-not (Test-Path $file)) {
        $url = "https://api.nuget.org/v3-flatcontainer/$id/$version/$id.$version.nupkg"
        Write-Host "下载 $id $version …"
        $args = @('-sS', '-L', '--max-time', '600', '-o', $file, $url)
        if ($proxy) { $args = @('-sS', '-L', '-x', $proxy, '--max-time', '600', '-o', $file, $url) }
        & curl.exe @args
        if (-not (Test-Path $file)) {
            # 代理不通就退回直连（nuget.org 会 302 到国内 CDN，通常反而更快）
            Write-Host "  代理失败，改直连…"
            & curl.exe -sS -L --max-time 600 -o $file $url
        }
    }
    if (-not (Test-Path $file)) { throw "下载失败：$id $version" }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path $targetDir) { Remove-Item $targetDir -Recurse -Force }
    [System.IO.Compression.ZipFile]::ExtractToDirectory($file, $targetDir)
    Write-Host "  解压到 $targetDir"
}

Get-NuGetPackage 'microsoft.ml.onnxruntime' '1.20.1' (Join-Path $pkg 'extracted')
Get-NuGetPackage 'microsoft.ml.onnxruntime.managed' '1.20.1' (Join-Path $pkg 'managed')

$dll = Join-Path $pkg 'managed\lib\net8.0\Microsoft.ML.OnnxRuntime.dll'
$native = Join-Path $pkg 'extracted\runtimes\win-x64\native\onnxruntime.dll'
if (-not (Test-Path $dll)) { throw "缺少托管绑定：$dll" }
if (-not (Test-Path $native)) { throw "缺少原生库：$native" }

Write-Host ""
Write-Host "依赖就绪："
Write-Host "  托管  $([Math]::Round((Get-Item $dll).Length/1KB)) KB"
Write-Host "  原生  $([Math]::Round((Get-Item $native).Length/1MB,1)) MB"
Write-Host ""
Write-Host "还需要模型（约 28 MB，MIT）："
Write-Host "  models\migan.onnx ← https://huggingface.co/imagingforgood/mi-gan-512-onnx"
Write-Host "  国内可用镜像：https://hf-mirror.com/imagingforgood/mi-gan-512-onnx/resolve/main/migan.onnx"
