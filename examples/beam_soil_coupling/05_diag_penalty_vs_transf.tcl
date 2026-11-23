# Case 5a: twin beam WITHOUT continuum soil (reference like tests/_tcl_mech_m3b/cantilever)
# L=10, P=10000 tip, A=0.8 I=0.042666667 E=3e10; compare theory + Penalty equalDOF
# Case 5b: same min mesh as case2 but constraints Transformation + test NormDispIncr
#   (documents known Geo2D pitfall risk)

puts "===== CASE5a twin cantilever no soil continuum ====="
wipe
model basic -ndm 2 -ndf 2
node 10 0 0
node 11 0 10
fix 10 1 1
model basic -ndm 2 -ndf 3
node 10000010 0 0
node 10000011 0 10
fix 10000010 0 0 1
geomTransf Linear 1
element elasticBeamColumn 10010001 10000010 10000011 0.8 3e+10 0.042666667 1
model basic -ndm 2 -ndf 2
catch {setNodeDisp 10000010 1 [nodeDisp 10 1] -commit}
catch {setNodeDisp 10000010 2 [nodeDisp 10 2] -commit}
catch {setNodeDisp 10000011 1 [nodeDisp 11 1] -commit}
catch {setNodeDisp 10000011 2 [nodeDisp 11 2] -commit}
equalDOF 10 10000010 1 2
equalDOF 11 10000011 1 2
timeSeries Linear 1
pattern Plain 1 1 { load 11 10000 0 }
wipeAnalysis
system BandGeneral
numberer RCM
constraints Penalty 1.0e12 1.0e12
integrator LoadControl 1
test NormUnbalance 1.0e3 200 0
algorithm Newton
analysis Static
set ok [analyze 1]
puts "ANALYZE_RC_5a=$ok"
set ux [nodeDisp 11 1]
set f [eleResponse 10010001 localForce]
set Mi [lindex $f 2]
set delta_th [expr {10000.0 * 1000.0 / (3.0 * 3.0e10 * 0.042666667)}]
set M_th 100000.0
puts "TIP_UX=$ux DELTA_TH=$delta_th REL_ERR_U=[expr {abs($ux-$delta_th)/$delta_th}]"
puts "M_BASE=$Mi M_TH=$M_th REL_ERR_M=[expr {abs(abs($Mi)-$M_th)/$M_th}]"
puts "LOCALFORCE=$f"
puts "DUX=[expr {abs([nodeDisp 11 1]-[nodeDisp 10000011 1])}]"

puts "===== CASE5b min twin with Transformation+NormDispIncr (legacy pitfall) ====="
wipe
model basic -ndm 2 -ndf 2
set Esoil 3.0e7
set nu 0.3
set Ebeam 3.0e10
set A 0.5
set Izz 0.010416667
set P 1000.0
set H 4.0
set W 4.0
set ny 4
set nx 4
set dx [expr {$W / double($nx)}]
set dy [expr {$H / double($ny)}]
nDMaterial ElasticIsotropic 1 $Esoil $nu 0
proc nid {i j nx} { return [expr {$j*($nx+1) + $i + 1}] }
for {set j 0} {$j <= $ny} {incr j} {
  for {set i 0} {$i <= $nx} {incr i} {
    node [nid $i $j $nx] [expr {$i * $dx}] [expr {$j * $dy}]
  }
}
for {set i 0} {$i <= $nx} {incr i} { fix [nid $i 0 $nx] 1 1 }
for {set j 1} {$j <= $ny} {incr j} { fix [nid $nx $j $nx] 1 0 }
set etag 1
for {set j 0} {$j < $ny} {incr j} {
  for {set i 0} {$i < $nx} {incr i} {
    element SSPquad $etag [nid $i $j $nx] [nid [expr {$i+1}] $j $nx] \
      [nid [expr {$i+1}] [expr {$j+1}] $nx] [nid $i [expr {$j+1}] $nx] 1 PlaneStrain 1.0
    incr etag
  }
}
set STRUCT_BASE 10000000
model basic -ndm 2 -ndf 3
set beamNodes {}
for {set j 0} {$j <= $ny} {incr j} {
  set s [nid 0 $j $nx]
  set tw [expr {$STRUCT_BASE + $s}]
  node $tw 0.0 [expr {$j * $dy}]
  lappend beamNodes $tw
}
fix [lindex $beamNodes 0] 0 0 1
geomTransf Linear 1
set bele [expr {$STRUCT_BASE + 1}]
for {set j 0} {$j < $ny} {incr j} {
  set t1 [expr {$STRUCT_BASE + [nid 0 $j $nx]}]
  set t2 [expr {$STRUCT_BASE + [nid 0 [expr {$j+1}] $nx]}]
  element elasticBeamColumn $bele $t1 $t2 $A $Ebeam $Izz 1
  incr bele
}
model basic -ndm 2 -ndf 2
foreach tw $beamNodes {
  set s [expr {$tw - $STRUCT_BASE}]
  equalDOF $s $tw 1 2
}
set tipSoil [nid 0 $ny $nx]
timeSeries Linear 1
pattern Plain 1 1 { load $tipSoil $P 0.0 }
wipeAnalysis
system BandGeneral
numberer RCM
constraints Transformation
integrator LoadControl 1.0
test NormDispIncr 1.0e-8 100 0
algorithm Newton
analysis Static
set ok [analyze 1]
puts "ANALYZE_RC_5b=$ok"
set maxAbsM 0.0
for {set e [expr {$STRUCT_BASE + 1}]} {$e < $bele} {incr e} {
  set f [eleResponse $e localForce]
  set Mi [lindex $f 2]; set Mj [lindex $f 5]
  puts "BEAM_ELE=$e LOCALFORCE=$f"
  foreach m [list $Mi $Mj] {
    set am [expr {abs($m)}]
    if {$am > $maxAbsM} { set maxAbsM $am }
  }
}
puts "TIP_UX=[nodeDisp $tipSoil 1]"
puts "MAX_ABS_M_5b=$maxAbsM"
puts "CASE=5_diag"
if {$ok == 0 && $maxAbsM > 1.0} {
  puts "VERDICT_5b=Transformation_also_nonzero_M_on_this_mesh"
} elseif {$ok != 0} {
  puts "VERDICT_5b=Transformation_analyze_failed"
} else {
  puts "VERDICT_5b=SUSPECT_moment_near_zero_with_Transformation"
}