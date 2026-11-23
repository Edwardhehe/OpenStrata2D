# OpenStrata2D 数值回归：用当前程序重算既有工程，再核对结果 JSON。
# 用法：powershell -File tests\run_regress.ps1 -Step2 <含 project.db 的工程目录> [-Out <outdir>]
param([string]$Step2 = "", [string]$Out = (Join-Path $env:TEMP "openstrata2d_regress"))
if (-not $Step2) { Write-Error "请用 -Step2 指定含 project.db 的回归工程目录"; exit 1 }
$ErrorActionPreference = "Continue"
[Console]::OutputEncoding = [Text.Encoding]::UTF8; $env:PYTHONIOENCODING = "utf-8"
$repo = Split-Path -Parent $PSScriptRoot
$exe = "$repo\src\Geo2D.App\bin\Release\net8.0-windows\OpenStrata2D.exe"; $py = "$repo\.venv\Scripts\python.exe"
$sum = New-Object System.Collections.Generic.List[string]
function App($argline, [int]$timeout = 900) {
    $p = Start-Process $exe -ArgumentList $argline -PassThru
    if (-not $p.WaitForExit($timeout * 1000)) { $p.Kill(); return "TIMEOUT" }; return $p.ExitCode
}
$projs = Get-ChildItem $Step2 -Directory | Where-Object { Test-Path "$($_.FullName)\project.db" }
foreach ($d in $projs) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $code = App "--open `"$($d.FullName)`" --solve --log `"$Out\regress_solve_$($d.Name).log`" --exit"
    $res = (Get-Content "$Out\regress_solve_$($d.Name).log" -Encoding UTF8 -ErrorAction SilentlyContinue | Select-String "\[result\]" | Select-Object -First 1)
    $sum.Add("solve $($d.Name): exit=$code $([math]::Round($sw.Elapsed.TotalSeconds, 1))s $res")
}
foreach ($n in "struct_cantilever", "struct_excavation", "strip_dp", "strip_dp_el", "strip") {
    $code = App "--open `"$Step2\$n`" --post --export --log `"$Out\regress_post_$n.log`" --exit"; $sum.Add("post-export $n exit=$code")
}
.$py "$repo\tests\bench_struct.py" $Step2 *> "$Out\regress_bench_struct.txt"; $sum.Add("bench_struct exit=$LASTEXITCODE PASS=$((Get-Content "$Out\regress_bench_struct.txt" -Encoding UTF8 | Select-String '\[PASS\]').Count) FAIL=$((Get-Content "$Out\regress_bench_struct.txt" -Encoding UTF8 | Select-String '\[FAIL\]').Count)")
.$py "$repo\tests\check_step2.py" $Step2 *> "$Out\regress_check_step2.txt"; $sum.Add("check_step2 exit=$LASTEXITCODE")
.$py "$repo\tests\check_strip.py" "$Step2\strip" *> "$Out\regress_check_strip.txt"; $sum.Add("check_strip exit=$LASTEXITCODE")
foreach ($n in "struct_cantilever", "struct_excavation", "strip_dp", "strip_dp_el", "strip") {
    $v = .$py "$repo\tests\verify_post.py" "$Step2\$n" 2>&1; $v | Out-File -Encoding utf8 "$Out\regress_verify_post_$n.txt"
    $sum.Add("verify_post $n exit=$LASTEXITCODE " + (($v | Select-String "合计") -join " "))
}
$sum | Out-File -Encoding utf8 "$Out\regress_summary.txt"; $sum
