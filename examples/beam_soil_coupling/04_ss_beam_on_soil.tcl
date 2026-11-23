# Case 4: Horizontal beam on soft soil strip (Geo2D twin style)
# SS-like beam on top edge; midspan vertical load; expect |uy| < pure SS beam

wipe
model basic -ndm 2 -ndf 2

set Esoil 2.0e7
set nu 0.3
set Ebeam 3.0e10
set A 0.3
set Izz 0.00225
set L 8.0
set H 3.0
set nx 8
set ny 3
set dx [expr {$L / double($nx)}]
set dy [expr {$H / double($ny)}]
set P 20000.0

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
  fix [nid 0 $j $nx] 1 0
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
for {set i 0} {$i <= $nx} {incr i} {
  set s [nid $i $ny $nx]
  set tw [expr {$STRUCT_BASE + $s}]
  node $tw [expr {$i*$dx}] $H
  lappend beamNodes $tw
}
geomTransf Linear 1
set bele [expr {$STRUCT_BASE + 1}]
for {set i 0} {$i < $nx} {incr i} {
  set t1 [expr {$STRUCT_BASE + [nid $i $ny $nx]}]
  set t2 [expr {$STRUCT_BASE + [nid [expr {$i+1}] $ny $nx]}]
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

set midI [expr {$nx / 2}]
set midSoil [nid $midI $ny $nx]
set midTwin [expr {$STRUCT_BASE + $midSoil}]
timeSeries Linear 1
pattern Plain 1 1 {
  load $midSoil 0.0 [expr {-$P}]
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
puts "CASE=4_ss_beam_on_soil"

set maxDiffUx 0.0
set maxDiffUy 0.0
foreach tw $beamNodes {
  set s [expr {$tw - $STRUCT_BASE}]
  set dux [expr {abs([nodeDisp $s 1]-[nodeDisp $tw 1])}]
  set duy [expr {abs([nodeDisp $s 2]-[nodeDisp $tw 2])}]
  if {$dux > $maxDiffUx} { set maxDiffUx $dux }
  if {$duy > $maxDiffUy} { set maxDiffUy $duy }
}
puts "MAX_DUX_SOIL_TWIN=$maxDiffUx"
puts "MAX_DUY_SOIL_TWIN=$maxDiffUy"
set uy [nodeDisp $midSoil 2]
puts "MID_UY_SOIL=$uy"
puts "MID_UY_TWIN=[nodeDisp $midTwin 2]"
puts "MID_RZ_TWIN=[nodeDisp $midTwin 3]"

set maxAbsM 0.0
for {set e [expr {$STRUCT_BASE + 1}]} {$e < $bele} {incr e} {
  set f [eleResponse $e localForce]
  set Mi [lindex $f 2]; set Mj [lindex $f 5]
  puts "BEAM_ELE=$e Mi=$Mi Mj=$Mj"
  foreach m [list $Mi $Mj] {
    set am [expr {abs($m)}]
    if {$am > $maxAbsM} { set maxAbsM $am }
  }
}
set midEle [expr {$STRUCT_BASE + $midI}]
if {$midEle < $bele} {
  set f [eleResponse $midEle localForce]
  puts "MID_ELE=$midEle LOCALFORCE=$f"
}
puts "MAX_ABS_M=$maxAbsM"

set delta_ss [expr {$P * $L*$L*$L / (48.0 * $Ebeam * $Izz)}]
set M_ss [expr {$P * $L / 4.0}]
puts "DELTA_SS_PURE_BEAM=$delta_ss"
puts "M_SS_PURE_BEAM=$M_ss"
puts "UY_RATIO_TO_PURE=[expr {abs($uy) / $delta_ss}]"
puts "M_RATIO_TO_PURE=[expr {$maxAbsM / $M_ss}]"

if {$ok == 0 && $maxDiffUx < 1.0e-7 && $maxDiffUy < 1.0e-7 && $maxAbsM > 1.0 && abs($uy) < $delta_ss} {
  puts "VERDICT=PASS_ss_beam_soil_stiffer_than_pure"
} elseif {$ok == 0 && abs($uy) >= $delta_ss} {
  puts "VERDICT=SUSPECT_deflection_not_reduced"
} elseif {$ok == 0 && $maxAbsM < 1.0} {
  puts "VERDICT=SUSPECT_moment_near_zero"
} else {
  puts "VERDICT=CHECK_ANALYZE_OR_VALUES"
}