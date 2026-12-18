# Crops the tour's pictures to the game's 16:9 area and scales them to 1600x900 (rig\shots -> rig\shots\view).
param([string]$Src = "")
$rig = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Src) { $Src = Join-Path $rig "shots" }
$dst = Join-Path $Src "view"
New-Item -ItemType Directory -Path $dst -Force | Out-Null
Add-Type -AssemblyName System.Drawing
foreach ($f in Get-ChildItem $Src -Filter *.png | Sort-Object Name) {
  $img = [System.Drawing.Image]::FromFile($f.FullName)
  $h = $img.Height; $w = [int]($h * 16 / 9); $x = [int](($img.Width - $w) / 2); if ($x -lt 0) { $x = 0; $w = $img.Width }
  $out = New-Object System.Drawing.Bitmap 1600, 900
  $g = [System.Drawing.Graphics]::FromImage($out); $g.InterpolationMode = 'HighQualityBicubic'
  $g.DrawImage($img, (New-Object System.Drawing.Rectangle 0, 0, 1600, 900), (New-Object System.Drawing.Rectangle $x, 0, $w, $h), [System.Drawing.GraphicsUnit]::Pixel)
  $g.Dispose(); $img.Dispose()
  $out.Save((Join-Path $dst $f.Name), [System.Drawing.Imaging.ImageFormat]::Png); $out.Dispose()
}
Get-ChildItem $dst -Filter *.png | Sort-Object Name | ForEach-Object { $_.Name + "  " + [int]($_.Length / 1024) + " KB" }
