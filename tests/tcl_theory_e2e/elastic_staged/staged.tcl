wipe
model basic -ndm 2 -ndf 2
puts "GEOSTATIC gravity fallback=material"
nDMaterial ElasticIsotropic 1 30000000 0.3 1800
timeSeries Linear 1
puts "STAGE_BEGIN=0:\u521d\u59cb"
node 1 0 0
fix 1 1 1
node 2 1 0
fix 2 1 1
node 4 1 1
fix 4 1 0
node 3 0 1
fix 3 1 0
element SSPquad 1 1 2 4 3 1 PlaneStrain 1 0 -17658
node 6 1 2
fix 6 1 0
node 5 0 2
fix 5 1 0
element SSPquad 2 3 4 6 5 1 PlaneStrain 1 0 -17658
node 8 1 3
fix 8 1 0
node 7 0 3
fix 7 1 0
element SSPquad 3 5 6 8 7 1 PlaneStrain 1 0 -17658
node 10 1 4
fix 10 1 0
node 9 0 4
fix 9 1 0
element SSPquad 4 7 8 10 9 1 PlaneStrain 1 0 -17658
setTime 0.0
system BandGeneral
numberer RCM
constraints Plain
pattern Plain 1 1 {
}
integrator LoadControl 1
test NormDispIncr 0.0001 100 0
algorithm Newton
analysis Static
set ok [analyze 1]
if {$ok != 0} { puts "ANALYZE_FAILED=$ok" }
if {$ok != 0} { puts "ANALYZE_FAIL test=NormDispIncr tol=0.0001 iter=100 rc=$ok" }
puts "ANALYZE_RC=$ok"
flush stdout
flush stderr
if {$ok != 0} { exit $ok }
set fp [open "stage_0_disp.out" w]
foreach n [getNodeTags] {
  set _ux [nodeDisp $n 1]
  set _uy [nodeDisp $n 2]
  puts $fp "$n $_ux $_uy"
}
close $fp
set fs [open "stage_0_stress.out" w]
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
set ff [open "stage_0_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForce]}]} { continue }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
set fp [open "stage_0_plastic.out" w]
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
foreach n [getNodeTags] { set _geoUx($n) [nodeDisp $n 1]; set _geoUy($n) [nodeDisp $n 2] }
puts {GRAVITY_DISP_BASELINE}
puts STAGE_END=0
puts "STAGE_BEGIN=1:\u540e\u7eed"
remove loadPattern 1
timeSeries Constant 2201
pattern Plain 2 2201 {
}
setTime 1
timeSeries Path 2301 -time 1 2 1.0e12 -values 0.0 1.0 1.0
pattern Plain 3 2301 {
puts {[staged] ext load delta applied}
}
wipeAnalysis
system BandGeneral
numberer RCM
constraints Plain
integrator LoadControl 1
test NormDispIncr 0.0001 100 0
algorithm Newton
analysis Static
set ok [analyze 1]
if {$ok != 0} { puts "ANALYZE_FAILED=$ok" }
if {$ok != 0} { puts "ANALYZE_FAIL test=NormDispIncr tol=0.0001 iter=100 rc=$ok" }
puts "ANALYZE_RC=$ok"
flush stdout
flush stderr
if {$ok != 0} { exit $ok }
set fp [open "stage_1_disp.out" w]
foreach n [getNodeTags] {
  set _ux [expr {[info exists _geoUx($n)] ? [nodeDisp $n 1] - $_geoUx($n) : [nodeDisp $n 1]}]
  set _uy [expr {[info exists _geoUy($n)] ? [nodeDisp $n 2] - $_geoUy($n) : [nodeDisp $n 2]}]
  puts $fp "$n $_ux $_uy"
}
close $fp
set fs [open "stage_1_stress.out" w]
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
set ff [open "stage_1_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForce]}]} { continue }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
set fp [open "stage_1_plastic.out" w]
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
puts STAGE_END=1
reactions
set rx 0.0
set ry 0.0
set sx 0.0
set sy 0.0
set maxDef 0.0
set _supports [dict create]
foreach n [lsort -integer -unique [getFixedNodes]] {
  foreach d [getFixedDOFs $n] {
    if {$d ni {1 2}} continue
    dict set _supports [list $n $d] 1
    foreach slave [getConstrainedNodes $n] {
      if {$d in [getConstrainedDOFs $slave $n $d]} {
        dict set _supports [list $slave $d] 1
      }
    }
  }
}
foreach nd [dict keys $_supports] {
  lassign $nd n d
  if {$d == 1} {set rx [expr {$rx + [nodeReaction $n 1]}]}
  if {$d == 2} {set ry [expr {$ry + [nodeReaction $n 2]}]}
}
puts "SUPPORT_REACTIONS $rx $ry $sx $sy $maxDef"
puts STAGED_OK
exit 0
