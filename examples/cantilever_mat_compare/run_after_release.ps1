$ErrorActionPreference = "Continue"
$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
Set-Location $Root
$exe = Join-Path $Root "src\Geo2D.App\bin\Debug\net8.0-windows\OpenStrata2D.exe"
$outRoot = Join-Path $PSScriptRoot "out"
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
if (-not (Test-Path $exe)) { throw "exe missing: $exe" }

$all = @(
  @{ Name = "elastic"; Script = "examples\cantilever_mat_compare\elastic\build.txt" },
  @{ Name = "mc";      Script = "examples\cantilever_mat_compare\mc\build.txt" }
)
$want = @()
if ($env:MATS) { $want = $env:MATS.Split(",") | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ } }
$mats = if ($want.Count -gt 0) { $all | Where-Object { $want -contains $_.Name } } else { $all }
$pace = if ($env:PACE) { [int]$env:PACE } else { 250 }

foreach ($m in $mats) {
  $name = $m.Name
  $dir = Join-Path $outRoot $name
  $run = Join-Path $dir "run_after_release"
  if (Test-Path $run) { Remove-Item -Recurse -Force $run }
  New-Item -ItemType Directory -Force -Path $run | Out-Null
  Write-Host "==== $name pace=$pace ====" -ForegroundColor Cyan
  $scriptPath = Join-Path $Root $m.Script
  $argList = "--tut-mmc-cantilever `"$run`" --tut-script `"$scriptPath`" --pace $pace --lang zh-CN --exit"
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $app = Start-Process -FilePath $exe -ArgumentList $argList -WorkingDirectory $Root -PassThru
  $null = $app.WaitForExit(900000)
  $sw.Stop()
  Write-Host "app exit=$($app.ExitCode) elapsed_s=$([int]$sw.Elapsed.TotalSeconds)"
  $sum = Join-Path $run "summary.json"
  $live = Join-Path $run "demo.live.log"
  if (Test-Path $sum) {
    Write-Host "summary:"
    Get-Content $sum -Encoding UTF8
  } elseif (Test-Path $live) {
    Write-Host "live tail:"
    Get-Content $live -Encoding UTF8 | Select-Object -Last 30
  } else {
    Write-Host "NO summary/live"
  }
}
Write-Host "ALL DONE"
