# ResoStretch 编译脚本
# 用法：右键“使用 PowerShell 运行”，或在命令行执行  powershell -ExecutionPolicy Bypass -File build.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src\ResoStretch.cs'
$outDir = Join-Path $root 'dist'
$outExe = Join-Path $outDir 'ResoStretch.exe'
$icoPath = Join-Path $root 'icon.ico'

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) { throw "找不到 .NET Framework 编译器 csc.exe（需要 Windows 自带的 .NET Framework 4.x）" }
Write-Host "编译器: $csc"

# ---- 生成图标（失败则跳过，不影响编译）----
$iconArg = @()
try {
    Add-Type -AssemblyName System.Drawing
    $sizes = @(16, 32, 48, 256)
    $pngs = @()
    foreach ($s in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($s, $s)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)
        $bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255,26,30,38))
        $g.FillRectangle($bg, 0, 0, $s, $s)
        $k = $s / 32.0
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255,255,96,64), [float](2.6*$k))
        $g.DrawRectangle($pen, [float](7.5*$k), [float](5.5*$k), [float](17*$k), [float](12.5*$k))
        $w = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255,235,235,235))
        $g.FillRectangle($w, [float](15*$k), [float](19*$k), [float](2*$k), [float](5*$k))
        $g.FillRectangle($w, [float](9*$k), [float](25*$k), [float](14*$k), [float](2.4*$k))
        $g.Dispose()
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngs += ,$ms.ToArray()
        $bmp.Dispose(); $ms.Dispose()
    }
    $fs = [System.IO.File]::Create($icoPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
        $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$pngs[$i].Length)
        $bw.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $bw.Write($p) }
    $bw.Flush(); $bw.Close(); $fs.Close()
    $iconArg = @("/win32icon:$icoPath")
    Write-Host "图标已生成"
} catch {
    Write-Warning "图标生成失败（跳过）：$($_.Exception.Message)"
    $iconArg = @()
}

# ---- 编译 ----
$args = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    "/out:$outExe",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll'
) + $iconArg + @($src)

& $csc @args
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

Write-Host ""
Write-Host "编译成功:" -ForegroundColor Green
Get-Item $outExe | Select-Object FullName, Length, LastWriteTime | Format-List
