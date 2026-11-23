$ErrorActionPreference = "Continue"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
Set-Location $Root
$ffCmd = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
if (-not $ffCmd) { throw "ffmpeg.exe not found on PATH" }
$ff = $ffCmd.Source
$exe = Join-Path $Root "src\Geo2D.App\bin\Debug\net8.0-windows\OpenStrata2D.exe"
$outRoot = Join-Path $PSScriptRoot "out"
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
if (-not (Test-Path $ff)) { throw "ffmpeg missing: $ff" }
if (-not (Test-Path $exe)) { throw "exe missing: $exe" }

$all = @(
  @{ Name = "elastic"; Script = "examples\cantilever_mat_compare\elastic\build.txt"; Sec = 240 },
  @{ Name = "mc";      Script = "examples\cantilever_mat_compare\mc\build.txt";      Sec = 280 },
  @{ Name = "hs";      Script = "examples\cantilever_mat_compare\hs\build.txt";      Sec = 320 }
)
$want = @()
if ($env:MATS) { $want = $env:MATS.Split(",") | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ } }
$mats = if ($want.Count -gt 0) { $all | Where-Object { $want -contains $_.Name } } else { $all }

foreach ($m in $mats) {
  $name = $m.Name
  $dir = Join-Path $outRoot $name
  $run = Join-Path $dir "run"
  New-Item -ItemType Directory -Force -Path $run | Out-Null
  $vid = Join-Path $dir ("cantilever_" + $name + "_e2e.mp4")
  Write-Host "==== $name ====" -ForegroundColor Cyan

  $psi = New-Object System.Diagnostics.ProcessStartInfo
  $psi.FileName = $ff
  $psi.Arguments = "-y -f gdigrab -framerate 8 -t $($m.Sec) -i desktop -vf scale=1536:960 -c:v libx264 -preset veryfast -crf 28 -pix_fmt yuv420p -movflags +faststart `"$vid`""
  $psi.UseShellExecute = $false
  $psi.RedirectStandardError = $true
  $psi.RedirectStandardInput = $true
  $psi.CreateNoWindow = $true
  $ffProc = New-Object System.Diagnostics.Process
  $ffProc.StartInfo = $psi
  [void]$ffProc.Start()
  Start-Sleep 2

  $scriptPath = Join-Path $Root $m.Script
  $argList = "--tut-mmc-cantilever `"$run`" --tut-script `"$scriptPath`" --pace 850 --lang zh-CN --exit"
  $app = Start-Process -FilePath $exe -ArgumentList $argList -WorkingDirectory $Root -PassThru
  $null = $app.WaitForExit(900000)
  Write-Host "app exit=$($app.ExitCode)"

  $deadline = [DateTime]::UtcNow.AddSeconds(25)
  while (-not $ffProc.HasExited -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep 1 }
  if (-not $ffProc.HasExited) {
    try { $ffProc.StandardInput.WriteLine("q"); $ffProc.StandardInput.Flush() } catch {}
    if (-not $ffProc.WaitForExit(12000)) { try { $ffProc.Kill() } catch {} }
  }
  $len = if (Test-Path $vid) { (Get-Item $vid).Length } else { 0 }
  Write-Host "ffmpeg exit=$($ffProc.ExitCode) videoBytes=$len"
  $sum = Join-Path $run "summary.json"
  $live = Join-Path $run "demo.live.log"
  if (Test-Path $sum) { Get-Content $sum -Encoding UTF8 }
  elseif (Test-Path $live) { Get-Content $live -Encoding UTF8 | Select-Object -Last 40 }
}
Write-Host "ALL DONE"
