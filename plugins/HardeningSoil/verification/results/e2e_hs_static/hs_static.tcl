wipe
fconfigure stdout -buffering line
fconfigure stderr -buffering line
model basic -ndm 2 -ndf 2
nDMaterial HardeningSoil 100000 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 30901.5 61803 30901.5 0
nDMaterial HardeningSoil 100001 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 22072.5 44145 22072.5 0
nDMaterial HardeningSoil 100002 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 13243.5 26487 13243.5 0
nDMaterial HardeningSoil 100003 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 4414.5 8829 4414.5 0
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
element quad 1 1 2 4 3 1 PlaneStrain 100000
element quad 2 3 4 6 5 1 PlaneStrain 100001
element quad 3 5 6 8 7 1 PlaneStrain 100002
element quad 4 7 8 10 9 1 PlaneStrain 100003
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
timeSeries Constant 1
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
constraints Transformation
integrator LoadControl 1.0
test NormUnbalance 1.0e6 2 1
algorithm Linear
analysis Static
set ok [analyze 1]
puts {K0_AFTER_LINEAR}
flush stdout
if {$ok != 0} {
  catch {revertToLastCommit}
  puts {K0_RETRY ModifiedNewton}
  flush stdout
  test NormUnbalance 2.0e6 40 1
  algorithm ModifiedNewton -initial
  set ok [analyze 1]
}
if {$ok == 0} {
  loadConst -time 0.0
  puts {K0_EQUILIBRATED_LOADCONST}
} else {
  puts {K0_FAILED}
}
flush stdout
puts ANALYZE_RC=$ok
flush stdout
set fp [open "hs_disp.out" w]
foreach n [getNodeTags] {
  puts $fp "$n [nodeDisp $n 1] [nodeDisp $n 2]"
}
close $fp
puts DISP_FILE_OK
set fs [open "hs_stress.out" w]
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
set ff [open "hs_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForces]}]} {
    if {[catch {set f [eleResponse $e localForce]}]} {
      if {[catch {set f [localForce $e]}]} {
        if {[catch {set f [eleResponse $e forces]}]} { continue }
      }
    }
  }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
exit
