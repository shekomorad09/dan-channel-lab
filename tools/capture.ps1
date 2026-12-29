$ErrorActionPreference = 'Continue'
$status = @{ screenshot='failed'; uiTree='failed'; note='' }
'{"owner":"shekomorad09","repo":"dan-channel","workdir":"D:\\DanChannel","pollSeconds":45}' | Set-Content -Encoding ASCII config.json
'00' | Set-Content -Encoding ASCII token.dpapi
$proc = Start-Process -FilePath ".\DanChannelWindow.exe" -PassThru
Start-Sleep -Seconds 9
try {
  Add-Type -AssemblyName System.Drawing
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
} catch { $b = $null }
if ($null -eq $b) { Add-Type -AssemblyName System.Windows.Forms; $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds }
try {
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
  $bmp.Save((Join-Path (Get-Location) 'screenshot.png'), [System.Drawing.Imaging.ImageFormat]::Png)
  $sum = 0.0; $n = 0
  for ($x = 0; $x -lt $bmp.Width; $x += 40) { for ($y = 0; $y -lt $bmp.Height; $y += 40) {
    $p = $bmp.GetPixel($x,$y); $sum += ($p.R + $p.G + $p.B) / 3.0; $n++ } }
  $mean = [math]::Round($sum / $n, 2)
  $status.screenshot = if ($mean -lt 2) { 'black' } else { 'captured' }
  $status.meanBrightness = $mean; $status.screen = "$($b.Width)x$($b.Height)"
  $g.Dispose(); $bmp.Dispose()
} catch { $status.note = $_.Exception.Message }
try {
  Add-Type -AssemblyName UIAutomationClient
  Add-Type -AssemblyName UIAutomationTypes
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
  $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.Condition]::TrueCondition)
  $items = @()
  for ($i = 0; $i -lt [math]::Min($all.Count, 300); $i++) {
    $e = $all.Item($i); $r = $e.Current.BoundingRectangle
    $items += @{ name=$e.Current.Name; type=$e.Current.ControlType.ProgrammaticName;
      class=$e.Current.ClassName; x=[int]$r.X; y=[int]$r.Y; w=[int]$r.Width; h=[int]$r.Height }
  }
  @{ window=$root.Current.Name; count=$all.Count; controls=$items } |
    ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 ui-tree.json
  $status.uiTree = 'captured'; $status.uiCount = $all.Count
} catch { $status.note += ' UIA: ' + $_.Exception.Message }
if (-not $proc.HasExited) { $proc.Kill() }
$status | ConvertTo-Json | Set-Content -Encoding UTF8 capture-status.json
$status | ConvertTo-Json
