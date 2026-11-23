# Case 2: Minimal soil-beam twin + equalDOF (Geo2D style)
# soil ndf=2; twin=10000000+soil; equalDOF 1 2; Penalty 1e12; NormUnbalance
# few SSPquad + vertical beam on left edge; tip horizontal load on soil node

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
  load $tipSoil $P 0.0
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
puts "CASE=2_min_twin_equalDOF"
puts "TIP_SOIL=$tipSoil TIP_TWIN=$tipTwin"

set maxDiffUx 0.0
set maxDiffUy 0.0
foreach tw $beamNodes {
  set s [expr {$tw - $STRUCT_BASE}]
  set sux [nodeDisp $s 1]
  set suy [nodeDisp $s 2]
  set tux [nodeDisp $tw 1]
  set tuy [nodeDisp $tw 2]
  set dux [expr {abs($sux - $tux)}]
  set duy [expr {abs($suy - $tuy)}]
  if {$dux > $maxDiffUx} { set maxDiffUx $dux }
  if {$duy > $maxDiffUy} { set maxDiffUy $duy }
  puts "PAIR soil=$s twin=$tw ux_s=$sux ux_t=$tux uy_s=$suy uy_t=$tuy dux=$dux duy=$duy"
}
puts "MAX_DUX_SOIL_TWIN=$maxDiffUx"
puts "MAX_DUY_SOIL_TWIN=$maxDiffUy"
puts "TIP_UX_SOIL=[nodeDisp $tipSoil 1]"
puts "TIP_UY_SOIL=[nodeDisp $tipSoil 2]"
puts "TIP_UX_TWIN=[nodeDisp $tipTwin 1]"
puts "TIP_UY_TWIN=[nodeDisp $tipTwin 2]"
puts "TIP_RZ_TWIN=[nodeDisp $tipTwin 3]"

set maxAbsM 0.0
for {set e [expr {$STRUCT_BASE + 1}]} {$e < $bele} {incr e} {
  set f [eleResponse $e localForce]
  set Mi [lindex $f 2]
  set Mj [lindex $f 5]
  puts "BEAM_ELE=$e LOCALFORCE=$f Mi=$Mi Mj=$Mj"
  foreach m [list $Mi $Mj] {
    set am [expr {abs($m)}]
    if {$am > $maxAbsM} { set maxAbsM $am }
  }
}
puts "MAX_ABS_M=$maxAbsM"
set M_cant [expr {$P * $H}]
puts "M_CANTILEVER_REF=$M_cant"
puts "M_RATIO_TO_CANT=[expr {$maxAbsM / $M_cant}]"

set tipUx [nodeDisp $tipSoil 1]
if {$ok == 0 && $maxDiffUx < 1.0e-8 && $maxDiffUy < 1.0e-8 && $maxAbsM > 1.0 && $tipUx != 0.0} {
  puts "VERDICT=PASS_equalDOF_consistent_moment_nonzero"
} elseif {$ok == 0 && ($maxDiffUx >= 1.0e-8 || $maxDiffUy >= 1.0e-8)} {
  puts "VERDICT=FAIL_equalDOF_mismatch"
} elseif {$ok == 0 && $maxAbsM < 1.0} {
  puts "VERDICT=SUSPECT_moment_near_zero"
} else {
  puts "VERDICT=CHECK_ANALYZE_OR_VALUES"
}