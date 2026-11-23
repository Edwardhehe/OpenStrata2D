# Case 3: Vertical wall embedded in rectangular soil (retaining-like)
# soil ndf=2 + left vertical beam twins + equalDOF 1 2 + Penalty
# tip horizontal P + surface surcharge q

wipe
model basic -ndm 2 -ndf 2

set Esoil 5.0e7
set nu 0.3
set Ebeam 3.0e10
set A 0.6
set Izz 0.018
set H 8.0
set W 12.0
set ny 8
set nx 6
set dx [expr {$W / double($nx)}]
set dy [expr {$H / double($ny)}]
set Ptop 5000.0
set q 10000.0

nDMaterial ElasticIsotropic 1 $Esoil $nu 0
proc nid {i j nx} { return [expr {$j*($nx+1) + $i + 1}] }

for {set j 0} {$j <= $ny} {incr j} {
  for {set i 0} {$i <= $nx} {incr i} {
    node [nid $i $j $nx] [expr {$i*$dx}] [expr {$j*$dy}]
  }
}
for {set i 0} {$i <= $nx} {incr i} {
  fix [nid $i 0 $nx] 1 1
}
for {set j 1} {$j <= $ny} {incr j} {
  fix [nid $nx $j $nx] 1 0
}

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
  node $tw 0.0 [expr {$j*$dy}]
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
  if {[lsearch -exact [getNodeTags] $s] >= 0 && [lsearch -exact [getNodeTags] $tw] >= 0} {
    catch {setNodeDisp $tw 1 [nodeDisp $s 1] -commit}
    catch {setNodeDisp $tw 2 [nodeDisp $s 2] -commit}
    equalDOF $s $tw 1 2
  }
}

set tipSoil [nid 0 $ny $nx]
set tipTwin [expr {$STRUCT_BASE + $tipSoil}]
timeSeries Linear 1
pattern Plain 1 1 {
  load $tipSoil $Ptop 0.0
  for {set i 0} {$i <= $nx} {incr i} {
    set n [nid $i $ny $nx]
    set wshare $dx
    if {$i == 0 || $i == $nx} { set wshare [expr {$dx/2.0}] }
    load $n 0.0 [expr {-$q * $wshare}]
  }
}

wipeAnalysis
system BandGeneral
numberer RCM
constraints Penalty 1.0e12 1.0e12
integrator LoadControl 1.0
test NormUnbalance 1.0e3 200 0
algorithm Newton
analysis Static
set ok [analyze 1]
if {$ok != 0} {
  test NormUnbalance 1.0e4 200 0
  algorithm ModifiedNewton
  set ok [analyze 1]
}
puts "ANALYZE_RC=$ok"
puts "CASE=3_wall_in_soil"

set maxDiffUx 0.0
set maxDiffUy 0.0
foreach tw $beamNodes {
  set s [expr {$tw - $STRUCT_BASE}]
  set dux [expr {abs([nodeDisp $s 1]-[nodeDisp $tw 1])}]
  set duy [expr {abs([nodeDisp $s 2]-[nodeDisp $tw 2])}]
  if {$dux > $maxDiffUx} { set maxDiffUx $dux }
  if {$duy > $maxDiffUy} { set maxDiffUy $duy }
  puts "PAIR soil=$s twin=$tw ux=[nodeDisp $s 1] uy=[nodeDisp $s 2] rz_t=[nodeDisp $tw 3] dux=$dux duy=$duy"
}
puts "MAX_DUX_SOIL_TWIN=$maxDiffUx"
puts "MAX_DUY_SOIL_TWIN=$maxDiffUy"
puts "WALL_TOP_UX=[nodeDisp $tipSoil 1]"
puts "WALL_TOP_UY=[nodeDisp $tipSoil 2]"
puts "WALL_TOP_RZ=[nodeDisp $tipTwin 3]"

set maxAbsM 0.0
set baseEle [expr {$STRUCT_BASE + 1}]
set baseF [eleResponse $baseEle localForce]
puts "BASE_ELE=$baseEle LOCALFORCE=$baseF"
for {set e $baseEle} {$e < $bele} {incr e} {
  set f [eleResponse $e localForce]
  set Mi [lindex $f 2]; set Mj [lindex $f 5]
  puts "BEAM_ELE=$e Mi=$Mi Mj=$Mj"
  foreach m [list $Mi $Mj] {
    set am [expr {abs($m)}]
    if {$am > $maxAbsM} { set maxAbsM $am }
  }
}
puts "MAX_ABS_M=$maxAbsM"
set M_cant [expr {$Ptop * $H}]
puts "M_CANTILEVER_REF_PtopH=$M_cant"
puts "M_RATIO_TO_CANT=[expr {$maxAbsM / ($M_cant + 1e-30)}]"

set topUx [nodeDisp $tipSoil 1]
if {$ok == 0 && $maxDiffUx < 1.0e-7 && $maxDiffUy < 1.0e-7 && $maxAbsM > 1.0 && $topUx > 0} {
  puts "VERDICT=PASS_wall_coupling_reasonable"
} elseif {$ok == 0 && $maxAbsM < 1.0} {
  puts "VERDICT=SUSPECT_moment_near_zero"
} elseif {$ok == 0 && ($maxDiffUx >= 1.0e-7 || $maxDiffUy >= 1.0e-7)} {
  puts "VERDICT=FAIL_equalDOF_mismatch"
} else {
  puts "VERDICT=CHECK_ANALYZE_OR_VALUES"
}