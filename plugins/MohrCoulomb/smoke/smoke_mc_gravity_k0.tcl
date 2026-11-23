# Gravity on a 4m-deep 1m-wide column (nodal body force, same as Geo2D Tcl writers).
# c=20kPa phi=25: deep base should remain elastic under K0-ish vertical stress.
wipe
model basic -ndm 2 -ndf 2
nDMaterial MohrCoulomb 1 20.0 25.0 0.0 30000.0 0.3 18.0
foreach {tag x y} {
  1 0.0 0.0  2 1.0 0.0
  3 1.0 1.0  4 0.0 1.0
  5 1.0 2.0  6 0.0 2.0
  7 1.0 3.0  8 0.0 3.0
  9 1.0 4.0 10 0.0 4.0
} { node $tag $x $y }
element quad 1 1 2 3 4 1.0 PlaneStrain 1
element quad 2 4 3 5 6 1.0 PlaneStrain 1
element quad 3 6 5 7 8 1.0 PlaneStrain 1
element quad 4 8 7 9 10 1.0 PlaneStrain 1
fix 1 1 1
fix 2 1 1
foreach n {4 6 8 10} { fix $n 1 0 }
foreach n {3 5 7 9} { fix $n 1 0 }
# rho=18, g=9.81, area/ele=1 → W=176.58 per ele; 1/4 each node
set g 9.81
set rho 18.0
set W [expr {$rho*$g*1.0}]
set fn [expr {-$W/4.0}]
timeSeries Linear 1
pattern Plain 1 1 {
  # ele1 nodes 1,2,3,4
  load 1 0.0 $fn
  load 2 0.0 $fn
  load 3 0.0 $fn
  load 4 0.0 $fn
  # ele2 nodes 4,3,5,6 — shared get another share
  load 3 0.0 $fn
  load 4 0.0 $fn
  load 5 0.0 $fn
  load 6 0.0 $fn
  load 5 0.0 $fn
  load 6 0.0 $fn
  load 7 0.0 $fn
  load 8 0.0 $fn
  load 7 0.0 $fn
  load 8 0.0 $fn
  load 9 0.0 $fn
  load 10 0.0 $fn
}
system BandSPD
numberer RCM
constraints Transformation
integrator LoadControl 0.25
test NormDispIncr 1.0e-6 50 1
algorithm Newton
analysis Static
set ok [analyze 4]
puts "ANALYZE_RC=$ok"
# Compute MC yield f at each ele mean stress (sxx,syy,txy)
# For vertical column: expect syy ≈ -rho*g*(depth_to_centroid), sxx≈nu/(1-nu)*syy elastic
proc mc_f {sxx syy txy c phiDeg} {
  set phi [expr {$phiDeg*acos(-1.0)/180.0}]
  set mid [expr {0.5*($sxx+$syy)}]
  set r [expr {sqrt(0.25*($sxx-$syy)*($sxx-$syy)+$txy*$txy)}]
  set s1 [expr {$mid+$r}]
  set s3 [expr {$mid-$r}]
  # ignore szz≈nu*(sxx+syy) for rough check; use in-plane principals as bound
  set sp [expr {sin($phi)}]
  set cp [expr {cos($phi)}]
  return [expr {0.5*($s1-$s3)+0.5*($s1+$s3)*$sp - $c*$cp}]
}
for {set e 1} {$e <= 4} {incr e} {
  set s [eleResponse $e stresses]
  # 4 gauss * 3 comps
  set sxx [lindex $s 0]
  set syy [lindex $s 1]
  set txy [lindex $s 2]
  set f [mc_f $sxx $syy $txy 20.0 25.0]
  puts "ELE_$e syy=$syy f_approx=$f"
}
puts "DISP_TOP=[nodeDisp 9 1],[nodeDisp 9 2]"
puts DONE
exit