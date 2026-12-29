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
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
  [DllImport("user32.dll")] public static extern int ChangeDisplaySettings(ref DEVMODE devMode, int flags);
  [DllImport("user32.dll")] public static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
  public struct DEVMODE {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
    public short dmSpecVersion; public short dmDriverVersion; public short dmSize;
    public short dmDriverExtra; public int dmFields;
    public int dmPositionX; public int dmPositionY; public int dmDisplayOrientation;
    public int dmDisplayFixedOutput; public short dmColor; public short dmDuplex;
    public short dmYResolution; public short dmTTOption; public short dmCollate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
    public short dmLogPixels; public int dmBitsPerPel; public int dmPelsWidth;
    public int dmPelsHeight; public int dmDisplayFlags; public int dmDisplayFrequency;
    public int dmICMMethod; public int dmICMIntent; public int dmMediaType;
    public int dmDitherType; public int dmReserved1; public int dmReserved2;
    public int dmPanningWidth; public int dmPanningHeight;
  }
}
"@

# Demo mode must need no config/token and write no heartbeat/approval files.
foreach ($f in @('config.json','token.dpapi','gui-heartbeat.json','approval-response.json','approval-request.json','window-errors.log')) {
  if (Test-Path $f) { Remove-Item $f -Force }
}

function Screen-Size {
  # GetSystemMetrics, not Screen.Bounds (cached before display change)
  return "$([LabMouse]::GetSystemMetrics(0))x$([LabMouse]::GetSystemMetrics(1))"
}

# Attempt 1366x768 (Sherif laptop class); record honestly what sticks.
$displayAttempt = @{ requested = '1366x768'; before = (Screen-Size); result = $null; after = $null }
try {
  $dm = New-Object LabMouse+DEVMODE
  $dm.dmSize = 220  # sizeof(DEVMODEA)
  if ([LabMouse]::EnumDisplaySettings([NullString]::Value, -1, [ref]$dm)) {
    $dm.dmPelsWidth = 1366; $dm.dmPelsHeight = 768
    $dm.dmFields = 0x80000 -bor 0x100000  # DM_PELSWIDTH | DM_PELSHEIGHT
    $displayAttempt.result = [LabMouse]::ChangeDisplaySettings([ref]$dm, 0)
    Start-Sleep -Milliseconds 1500
  } else { $displayAttempt.result = 'EnumDisplaySettings failed' }
} catch { $displayAttempt.result = $_.Exception.Message }
$displayAttempt.after = Screen-Size

# DPI 125/150 attempt: LogPixels registry needs logoff to take effect in
# a runner session; set, measure actual session DPI, restore, record.
$dpiAttempt = @{ requested = @('125%','150%'); actualDpiX = $null; note = '' }
try {
  $g = [System.Drawing.Graphics]::FromHwnd([IntPtr]::Zero)
  $dpiAttempt.actualDpiX = $g.DpiX; $g.Dispose()
  $key = 'HKCU:\Control Panel\Desktop'
  $orig = (Get-ItemProperty -Path $key -Name LogPixels -ErrorAction SilentlyContinue).LogPixels
  Set-ItemProperty -Path $key -Name LogPixels -Value 144
  $g2 = [System.Drawing.Graphics]::FromHwnd([IntPtr]::Zero)
  $after = $g2.DpiX; $g2.Dispose()
  if ($null -eq $orig) { Remove-ItemProperty -Path $key -Name LogPixels -ErrorAction SilentlyContinue }
  else { Set-ItemProperty -Path $key -Name LogPixels -Value $orig }
  $dpiAttempt.note = "LogPixels=144 (150%) written and restored; session DpiX stayed $after - per-session DPI change needs logoff, not possible mid-run on hosted runner"
} catch { $dpiAttempt.note = $_.Exception.Message }

function Save-Screenshot([string]$Name) {
  $bw = [LabMouse]::GetSystemMetrics(0); $bh = [LabMouse]::GetSystemMetrics(1)
  $b = New-Object System.Drawing.Rectangle 0, 0, $bw, $bh
  $bmp = New-Object System.Drawing.Bitmap $bw, $bh
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save((Join-Path (Get-Location) $Name), [System.Drawing.Imaging.ImageFormat]::Png)
  $sum = 0.0; $n = 0
  for ($x = 0; $x -lt $bmp.Width; $x += 40) { for ($y = 0; $y -lt $bmp.Height; $y += 40) {
    $p = $bmp.GetPixel($x,$y); $sum += ($p.R + $p.G + $p.B) / 3.0; $n++ } }
  $mean = [math]::Round($sum / $n, 2)
  $g.Dispose(); $bmp.Dispose()
  $hash = (Get-FileHash (Join-Path (Get-Location) $Name) -Algorithm SHA256).Hash
  return @{ file=$Name; meanBrightness=$mean; screen="$($b.Width)x$($b.Height)"; sha256=$hash }
}

function Click-Chat {
  [void][LabMouse]::SetCursorPos([int]([LabMouse]::GetSystemMetrics(0) * 0.3), 170)
  [LabMouse]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
  [LabMouse]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
  Start-Sleep -Milliseconds 400
}

$script:timing = @{}

function Start-Demo([string]$Arg) {
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  $proc = Start-Process -FilePath ".\DanChannelWindow.exe" -ArgumentList $Arg -PassThru
  while (-not $proc.HasExited -and $proc.MainWindowHandle -eq 0 -and $sw.ElapsedMilliseconds -lt 15000) {
    Start-Sleep -Milliseconds 100; $proc.Refresh()
  }
  $startupMs = $sw.ElapsedMilliseconds
  Start-Sleep -Seconds 4
  $resizeMs = $null
  if (-not $proc.HasExited) {
    [void][LabMouse]::SetForegroundWindow($proc.MainWindowHandle)
    $sw2 = [System.Diagnostics.Stopwatch]::StartNew()
    [void][LabMouse]::ShowWindow($proc.MainWindowHandle, 3) # SW_MAXIMIZE
    Start-Sleep -Milliseconds 1200
    $resizeMs = $sw2.ElapsedMilliseconds
  }
  return @{ proc=$proc; startupMs=$startupMs; resizeMs=$resizeMs }
}

function Capture-Demo([string]$Arg, [string]$Prefix, [bool]$WantTree) {
  $started = Start-Demo $Arg
  $proc = $started.proc
  $result = @{ arg=$Arg; exited=$proc.HasExited; startupMs=$started.startupMs; resizeMs=$started.resizeMs }
  if (-not $proc.HasExited) {
    # Initial shot BEFORE any keys: proves chat opens at newest (bottom).
    $result.initial = Save-Screenshot "$Prefix-initial.png"
    Click-Chat
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    [System.Windows.Forms.SendKeys]::SendWait("{END}")
    Start-Sleep -Milliseconds 800
    $result.bottom = Save-Screenshot "$Prefix-bottom.png"
    $result.paintMs = $sw.ElapsedMilliseconds
    [System.Windows.Forms.SendKeys]::SendWait("{HOME}")
    Start-Sleep -Milliseconds 800
    $result.top = Save-Screenshot "$Prefix.png"
    for ($i = 0; $i -lt 6; $i++) {
      [System.Windows.Forms.SendKeys]::SendWait("{DOWN}")
      Start-Sleep -Milliseconds 150
    }
    Start-Sleep -Milliseconds 600
    $result.mid = Save-Screenshot "$Prefix-mid.png"
    $result.distinct = ($result.top.sha256 -ne $result.mid.sha256) -and
      ($result.mid.sha256 -ne $result.bottom.sha256) -and
      ($result.top.sha256 -ne $result.bottom.sha256)
    $result.initialEqualsBottom = ($result.initial.sha256 -eq $result.bottom.sha256)
    if ($WantTree) {
      try {
        Add-Type -AssemblyName UIAutomationClient
        Add-Type -AssemblyName UIAutomationTypes
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
          [System.Windows.Automation.Condition]::TrueCondition)
        $items = @(); $violations = @(); $scrollOverflow = 0
        $byParent = @{}
        for ($i = 0; $i -lt [math]::Min($all.Count, 400); $i++) {
          $e = $all.Item($i); $r = $e.Current.BoundingRectangle
          $items += @{ name=$e.Current.Name; type=$e.Current.ControlType.ProgrammaticName;
            class=$e.Current.ClassName; x=[int]$r.X; y=[int]$r.Y; w=[int]$r.Width; h=[int]$r.Height }
          if ($e.Current.IsOffscreen -or $r.Width -le 0 -or $r.Height -le 0) { continue }
          $parent = $walker.GetParent($e)
          if ($null -eq $parent) { continue }
          $pr = $parent.Current.BoundingRectangle
          if ($pr.Width -gt 0 -and $pr.Height -gt 0) {
            $out = ($r.X -lt $pr.X - 2) -or ($r.Y -lt $pr.Y - 2) -or
                   ($r.X + $r.Width -gt $pr.X + $pr.Width + 2) -or
                   ($r.Y + $r.Height -gt $pr.Y + $pr.Height + 2)
            if ($out) {
              # Scrollable hosts legitimately clip taller children.
              if ($r.Height -gt $pr.Height -or $r.Width -gt $pr.Width) { $scrollOverflow++ }
              else {
                $violations += "bounds: '$($e.Current.Name)' [$([int]$r.X),$([int]$r.Y),$([int]$r.Width)x$([int]$r.Height)] outside parent '$($parent.Current.Name)' [$([int]$pr.X),$([int]$pr.Y),$([int]$pr.Width)x$([int]$pr.Height)]"
              }
            }
          }
          $pid2 = ($parent.GetRuntimeId() -join '.')
          if (-not $byParent.ContainsKey($pid2)) { $byParent[$pid2] = @() }
          $byParent[$pid2] += @{ name=$e.Current.Name; class=$e.Current.ClassName; x=$r.X; y=$r.Y; w=$r.Width; h=$r.Height }
        }
        foreach ($k in $byParent.Keys) {
          $kids = $byParent[$k]
          for ($ia = 0; $ia -lt $kids.Count; $ia++) { for ($ib = $ia + 1; $ib -lt $kids.Count; $ib++) {
            $ka = $kids[$ia]; $kb = $kids[$ib]
            $ix = [math]::Min($ka.x + $ka.w, $kb.x + $kb.w) - [math]::Max($ka.x, $kb.x)
            $iy = [math]::Min($ka.y + $ka.h, $kb.y + $kb.h) - [math]::Max($ka.y, $kb.y)
            if ($ix -gt 4 -and $iy -gt 4) {
              # Placeholder overlays the input by design.
              $names = "$($ka.name)|$($kb.name)"
              if ($names -match 'اكتب رسالة لدان' -and ($ka.class -match 'EDIT' -or $kb.class -match 'EDIT')) { continue } # placeholder over input by design
              if (($ka.name -eq '' -or $kb.name -eq '') -and ($ix * $iy) -lt 900) { continue }
              $violations += "overlap: '$($ka.name)' x '$($kb.name)' ${ix}x${iy}"
            }
          } }
        }
        @{ window=$root.Current.Name; count=$all.Count; controls=$items } |
          ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 ui-tree-demo.json
        $result.uiCount = $all.Count
        $result.layoutViolations = $violations
        $result.scrollOverflowAllowed = $scrollOverflow
      } catch { $result.uiError = $_.Exception.Message }
    }
    if (-not $proc.HasExited) { $proc.Kill() }
  }
  return $result
}

function Capture-State([string]$Arg, [string]$Name) {
  $started = Start-Demo $Arg
  $proc = $started.proc
  $result = @{ arg=$Arg; exited=$proc.HasExited; startupMs=$started.startupMs }
  if (-not $proc.HasExited) {
    $result.shot = Save-Screenshot $Name
    if (-not $proc.HasExited) { $proc.Kill() }
  }
  return $result
}

$status = @{ mode='demo'; note=''; display=$displayAttempt; dpi=$dpiAttempt }
try {
  $status.light = Capture-Demo '--demo-light' 'demo-light' $true
  Start-Sleep -Seconds 1
  $status.dark = Capture-Demo '--demo-dark' 'demo-dark' $false
  Start-Sleep -Seconds 1
  $status.empty = Capture-State '--demo-empty' 'demo-empty.png'
  $status.states = @{}
  foreach ($pair in @(
      @('--demo-code','demo-code.png'), @('--demo-attachment','demo-attachment.png'),
      @('--demo-longpath','demo-longpath.png'), @('--demo-mixed','demo-mixed.png'),
      @('--demo-hover','demo-hover.png'), @('--demo-focus','demo-focus.png'),
      @('--demo-dark-focus','demo-dark-focus.png'),
      @('--demo-bottom','demo-bottom.png'))) {
    Start-Sleep -Seconds 1
    $status.states[$pair[0]] = Capture-State $pair[0] $pair[1]
  }
} catch { $status.note = $_.Exception.Message }
$status.timing = @{
  startupMs = $status.light.startupMs
  resizeMs = $status.light.resizeMs
  paintMs = $status.light.paintMs
  note = 'external: startup=process to window handle, resize=maximize+settle, paint=END key+settle+screenshot'
}
$status.heartbeatWritten = Test-Path 'gui-heartbeat.json'
$status.approvalResponseWritten = Test-Path 'approval-response.json'
$status.errorLogWritten = Test-Path 'window-errors.log'
$status | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 capture-status.json
$status | ConvertTo-Json -Depth 6
# Layout assertions FAIL the run on violation.
if ($status.light.layoutViolations -and $status.light.layoutViolations.Count -gt 0) {
  Write-Host "LAYOUT VIOLATIONS:"; $status.light.layoutViolations | ForEach-Object { Write-Host $_ }
  exit 1
}
