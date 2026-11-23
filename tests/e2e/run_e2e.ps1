# OpenStrata2D 端到端 + 鲁棒性测试（Windows PowerShell）。用法：powershell -File tests\e2e\run_e2e.ps1 [-Root <outdir>]
param([string]$Root = (Join-Path $env:TEMP "openstrata2d_test"), [string]$Plots = (Join-Path $env:TEMP "openstrata2d_plots"), [string]$Step1 = (Join-Path $env:TEMP "openstrata2d_step1"))
$ErrorActionPreference = "Continue"
[Console]::OutputEncoding = [Text.Encoding]::UTF8; $env:PYTHONIOENCODING = "utf-8"
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$exe = "$repo\src\Geo2D.App\bin\Release\net8.0-windows\OpenStrata2D.exe"; $py = "$repo\.venv\Scripts\python.exe"; $sc = "$repo\tests\e2e"
$T = "$Root\端到端 测试"; New-Item -ItemType Directory -Force $T, $Plots | Out-Null
$results = New-Object System.Collections.Generic.List[object]
function Run($name, $argline, [int]$timeout = 900) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process $exe -ArgumentList $argline -PassThru
    if (-not $p.WaitForExit($timeout * 1000)) { $p.Kill(); $code = "TIMEOUT" } else { $code = $p.ExitCode }
    [pscustomobject]@{ Name = $name; Exit = $code; Sec = [math]::Round($sw.Elapsed.TotalSeconds, 1) }
}
function Log($f) { if (Test-Path $f) { Get-Content $f -Encoding UTF8 } else { @() } }
function Add($case, $ok, $detail) { $results.Add([pscustomobject]@{ Case = $case; Result = $(if ($ok) { "PASS" } else { "FAIL" }); Detail = $detail }) }
function Crashed($code) { "$code" -eq "-532462766" -or "$code" -eq "TIMEOUT" }
function Crash($lines) { ($lines | Select-String "Unhandled|未处理的异常|NullReference|IndexOutOfRange|InvalidCast|StackTrace|   at Geo2D").Count -eq 0 }

# ---------- 1 端到端：DXF → 面 → 网格 → 结构 → 工况 → 求解
.$py "$sc\make_test_dxf.py" "$T\测试 图层.dxf" | Out-Null
Remove-Item -Recurse -Force "$T\e2e" -ErrorAction SilentlyContinue
$r = Run "e2e" "--new-empty `"$T\e2e`" --dxf-lines `"$T\测试 图层.dxf`" --draw-script `"$sc\e2e_full.txt`" --shot $Plots\geo2d_test_e2e_model.png --log `"$T\e2e.log`" --exit"
$L = Log "$T\e2e.log"
$checks = $L | Select-String "\[draw-check\]"
Add "E2E 建模+剖分+结构+求解（中文/空格路径）" ($r.Exit -eq 0 -and ($checks | Select-String "FAIL").Count -eq 0 -and ($L | Select-String "\[result\]").Count -gt 0) "exit=$($r.Exit) $($r.Sec)s，断言 $($checks.Count) 项全 PASS；$((($L | Select-String '\[result\]') -split '\|')[0])"
# 窗口截图
foreach ($w in "mesh", "struct") { $r = Run "win_$w" "--open `"$T\e2e`" --shot-window $w $Plots\geo2d_test_window_$w.png --exit"; Add "窗口 $w 打开/截图" ($r.Exit -eq 0) "exit=$($r.Exit)" }

# ---------- 2 后处理：全部云图 / 内力图 / 剖面 / 查询 / 塑性区 / 导出
$qs = "Ux", "Uy", "UMag", "Sxx", "Syy", "Txy", "S1", "S3", "SxxTotal", "SyyTotal", "PorePressure"
foreach ($q in $qs) {
    $r = Run "post_$q" "--open `"$T\e2e`" --post --result combo:1 --contour $q --log `"$T\post_$q.log`" --exit"
    $l = Log "$T\post_$q.log"
    Add "后处理云图 $q" ($r.Exit -eq 0 -and (Crash $l)) "exit=$($r.Exit) $((($l | Select-String '\[post\] 云图|\[post\]\[warn\]|\[error\]') | Select -Last 1))"
}
foreach ($dg in "M", "V", "N") {
    $r = Run "diag_$dg" "--open `"$T\e2e`" --post --result combo:1 --contour Uy --diagram $dg --shot $Plots\geo2d_test_post_diagram_$dg.png --log `"$T\diag_$dg.log`" --exit"
    Add "内力图 $dg" ($r.Exit -eq 0) "exit=$($r.Exit)"
}
$r = Run "post_all" "--open `"$T\e2e`" --post --contour S3 --deform auto --plastic --cut 0,-3;30,-3 --query 15,-8 --export --export-png --post-tab 2 --shot $Plots\geo2d_test_post_main.png --shot-window post $Plots\geo2d_test_post_window.png --log `"$T\post_all.log`" --exit"
$l = Log "$T\post_all.log"; $ex = Get-ChildItem "$T\e2e\export" -Name -ErrorAction SilentlyContinue
Add "后处理 剖面/查询/塑性区/导出/PNG" ($r.Exit -eq 0 -and ($ex -contains "results.xlsx") -and ($ex -contains "section.csv") -and ($ex | ? { $_ -like "viewport_*.png" })) "导出：$($ex -join ', ')；$(($l | Select-String '塑性区：') | Select -First 1)"
$v = .$py "$repo\tests\verify_post.py" "$T\e2e" 2>&1; Add "verify_post（E2E 工程）" ($LASTEXITCODE -eq 0) (($v | Select-String "合计") -join " ")

# ---------- 3 存盘关闭重开一致性
$r = Run "reopen" "--open `"$T\e2e`" --log `"$T\reopen.log`" --exit"; $l = Log "$T\reopen.log"
Add "重开工程（点/线/环/构件）" ($r.Exit -eq 0 -and ($l | Select-String "结果|结构|区域").Count -gt 0) "exit=$($r.Exit) $(( $l | Select-String '\[post\] 结果|\[map\]|\[mesh\] 已加载' | Select -First 1))"

# ---------- 3b 施工阶段：地连墙/内支撑/锚杆模板 + 网格组 + K0 + 多阶段基坑（界面脚本 → 求解 → 阶段后处理）
Remove-Item -Recurse -Force "$T\stages" -ErrorAction SilentlyContinue
$r = Run "stages" "--new-empty `"$T\stages`" --draw-script `"$sc\e2e_stages.txt`" --shot $Plots\geo2d_stage_model.png --log `"$T\stages.log`" --exit" 2400
$L = Log "$T\stages.log"; $checks = $L | Select-String "\[draw-check\]"
Add "施工阶段 E2E（墙/支撑/锚杆模板、组钝化、预加力、坑内分区降水 + 测压线，摩尔-库仑 + K0）" ($r.Exit -eq 0 -and ($checks | Select-String "FAIL").Count -eq 0 -and ($L | Select-String "全部 8 个阶段完成").Count -gt 0) "exit=$($r.Exit) $($r.Sec)s，断言 $($checks.Count) 项；$(($L | Select-String '\[stage\] 全部') | Select -First 1)"
$v = .$py "$repo\tests\verify_stages.py" "$T\stages" 2>&1; Add "verify_stages（工程库 ↔ 结果）" ($LASTEXITCODE -eq 0) (($v | Select-String "合计") -join " ")
$r = Run "stage_win" "--open `"$T\stages`" --shot-window stage $Plots\geo2d_stage_window.png --log `"$T\stage_win.log`" --exit"; Add "施工阶段窗口打开/截图" ($r.Exit -eq 0) "exit=$($r.Exit)"
Copy-Item $Plots\geo2d_stage_window.png $Plots\geo2d_water_stage_window.png -ErrorAction SilentlyContinue
# K0 初始应力平衡（存档 10.7）：result.json k0_balance —— 初始阶段残差 < 1e-6·总重、平衡步位移 < 1e-6 m
function K0Check($proj, $label) {
    $j = Get-Content "$proj\results\result.json" -Raw -Encoding UTF8 | ConvertFrom-Json; $kb = $j.k0_balance
    $ok = $kb -and $kb.corrected -and [double]$kb.residual_rel -lt 1e-6 -and [double]$kb.nil_umax_m -lt 1e-6 -and [double]$kb.ratio_dev_median -lt 0.05
    Add "K0 初始应力平衡 $label" $ok ("修正前残差 {0:E2}·W → 初始阶段残差 {1:E1}·W，平衡步 max|u| = {2:E1} m，内部单元 σh/σv 偏差中位数 {3:P2}、p95 {4:P2}" -f [double]$kb.residual_uncorrected_rel, [double]$kb.residual_rel, [double]$kb.nil_umax_m, [double]$kb.ratio_dev_median, [double]$kb.ratio_dev_p95)
}
K0Check "$T\stages" "（施工阶段基坑，非结构四边形）"
# 分区水位：阶段 6（坑内外 −2）/ 阶段 7（坑内 −8、坑底测压线）孔压云图；K0 初始阶段位移/应力云图
foreach ($s in @(@("6", "PorePressure", "water_stage6_pore"), @("7", "PorePressure", "water_stage7_pore"), @("7", "Syy", "water_stage7_syy"), @("0", "UMag", "k0_stages_stage0_umag"), @("0", "Sxx", "k0_stages_stage0_sxx"))) {
    $r = Run "shot_$($s[2])" "--open `"$T\stages`" --post --stage $($s[0]) --contour $($s[1]) --view -1,-17,21,1 --shot $Plots\geo2d_$($s[2]).png --log `"$T\shot_$($s[2]).log`" --exit"
    $l = Log "$T\shot_$($s[2]).log"
    Add "截图 阶段 $($s[0]) 云图 $($s[1])（geo2d_$($s[2]).png）" ($r.Exit -eq 0 -and (Crash $l)) "exit=$($r.Exit) $((($l | Select-String '\[post\] 云图') | Select -Last 1))"
}
foreach ($s in @(@("2", "Ux", "exc1"), @("6", "Ux", "exc3"), @("7", "Uy", "dewater"))) {
    $r = Run "stage_post_$($s[2])" "--open `"$T\stages`" --post --stage $($s[0]) --contour $($s[1]) --deform auto --diagram M --view -1,-17,21,1 --shot $Plots\geo2d_stage_$($s[0])_$($s[2]).png --log `"$T\stage_post_$($s[2]).log`" --exit"
    $l = Log "$T\stage_post_$($s[2]).log"
    Add "阶段后处理 阶段 $($s[0]) 云图 $($s[1]) + 弯矩图" ($r.Exit -eq 0 -and (Crash $l)) "exit=$($r.Exit) $((($l | Select-String '\[post\] 云图') | Select -Last 1))"
}
$r = Run "stage_hist" "--open `"$T\stages`" --post --stage 6 --contour Ux --post-tab 5 --history m1.max_ux --history-export --shot-window post $Plots\geo2d_stage_history.png --log `"$T\stage_hist.log`" --exit"
$hx = Test-Path "$T\stages\export\stage_history.csv"
Add "阶段历史曲线（墙最大水平位移）+ CSV 导出" ($r.Exit -eq 0 -and $hx) "exit=$($r.Exit)；stage_history.csv=$hx"
$r = Run "stage_hist_N" "--open `"$T\stages`" --post --stage 7 --contour Ux --post-tab 5 --history m2.N --shot-window post $Plots\geo2d_stage_history_strut.png --exit"
Add "阶段历史曲线（支撑轴力）" ($r.Exit -eq 0) "exit=$($r.Exit)"
# Drucker-Prager 施工阶段端到端已随该本构删除，不再调用 e2e_dp_stages.txt。
# ---------- 3c DXF 图层用途导入（土体/水位）
Remove-Item -Recurse -Force "$T\dxf_roles" -ErrorAction SilentlyContinue
$r = Run "dxf_roles" "--new-empty `"$T\dxf_roles`" --dxf-sample `"$T\图层用途.dxf`" --dxf `"$T\图层用途.dxf`" --draw-script `"$sc\dxf_roles.txt`" --log `"$T\dxf_roles.log`" --exit"
$l = Log "$T\dxf_roles.log"; $checks = $l | Select-String "\[draw-check\]"
Add "DXF 图层用途导入（SOIL→区域、WATER→水位）+ 求解" ($r.Exit -eq 0 -and ($checks | Select-String "FAIL").Count -eq 0) "exit=$($r.Exit)；$(($l | Select-String '\[dxf\] 生成区域') | Select -First 1)；$((($l | Select-String '\[result\]') -split '\|')[0])"

# ---------- 4 鲁棒性
Remove-Item -Recurse -Force "$Root\rb_*" -ErrorAction SilentlyContinue
$r = Run "empty" "--new-empty $Root\rb_empty --mesh --solve --log $Root\rb_empty.log --exit" 120; $l = Log "$Root\rb_empty.log"
Add "空工程 剖分/求解：报错不崩溃" (-not (Crashed $r.Exit) -and (Crash $l) -and ($l | Select-String "\[error\]").Count -gt 0) "exit=$($r.Exit)；$(($l | Select-String 'RuntimeError|\[error\]') | Select -First 1)"
$r = Run "rb_guard" "--new-empty $Root\rb_guard --draw-script `"$sc\rb_guard.txt`" --log $Root\rb_guard.log --exit" 120
$l = Log "$Root\rb_guard.log"; $checks = $l | Select-String "\[draw-check\]"
Add "批次 A 守卫（土材料/网格组/自动 staged）" ($r.Exit -eq 0 -and ($checks | Select-String "FAIL").Count -eq 0) "exit=$($r.Exit)；$($checks -join ' / ')"
$r = Run "e2e_cde" "--new-empty $Root\rb_cde --draw-script `"$sc\e2e_cde.txt`" --log $Root\rb_cde.log --exit" 120
$l = Log "$Root\rb_cde.log"; $checks = $l | Select-String "\[draw-check\]"
Add "批次 C/D/E（MohrCoulomb / Change Property / 工作步）" ($r.Exit -eq 0 -and ($checks | Select-String "FAIL").Count -eq 0 -and ($l | Select-String "\[error\]").Count -eq 0) "exit=$($r.Exit)；$($checks -join ' / ')"
$r = Run "lines" "--new-empty $Root\rb_lines --draw-script `"$sc\rb_lines_only.txt`" --log $Root\rb_lines.log --exit" 120; $l = Log "$Root\rb_lines.log"
Add "只有开口线 剖分/求解：报错不崩溃" (-not (Crashed $r.Exit) -and (Crash $l)) "exit=$($r.Exit)；$(($l | Select-String 'RuntimeError|\[error\]') | Select -First 1)"
$r = Run "degen" "--new-empty $Root\rb_degen --draw-script `"$sc\rb_degenerate.txt`" --shot $Plots\geo2d_test_degenerate.png --log $Root\rb_degen.log --exit" 120; $l = Log "$Root\rb_degen.log"
Add "退化几何+非法输入" (-not (Crashed $r.Exit) -and (Crash $l)) "exit=$($r.Exit)；$(($l | Select-String 'draw-check') -join ' / ')"
foreach ($lc in "0.2", "0.1", "0.05") {
    $r = Run "fine_$lc" "--new-empty $Root\rb_fine_$lc --draw-script `"$sc\rb_fine.txt`" --lc $lc --mesh --solve --log $Root\rb_fine_$lc.log --exit" 1800; $l = Log "$Root\rb_fine_$lc.log"
    $res = (($l | Select-String "\[result\]" | Select -First 1) -split '\|')[0..1] -join '|'
    Add "细网格 lc=$lc 性能（非结构四边形）" ($r.Exit -eq 0) "$($r.Sec)s；$res"
}
$r = Run "fine_post" "--open $Root\rb_fine_0.05 --post --contour Syy --log $Root\rb_fine_post.log --exit" 600
Add "细网格 lc=0.05 后处理加载+云图" ($r.Exit -eq 0) "$($r.Sec)s"
$r = Run "missing" "--new-empty $Root\rb_missing --draw-script $Root\不存在的脚本.txt --log $Root\rb_missing.log --exit" 120; $l = Log "$Root\rb_missing.log"
Add "命令行参数指向不存在的文件：报错不崩溃" (-not (Crashed $r.Exit) -and ($l | Select-String "不存在").Count -gt 0) "exit=$($r.Exit)；$(($l | Select-String '不存在') | Select -First 1)"
# 旧 step-1 工程迁移（复制后打开，不改原件）
Remove-Item -Recurse -Force "$Root\step1_copy" -ErrorAction SilentlyContinue
if (Test-Path -LiteralPath $Step1) {
    Copy-Item -Recurse $Step1 "$Root\step1_copy"
} else {
    Write-Host "skip step1 copy: $Step1 not found"
}
Get-ChildItem "$Root\step1_copy" -Directory | % {
    $n = $_.Name; $r = Run "s1_$n" "--open $($_.FullName) --mesh --solve --log $Root\step1_$n.log --exit" 600; $l = Log "$Root\step1_$n.log"
    $res = ($l | Select-String "\[result\]" | Select -First 1) -replace '\|.*', ''
    Add "旧工程迁移 step1/$n" ($r.Exit -eq 0 -and $res) "exit=$($r.Exit)；$(($l | Select-String '\[migrate\]' | Select -First 1))；$res"
}
# 多窗口 + 关闭主窗口
$p = Start-Process $exe -ArgumentList "--open `"$T\e2e`" --post --open-windows mesh,struct,post" -PassThru
Start-Sleep 8; $wins = $p.MainWindowHandle -ne 0; $p.CloseMainWindow() | Out-Null
$exited = $p.WaitForExit(15000); if (-not $exited) { $p.Kill() }
Add "同时打开网格/结构/后处理窗口后关闭主窗口：进程退出" $exited "主窗口句柄 $wins，15 s 内退出 = $exited"

$results | Format-Table -AutoSize | Out-String -Width 400 | Set-Content "$Root\e2e_results.txt" -Encoding UTF8
$results | ConvertTo-Json | Set-Content "$Root\e2e_results.json" -Encoding UTF8
"合计 $(($results | ? Result -eq 'PASS').Count)/$($results.Count) 通过"
$results | ? Result -eq "FAIL" | Format-List
