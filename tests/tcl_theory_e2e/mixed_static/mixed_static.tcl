wipe
fconfigure stdout -buffering line
fconfigure stderr -buffering line
model basic -ndm 2 -ndf 2
nDMaterial ElasticIsotropic 1 30000000 0.3 1800
nDMaterial HardeningSoil 2 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800
node 1 0 0
node 2 1 0
node 3 0 1
node 4 1 1
node 5 0 2
node 6 1 2
node 7 0 3
node 8 1 3
node 9 0 4
node 10 1 4
element SSPquad 1 1 2 4 3 1 PlaneStrain 1
element SSPquad 2 3 4 6 5 1 PlaneStrain 1
element quad 3 5 6 8 7 1 PlaneStrain 2
element quad 4 7 8 10 9 1 PlaneStrain 2
fix 1 1 1
fix 2 1 1
fix 3 1 0
fix 4 1 0
fix 5 1 0
fix 6 1 0
fix 7 1 0
fix 8 1 0
fix 9 1 0
fix 10 1 0
timeSeries Linear 1
pattern Plain 1 1 {
  load 1 0 -4414.5
  load 2 0 -4414.5
  load 3 0 -8829
  load 4 0 -8829
  load 5 0 -8829
  load 6 0 -8829
  load 7 0 -8829
  load 8 0 -8829
  load 9 0 -4414.5
  load 10 0 -4414.5
}
numberer RCM
system UmfPack
constraints Plain
integrator LoadControl 1
test NormDispIncr 0.0001 100 0
algorithm Newton
analysis Static
set ok [analyze 1]
puts "ANALYZE_RC=$ok"
flush stdout
flush stderr
if {$ok != 0} { exit $ok }
set fp [open "mixed_disp.out" w]
foreach n [getNodeTags] {
  puts $fp "$n [nodeDisp $n 1] [nodeDisp $n 2]"
}
close $fp
puts DISP_FILE_OK
set fs [open "mixed_stress.out" w]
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
set ff [open "mixed_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForce]}]} { continue }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
set fp [open "mixed_plastic.out" w]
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
exit
