# Case 1: Pure beam control (2D ndf=3 cantilever)
# Confirm elasticBeamColumn + geomTransf Linear OK
# Cantilever L=10m, base fixed, tip horizontal P=1000 N
# Theory: delta = P L^3/(3EI), M_base = P L
# Section: A=0.5, E=3e10, I=0.010416667

wipe
model basic -ndm 2 -ndf 3

set L 10.0
set E 3.0e10
set A 0.5
set Izz 0.010416667
set P 1000.0
set nseg 10
set dy [expr {$L / double($nseg)}]

for {set i 0} {$i <= $nseg} {incr i} {
  set y [expr {$i * $dy}]
  node [expr {$i+1}] 0.0 $y
}
fix 1 1 1 1
geomTransf Linear 1
for {set i 1} {$i <= $nseg} {incr i} {
  element elasticBeamColumn $i $i [expr {$i+1}] $A $E $Izz 1
}

set tip [expr {$nseg+1}]
timeSeries Linear 1
pattern Plain 1 1 {
  load $tip $P 0.0 0.0
}

system BandGeneral
numberer RCM
constraints Plain
integrator LoadControl 1.0
test NormDispIncr 1.0e-10 50 0
algorithm Newton
analysis Static
set ok [analyze 1]
puts "ANALYZE_RC=$ok"

set ux [nodeDisp $tip 1]
set uy [nodeDisp $tip 2]
set rz [nodeDisp $tip 3]
set forces [eleResponse 1 localForce]
set Mi [lindex $forces 2]
set Mj [lindex $forces 5]

set delta_th [expr {$P * $L*$L*$L / (3.0 * $E * $Izz)}]
set M_th [expr {$P * $L}]
set err_u [expr {abs($ux - $delta_th) / abs($delta_th)}]
set err_M [expr {abs(abs($Mi) - $M_th) / abs($M_th)}]

puts "CASE=1_pure_cantilever"
puts "TIP_NODE=$tip"
puts "TIP_UX=$ux"
puts "TIP_UY=$uy"
puts "TIP_RZ=$rz"
puts "ELE1_LOCALFORCE=$forces"
puts "M_BASE_FE=$Mi"
puts "M_TIP_FE=$Mj"
puts "DELTA_THEORY=$delta_th"
puts "M_BASE_THEORY=$M_th"
puts "REL_ERR_UX=$err_u"
puts "REL_ERR_M=$err_M"
if {$err_u < 0.02 && $err_M < 0.05} {
  puts "VERDICT=PASS_beam_OK"
} else {
  puts "VERDICT=FAIL_beam_mismatch"
}