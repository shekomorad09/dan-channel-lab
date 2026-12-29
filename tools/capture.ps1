$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class LabMouse {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
"@

# Demo mode must need no config/token and write no heartbeat/approval files.
foreach ($f in @('config.json','token.dpapi','gui-heartbeat.json','approval-response.json','approval-request.json')) {
  if (Test-Path $f) { Remove-Item $f -Force }
}

function Save-Screenshot([string]$Name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
  $bmp.Save((Join-Path (Get-Location) $Name), [System.Drawing.Imaging.ImageFormat]::Png)
  $sum = 0.0; $n = 0
  for ($x = 0; $x -lt $bmp.Width; $x += 40) { for ($y = 0; $y -lt $bmp.Height; $y += 40) {
    $p = $bmp.GetPixel($x,$y); $sum += ($p.R + $p.G + $p.B) / 3.0; $n++ } }
  $mean = [math]::Round($sum / $n, 2)
  $g.Dispose(); $bmp.Dispose()
  return @{ file=$Name; meanBrightness=$mean; screen="$($b.Width)x$($b.Height)" }
}

function Capture-Demo([string]$Arg, [string]$TopName, [string]$BottomName, [string]$MidName, [bool]$WantTree) {
  $proc = Start-Process -FilePath ".\DanChannelWindow.exe" -ArgumentList $Arg -PassThru
  Start-Sleep -Seconds 6
  $result = @{ arg=$Arg; exited=$proc.HasExited }
  if (-not $proc.HasExited) {
    [void][LabMouse]::SetForegroundWindow($proc.MainWindowHandle)
    [void][LabMouse]::ShowWindow($proc.MainWindowHandle, 3) # SW_MAXIMIZE
    Start-Sleep -Milliseconds 1200
    # Bottom view first (code + file card), then click chat + Home for top view.
    $result.bottom = Save-Screenshot $BottomName
    [void][LabMouse]::SetCursorPos(360, 300)
    [LabMouse]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    [LabMouse]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait("{HOME}")
    Start-Sleep -Milliseconds 800
    $result.top = Save-Screenshot $TopName
    [System.Windows.Forms.SendKeys]::SendWait("{PGDN}")
    Start-Sleep -Milliseconds 800
    $result.mid = Save-Screenshot $MidName
    if ($WantTree) {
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
          ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 ui-tree-demo.json
        $result.uiCount = $all.Count
      } catch { $result.uiError = $_.Exception.Message }
    }
    if (-not $proc.HasExited) { $proc.Kill() }
  }
  return $result
}

$status = @{ mode='demo'; note='' }
try {
  $status.light = Capture-Demo '--demo-light' 'demo-light.png' 'demo-light-bottom.png' 'demo-light-mid.png' $true
  Start-Sleep -Seconds 1
  $status.dark = Capture-Demo '--demo-dark' 'demo-dark.png' 'demo-dark-bottom.png' 'demo-dark-mid.png' $false
} catch { $status.note = $_.Exception.Message }
$status.heartbeatWritten = Test-Path 'gui-heartbeat.json'
$status.approvalResponseWritten = Test-Path 'approval-response.json'
$status | ConvertTo-Json -Depth 5 | Set-Content -Encoding UTF8 capture-status.json
$status | ConvertTo-Json -Depth 5
