<#
  MacStyle — Visual theme
  - Dark mode (black pixels cost no power on OLED screens)
  - Transparency effects on
  - An original dark, macOS-flavoured wallpaper generated at your screen resolution
  Previous settings are backed up; to undo:  .\apply-theme.ps1 -Restore
#>
param([switch]$Restore)

$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:APPDATA 'MacStyle'
$backupFile = Join-Path $dir 'tema-yedek.json'
$wallFile = Join-Path $dir 'duvar-kagidi.png'
New-Item -ItemType Directory -Force $dir | Out-Null

$personalize = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'

Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Wall {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern bool SystemParametersInfo(int a, int b, string c, int d);
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
}
"@
function Set-Wallpaper($path) { [Wall]::SystemParametersInfo(20, 0, $path, 3) | Out-Null }

if ($Restore) {
  if (-not (Test-Path $backupFile)) { Write-Host 'No backup found.'; exit }
  $b = Get-Content $backupFile -Raw | ConvertFrom-Json
  Set-ItemProperty $personalize AppsUseLightTheme $b.AppsUseLightTheme
  Set-ItemProperty $personalize SystemUsesLightTheme $b.SystemUsesLightTheme
  Set-ItemProperty $personalize EnableTransparency $b.EnableTransparency
  if ($b.WallPaper) { Set-Wallpaper $b.WallPaper }
  Remove-Item $backupFile
  Write-Host 'Theme restored.' -ForegroundColor Green
  exit
}

# --- Backup (first run only)
if (-not (Test-Path $backupFile)) {
  $p = Get-ItemProperty $personalize
  [pscustomobject]@{
    AppsUseLightTheme    = $p.AppsUseLightTheme
    SystemUsesLightTheme = $p.SystemUsesLightTheme
    EnableTransparency   = $p.EnableTransparency
    WallPaper            = (Get-ItemProperty 'HKCU:\Control Panel\Desktop').WallPaper
  } | ConvertTo-Json | Set-Content $backupFile -Encoding UTF8
}

# --- Dark mode + transparency
Set-ItemProperty $personalize AppsUseLightTheme 0
Set-ItemProperty $personalize SystemUsesLightTheme 0
Set-ItemProperty $personalize EnableTransparency 1
Write-Host '  [OK]  Dark mode' -ForegroundColor Green

# --- Wallpaper: generated at the real screen resolution
[Wall]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
$W = 0; $H = 0
foreach ($s in [System.Windows.Forms.Screen]::AllScreens) { $W = [Math]::Max($W, $s.Bounds.Width); $H = [Math]::Max($H, $s.Bounds.Height) }

$bmp = New-Object System.Drawing.Bitmap $W, $H
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
$g.Clear([System.Drawing.Color]::FromArgb(255, 6, 6, 12))   # almost black: OLED friendly

function Add-Glow($cx, $cy, $rx, $ry, $a, $r, $gr, $b) {
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddEllipse([float]($cx - $rx), [float]($cy - $ry), [float](2 * $rx), [float](2 * $ry))
  $brush = New-Object System.Drawing.Drawing2D.PathGradientBrush $path
  $brush.CenterColor = [System.Drawing.Color]::FromArgb($a, $r, $gr, $b)
  $brush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, $r, $gr, $b))
  $blend = New-Object System.Drawing.Drawing2D.Blend 4
  $blend.Factors = [float[]](0, 0.35, 0.75, 1); $blend.Positions = [float[]](0, 0.35, 0.7, 1)
  $brush.Blend = $blend
  $g.FillPath($brush, $path)
  $brush.Dispose(); $path.Dispose()
}
# Soft colour waves (violet, navy, coral)
Add-Glow ($W * 0.22) ($H * 0.95) ($W * 0.55) ($H * 0.55) 170  88  44 190
Add-Glow ($W * 0.70) ($H * 1.05) ($W * 0.60) ($H * 0.50) 160  24  70 200
Add-Glow ($W * 0.92) ($H * 0.70) ($W * 0.35) ($H * 0.40) 120 230  90 120
Add-Glow ($W * 0.45) ($H * 0.70) ($W * 0.30) ($H * 0.25)  90 140  80 230
Add-Glow ($W * 0.10) ($H * 0.15) ($W * 0.30) ($H * 0.25)  40  60  60 160

$g.Dispose()
$bmp.Save($wallFile, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Set-Wallpaper $wallFile
Write-Host "  [OK]  Wallpaper ($W x $H)" -ForegroundColor Green

Write-Host ''
Write-Host 'Theme applied. To undo:  .\apply-theme.ps1 -Restore' -ForegroundColor Cyan
