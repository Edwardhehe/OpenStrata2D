wipe
model basic -ndm 2 -ndf 2
nDMaterial HardeningSoil 1 20000 16000 60000 0.65 0.1 34 0 0.2 100 0.4408 0.9 60000 0.0 0.0 1e-4 25000 0.0 100 100 100 0.0
node 1 0.0 0.0
node 2 1.0 0.0
node 3 1.0 1.0
node 4 0.0 1.0
element quad 1 1 2 3 4 1.0 PlaneStrain 1
fix 1 1 1
fix 2 0 1
fix 4 1 0
set fp [open "fe_cd_attempt.csv" w]
puts $fp "step,uy,ux3,sig_s,q"
system UmfPack
numberer RCM
constraints Penalty 1.0e14 1.0e14
test NormDispIncr 1.0e-6 40 0
algorithm Newton
integrator LoadControl 1.0
analysis Static
timeSeries Constant 1
# axial compression under PlaneStrain with free lateral (node2/3 x free except fix pattern)
set nax 20
for {set i 1} {$i <= $nax} {incr i} {
  set uy [expr {-0.002 * $i / double($nax)}]
  remove loadPattern 1
  pattern Plain 1 1 {
    sp 3 2 $uy
    sp 4 2 $uy
  }
  set ok [analyze 1]
  if {$ok != 0} { test FixedNumIter 10; set ok [analyze 1]; test NormDispIncr 1.0e-6 40 0 }
  set s [eleResponse 1 stresses]
  set sxx [lindex $s 0]; set syy [lindex $s 1]
  set q [expr {$syy - $sxx}]
  puts $fp "$i,[nodeDisp 3 2],[nodeDisp 3 1],$syy,$q"
  puts "STEP $i ok=$ok q=$q"
}
close $fp
puts DONE
exit
