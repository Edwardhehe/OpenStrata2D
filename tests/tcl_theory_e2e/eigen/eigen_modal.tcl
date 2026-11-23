wipe
model basic -ndm 2 -ndf 2
nDMaterial ElasticIsotropic 1 30000000 0.3 1800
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
element enhancedQuad 1 1 2 4 3 1 PlaneStrain 1
element enhancedQuad 2 3 4 6 5 1 PlaneStrain 1
element enhancedQuad 3 5 6 8 7 1 PlaneStrain 1
element enhancedQuad 4 7 8 10 9 1 PlaneStrain 1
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
system BandGeneral
numberer RCM
constraints Plain
set numModes 1
set lambda [eigen $numModes]
puts EIGEN_OK
puts "EIGEN_LAMBDA $lambda"
set fe [open "eigen_values.out" w]
set i 1
foreach lam $lambda {
  set omega [expr {sqrt($lam)}]
  set freq [expr {$omega / (2.0 * acos(-1.0))}]
  set period [expr {($freq > 0.0) ? (1.0 / $freq) : 0.0}]
  puts $fe "$i $lam $omega $freq $period"
  incr i
}
close $fe
puts EIGEN_FILE_OK
set fm [open "eigen_modes.out" w]
puts $fm "mode node ux uy"
for {set m 1} {$m <= $numModes} {incr m} {
  foreach n [getNodeTags] {
    set ux [nodeEigenvector $n $m 1]
    set uy [nodeEigenvector $n $m 2]
    puts $fm "$m $n $ux $uy"
  }
}
close $fm
puts MODE_FILE_OK
exit
