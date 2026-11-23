wipe
fconfigure stdout -buffering line
fconfigure stderr -buffering line
model basic -ndm 2 -ndf 2
puts "GEOSTATIC k0 fallback="
nDMaterial HardeningSoil 1 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800
nDMaterial HardeningSoil 100000 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 30901.5 61803 30901.5 0
nDMaterial HardeningSoil 100001 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 22072.5 44145 22072.5 0
nDMaterial HardeningSoil 100002 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 13243.5 26487 13243.5 0
nDMaterial HardeningSoil 100003 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 4414.5 8829 4414.5 0
timeSeries Constant 1
proc geo2d_topo_clear {} {
  global _relx _rely
  unset -nocomplain _relx _rely
  array set _relx {}
  array set _rely {}
}
proc geo2d_topo_capture {etags factor {label TOPO_CAPTURE}} {
  global _relx _rely
  if {![array exists _relx]} { array set _relx {} }
  if {![array exists _rely]} { array set _rely {} }
  foreach e $etags {
    if {[lsearch -exact [getEleTags] $e] < 0} { continue }
    if {[catch {set _fr [eleForce $e]}]} { continue }
    set nodes {}
    if {[catch {set nodes [eleNodes $e]}]} { continue }
    set _np [llength $_fr]
    set k 0
    foreach n $nodes {
      set ix [expr {2*$k}]
      set iy [expr {$ix+1}]
      if {$_np > $iy} {
        set _relx($n) [expr {([info exists _relx($n)] ? $_relx($n) : 0.0) + $factor * [lindex $_fr $ix]}]
        set _rely($n) [expr {([info exists _rely($n)] ? $_rely($n) : 0.0) + $factor * [lindex $_fr $iy]}]
      }
      incr k
    }
  }
  set sy 0.0
  foreach n [array names _rely] { set sy [expr {$sy + $_rely($n)}] }
  puts "$label factor=$factor eles=[llength $etags] sumFy=$sy"
  flush stdout
}
proc geo2d_topo_ramp {seriesTag patTag} {
  global _relx _rely
  catch {remove loadPattern $patTag}
  catch {remove timeSeries $seriesTag}
  timeSeries Path $seriesTag -time 0.0 1.0 1.0e12 -values 1.0 0.0 0.0
  set nload 0
  set sy 0.0
  pattern Plain $patTag $seriesTag {
    foreach n [array names _relx] {
      if {[lsearch -exact [getNodeTags] $n] < 0} { continue }
      set bx [expr {-1.0 * $_relx($n)}]
      set by [expr {-1.0 * $_rely($n)}]
      if {abs($bx) > 1e-12 || abs($by) > 1e-12} {
        load $n $bx $by
        incr nload
        set sy [expr {$sy + $by}]
      }
    }
  }
  puts "TOPO_RESIDUAL_RAMP pat=$patTag nload=$nload appliedSumFy=$sy"
  flush stdout
}
proc geo2d_topo_drop {patTag seriesTag} {
  catch {remove loadPattern $patTag}
  catch {remove timeSeries $seriesTag}
  puts "TOPO_RAMP_REMOVED pat=$patTag"
  flush stdout
}
puts "STAGE_SOLVE=0:初始 test=NormDispIncr tol=0.0001 iter=100"
node 1 0 0
fix 1 1 1
node 2 1 0
fix 2 1 1
node 4 1 1
fix 4 1 0
node 3 0 1
fix 3 1 0
element quad 1 1 2 4 3 1 PlaneStrain 100000 0.0 0.0 0 -17658
node 6 1 2
fix 6 1 0
node 5 0 2
fix 5 1 0
element quad 2 3 4 6 5 1 PlaneStrain 100001 0.0 0.0 0 -17658
node 8 1 3
fix 8 1 0
node 7 0 3
fix 7 1 0
element quad 3 5 6 8 7 1 PlaneStrain 100002 0.0 0.0 0 -17658
node 10 1 4
fix 10 1 0
node 9 0 4
fix 9 1 0
element quad 4 7 8 10 9 1 PlaneStrain 100003 0.0 0.0 0 -17658
pattern Plain 1 1 {
}
wipeAnalysis
system UmfPack
numberer RCM
constraints Transformation
integrator LoadControl 1.0
test NormDispIncr 0.0001 100 0
algorithm Newton
analysis Static
set ok [analyze 1]
puts {K0_AFTER_NEWTON}
if {$ok != 0} { puts "ANALYZE_FAIL test=NormDispIncr tol=0.0001 iter=100 rc=$ok" }
puts "ANALYZE_RC=$ok"
flush stdout
flush stderr
if {$ok != 0} { exit $ok }
loadConst -time 0.0
puts {K0_EQUILIBRATED_LOADCONST}
flush stdout
puts "STAGE_BEGIN=0:初始"
foreach e [getEleTags] { if {![catch {set _tf [eleForce $e]}]} { set _k0f($e) $_tf } }
set fp [open "hs_stage_0_disp.out" w]
foreach n [getNodeTags] { puts $fp "$n 0.0 0.0" }
close $fp
puts DISP_FILE_OK
set fs [open "hs_stage_0_stress.out" w]
puts $fs "1 -30901.5 -61803 -0"
puts $fs "2 -22072.5 -44145 -0"
puts $fs "3 -13243.5 -26487 -0"
puts $fs "4 -4414.5 -8829 -0"
close $fs
puts STRESS_FILE_OK
reset
puts {K0_PRESCRIBED}
set ff [open "hs_stage_0_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForce]}]} { continue }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
set fp [open "hs_stage_0_plastic.out" w]
foreach e [getEleTags] {
  if {[catch {set s [eleResponse $e stresses]}]} { continue }
  set ng [expr {[llength $s] / 3}]
  if {$ng < 1} { continue }
  for {set g 1} {$g <= $ng} {incr g} {
    set i0 [expr {3*($g-1)}]
    set sxx [lindex $s $i0]
    set syy [lindex $s [expr {$i0+1}]]
    set sxy [lindex $s [expr {$i0+2}]]
    set I1 0.0; set ns 0.0
    if {![catch {set st [eleResponse $e material $g state]}]} {
      if {[llength $st] >= 2} {
        set I1 [lindex $st 0]
        set ns [lindex $st 1]
      }
    }
    puts $fp "$e $g $sxx $syy $sxy $I1 $ns"
  }
}
close $fp
puts PLASTIC_FILE_OK
puts "STAGE_END=0"
puts "STAGE_SOLVE=1:超载 test=NormDispIncr tol=0.0001 iter=100"
loadConst -time 0.0
catch {remove timeSeries 2}
timeSeries Linear 2
pattern Plain 2 2 {
  load 9 0 -10000
  load 10 0 -10000
}
wipeAnalysis
system UmfPack
numberer RCM
constraints Transformation
test NormDispIncr 0.0001 100 0
algorithm Newton
analysis Static
set _geo2d_n 8
set _geo2d_dLam [expr {1.0 / $_geo2d_n}]
set _geo2d_pref $_geo2d_dLam
set _geo2d_remain 1.0
set _geo2d_minLam [expr {$_geo2d_pref / 64.0}]
set ok 0
while {$_geo2d_remain > 1.0e-12} {
  if {$_geo2d_dLam > $_geo2d_remain} { set _geo2d_dLam $_geo2d_remain }
  integrator LoadControl $_geo2d_dLam
  set ok [analyze 1]
  if {$ok == 0} {
    set _geo2d_remain [expr {$_geo2d_remain - $_geo2d_dLam}]
    set _try [expr {$_geo2d_dLam * 2.0}]
    if {$_try <= $_geo2d_remain && $_try <= $_geo2d_pref + 1.0e-16} { set _geo2d_dLam $_try }
  } else {
    set _geo2d_dLam [expr {$_geo2d_dLam * 0.5}]
    puts "ANALYZE_SUBDIVIDE_CUT dLam=$_geo2d_dLam remain=$_geo2d_remain rc=$ok"
    if {$_geo2d_dLam < $_geo2d_minLam} { break }
    set ok 0
  }
  flush stdout
}
if {$_geo2d_remain > 1.0e-12 && $ok == 0} { set ok -3 }
if {$ok != 0} { puts "ANALYZE_FAIL test=NormDispIncr tol=0.0001 iter=100 rc=$ok" }
puts "ANALYZE_RC=$ok"
flush stdout
flush stderr
if {$ok != 0} { exit $ok }
puts "STAGE_BEGIN=1:超载"
set fp [open "hs_stage_1_disp.out" w]
foreach n [getNodeTags] {
  set _ux [nodeDisp $n 1]
  set _uy [nodeDisp $n 2]
  puts $fp "$n $_ux $_uy"
}
close $fp
puts DISP_FILE_OK
set fs [open "hs_stage_1_stress.out" w]
foreach e [getEleTags] {
  if {[catch {set s [eleResponse $e stresses]}]} { continue }
  if {[llength $s] >= 3} {
    set n [expr {[llength $s] / 3}]
    set sxx 0.0; set syy 0.0; set sxy 0.0
    for {set i 0} {$i < $n} {incr i} {
      set sxx [expr {$sxx + [lindex $s [expr {3*$i}]]}]
      set syy [expr {$syy + [lindex $s [expr {3*$i+1}]]}]
      set sxy [expr {$sxy + [lindex $s [expr {3*$i+2}]]}]
    }
    puts $fs "$e [expr {$sxx/$n}] [expr {$syy/$n}] [expr {$sxy/$n}]"
  }
}
close $fs
puts STRESS_FILE_OK
set ff [open "hs_stage_1_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForce]}]} { continue }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
set fp [open "hs_stage_1_plastic.out" w]
foreach e [getEleTags] {
  if {[catch {set s [eleResponse $e stresses]}]} { continue }
  set ng [expr {[llength $s] / 3}]
  if {$ng < 1} { continue }
  for {set g 1} {$g <= $ng} {incr g} {
    set i0 [expr {3*($g-1)}]
    set sxx [lindex $s $i0]
    set syy [lindex $s [expr {$i0+1}]]
    set sxy [lindex $s [expr {$i0+2}]]
    set I1 0.0; set ns 0.0
    if {![catch {set st [eleResponse $e material $g state]}]} {
      if {[llength $st] >= 2} {
        set I1 [lindex $st 0]
        set ns [lindex $st 1]
      }
    }
    puts $fp "$e $g $sxx $syy $sxy $I1 $ns"
  }
}
close $fp
puts PLASTIC_FILE_OK
puts "STAGE_END=1"
puts STAGED_OK
exit 0
