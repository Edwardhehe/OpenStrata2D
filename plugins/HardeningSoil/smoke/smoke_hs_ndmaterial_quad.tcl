wipe
model basic -ndm 2 -ndf 2
# Soft clay-ish HS props (kPa, m)
nDMaterial HardeningSoil 1 30000 30000 90000 0.5 5.0 25.0 0.0 0.2 100.0 0.5 0.9 90000 0.0 0.0 1e-4 37500.0 18.0
node 1 0.0 0.0
node 2 1.0 0.0
node 3 1.0 1.0
node 4 0.0 1.0
element quad 1 1 2 3 4 1.0 PlaneStrain 1
fix 1 1 1
fix 2 0 1
fix 4 1 0
# displacement-controlled vertical compression at top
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
puts "DISP_2=[nodeDisp 2 1],[nodeDisp 2 2]"
set s [eleResponse 1 stresses]
puts "STRESS=$s"
puts DONE
exit