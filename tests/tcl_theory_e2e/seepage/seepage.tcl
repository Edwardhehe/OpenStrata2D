wipe
model basic -ndm 2 -ndf 2
node 1 0 0
fix 1 0 1
node 2 1 0
fix 2 0 1
node 3 2 0
fix 3 0 1
node 4 3 0
fix 4 0 1
node 5 4 0
fix 5 0 1
node 6 0 1
fix 6 0 1
node 7 1 1
fix 7 0 1
node 8 2 1
fix 8 0 1
node 9 3 1
fix 9 0 1
node 10 4 1
fix 10 0 1
uniaxialMaterial Elastic 1 5E-05
element twoNodeLink 1 1 2 -mat 1 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 2 5E-05
element twoNodeLink 2 1 6 -mat 2 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 3 5E-05
element twoNodeLink 3 2 3 -mat 3 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 4 0.0001
element twoNodeLink 4 2 7 -mat 4 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 5 5E-05
element twoNodeLink 5 3 4 -mat 5 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 6 0.0001
element twoNodeLink 6 3 8 -mat 6 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 7 5E-05
element twoNodeLink 7 4 5 -mat 7 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 8 0.0001
element twoNodeLink 8 4 9 -mat 8 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 9 5E-05
element twoNodeLink 9 5 10 -mat 9 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 10 5E-05
element twoNodeLink 10 6 7 -mat 10 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 11 5E-05
element twoNodeLink 11 7 8 -mat 11 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 12 5E-05
element twoNodeLink 12 8 9 -mat 12 -dir 1 -orient 1 0 0 0 1 0
uniaxialMaterial Elastic 13 5E-05
element twoNodeLink 13 9 10 -mat 13 -dir 1 -orient 1 0 0 0 1 0
timeSeries Constant 1
pattern Plain 1 1 {
  sp 1 1 10
  sp 5 1 0
  sp 6 1 10
  sp 10 1 0
}
system UmfPack
numberer RCM
constraints Transformation
integrator LoadControl 1.0
test NormDispIncr 0.0001 100 0
algorithm Newton
analysis Static
set ok [analyze 1]
puts "ANALYZE_RC=$ok"
flush stdout
flush stderr
if {$ok != 0} { exit $ok }
set f [open "seepage_head.out" "w"]
foreach n [getNodeTags] {
  puts $f "$n [nodeDisp $n 1]"
}
close $f
puts HEAD_FILE_OK
exit
