<#
  MacStyle — Battery optimization
  Only changes ON-BATTERY (DC) power settings; plugged-in performance stays the same.
  The previous value of every setting is saved to %APPDATA%\MacStyle\pil-yedek.json; to undo:  .\battery-optimize.ps1 -Restore

  Usage:
    .\battery-optimize.ps1            # recommended settings
    .\battery-optimize.ps1 -Extreme   # + Turbo Boost off on battery (much longer battery life, slightly slower)
    .\battery-optimize.ps1 -Restore   # put everything back
#>
param([switch]$Extreme, [switch]$Restore)

$ErrorActionPreference = 'Stop'
$backupFile = Join-Path $env:APPDATA 'MacStyle\pil-yedek.json'
New-Item -ItemType Directory -Force (Split-Path $backupFile) | Out-Null

# [subgroup, setting, new on-battery value, description]
$settings = @(
  @('7516b95f-f776-4464-8c53-06167f40cc99', '3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e', 180,   'Turn off display after 3 min (biggest win on OLED)'),
  @('238c9fa8-0aad-41ed-83f4-97be242c8f20', '29f6c1db-86da-48c5-9fdb-f2b67b1f44da', 600,   'Sleep after 10 min'),
  @('238c9fa8-0aad-41ed-83f4-97be242c8f20', '9d7815a6-7ee4-497e-8888-515a05f02364', 10800, 'Hibernate after 3 h of sleep (no dead battery overnight)'),
  @('fea3413e-7e05-4911-9a71-700331f1c294', 'f15576e8-98b7-4186-b944-eafa664402d9', 0,     'No network while asleep (no drain in the bag)'),
  @('19cbb8fa-5279-450e-9fac-8a3d5fedd0c1', '12bbebe6-58d6-4636-95bb-3217ef867c1a', 3,     'Wi-Fi: maximum power saving'),
  @('44f3beca-a7c0-460e-9df2-bb8b99e0cba6', '3619c3f2-afb2-4afc-b0e9-e7fef372de36', 0,     'Intel graphics: Maximum Battery Life'),
  @('9596fb26-9850-41fd-ac3e-f7c3c00afd4b', '34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4', 2,     'Video playback: prefer power saving'),
  @('9596fb26-9850-41fd-ac3e-f7c3c00afd4b', '10778347-1370-4ee0-8bbd-33bdacaade49', 0,     'Video quality: power-saving bias'),
  @('501a4d13-42af-4429-9fd1-a8218c268e20', 'ee12f906-d277-404b-b6da-e5fa1a576df5', 2,     'PCI Express: maximum power saving'),
  @('2a737441-1930-4402-8d77-b2bebba308a3', '48e6b7a6-50f5-4782-a5d4-53bb8f07e226', 1,     'USB selective suspend on'),
  @('4f971e89-eebd-4455-a8de-9e59040e7347', '5ca83367-6e45-459f-a27b-476b1d01c936', 1,     'Sleep when the lid closes')
)
if ($Extreme) {
  $settings += ,@('54533251-82be-4824-96c1-47b60b740d00', 'bc5038f7-23e0-4960-96da-33abaf5935ec', 99, 'Max processor state 99% (Turbo Boost off)')
}

function Get-DcValue($sub, $set) {
  $out = powercfg /qh SCHEME_CURRENT $sub $set 2>$null
  $line = $out | Select-String 'Current DC Power Setting Index' | Select-Object -First 1
  if (-not $line) { return $null }
  return [Convert]::ToInt32(($line.Line -split ':')[-1].Trim(), 16)
}

if ($Restore) {
  if (-not (Test-Path $backupFile)) { Write-Host 'No backup found, nothing to restore.'; exit }
  $backup = Get-Content $backupFile -Raw | ConvertFrom-Json
  foreach ($b in $backup) {
    if ($null -eq $b.old) { continue }
    powercfg /setdcvalueindex SCHEME_CURRENT $b.sub $b.set $b.old 2>$null
  }
  powercfg /setactive SCHEME_CURRENT
  Remove-Item $backupFile
  Write-Host 'All battery settings restored.' -ForegroundColor Green
  exit
}

# Backup only on the first run (so re-running never overwrites the true original values)
$existing = @{}
if (Test-Path $backupFile) { (Get-Content $backupFile -Raw | ConvertFrom-Json) | ForEach-Object { $existing["$($_.sub)/$($_.set)"] = $_ } }

$backup = @()
foreach ($s in $settings) {
  $sub, $set, $value, $desc = $s
  $key = "$sub/$set"
  $old = if ($existing.ContainsKey($key)) { $existing[$key].old } else { Get-DcValue $sub $set }
  $backup += [pscustomobject]@{ sub = $sub; set = $set; old = $old; desc = $desc }

  powercfg /setdcvalueindex SCHEME_CURRENT $sub $set $value 2>$null
  if ($LASTEXITCODE -eq 0) { Write-Host "  [OK]  $desc" -ForegroundColor Green }
  else { Write-Host "  [--]  $desc  (not available on this device, skipped)" -ForegroundColor DarkGray }
}
foreach ($k in $existing.Keys) { if (-not ($backup | Where-Object { "$($_.sub)/$($_.set)" -eq $k })) { $backup += $existing[$k] } }
$backup | ConvertTo-Json | Set-Content $backupFile -Encoding UTF8

powercfg /setactive SCHEME_CURRENT
Write-Host ''
Write-Host 'Battery settings applied (on battery only).' -ForegroundColor Cyan
Write-Host "To undo:  .\battery-optimize.ps1 -Restore"
