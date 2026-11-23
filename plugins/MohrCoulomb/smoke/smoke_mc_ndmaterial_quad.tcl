wipe
model basic -ndm 2 -ndf 2
# MohrCoulomb: c=20 kPa, phi=25, psi=0, E=30 MPa, nu=0.3, rho=18
nDMaterial MohrCoulomb 1 20.0 25.0 0.0 30000.0 0.3 18.0
node 1 0.0 0.0
node 2 1.0 0.0
node 3 1.0 1.0
node 4 0.0 1.0
element quad 1 1 2 3 4 1.0 PlaneStrain 1
fix 1 1 1
fix 2 0 1
fix 4 1 0
timeSeries Linear 1
pattern Plain 1 1 {
  sp 3 2 -0.001
  sp 4 2 -0.001
}
system BandSPD
numberer RCM
constraints Transformation
integrator LoadControl 0.1
test NormDispIncr 1.0e-8 50 0
algorithm Newton
analysis Static
set ok [analyze 10]
puts "ANALYZE_RC=$ok"
puts "DISP_3=[nodeDisp 3 1],[nodeDisp 3 2]"
set s [eleResponse 1 stresses]
puts "STRESS=$s"
puts DONE
exit