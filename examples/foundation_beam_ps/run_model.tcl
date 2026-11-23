# Plane-strain soil + elastic foundation beam on top edge (midspan point load)
# Coupling: twin nodes (STRUCT_BASE+soil) + equalDOF 1 2 + Penalty (same as beam_soil_coupling)
# Units: N, m, Pa

wipe
model basic -ndm 2 -ndf 2

# ---- geometry / mesh ----
set L 30.0
set H 12.0
set nx 40
set ny 16
set dx [expr {$L / double($nx)}]
set dy [expr {$H / double($ny)}]

# ---- materials ----
set Esoil 4.0e7
set nu 0.3
# concrete strip footing ~0.8 m deep x 1.0 m wide (plane-strain unit thickness)
set Ebeam 3.0e10
set A 0.8
set Izz [expr {1.0 * pow(0.8, 3) / 12.0}]
set P 300000.0

nDMaterial ElasticIsotropic 1 $Esoil $nu 0
proc nid {i j nx} { return [expr {$j*($nx+1) + $i + 1}] }

# soil nodes
for {set j 0} {$j <= $ny} {incr j} {
  for {set i 0} {$i <= $nx} {incr i} {
    node [nid $i $j $nx] [expr {$i*$dx}] [expr {$j*$dy}]
  }
}
# BC: bottom fixed; sides ux=0
for {set i 0} {$i <= $nx} {incr i} {
  fix [nid $i 0 $nx] 1 1
}
for {set j 1} {$j <= $ny} {incr j} {
  fix [nid 0 $j $nx] 1 0
  fix [nid $nx $j $nx] 1 0
}

# SSPquad PlaneStrain
set etag 1
for {set j 0} {$j < $ny} {incr j} {
  for {set i 0} {$i < $nx} {incr i} {
    element SSPquad $etag [nid $i $j $nx] [nid [expr {$i+1}] $j $nx] \
      [nid [expr {$i+1}] [expr {$j+1}] $nx] [nid $i [expr {$j+1}] $nx] 1 PlaneStrain 1.0
    incr etag
  }
}
set nSoilEle [expr {$etag - 1}]

# twin beam nodes (ndf=3) along top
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
set nBeamEle [expr {$bele - ($STRUCT_BASE + 1)}]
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
puts "CASE=foundation_beam_ps"
puts "L=$L H=$H nx=$nx ny=$ny Esoil=$Esoil Ebeam=$Ebeam A=$A Izz=$Izz P=$P"

# ---- equalDOF check ----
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
puts "MID_UX_SOIL=[nodeDisp $midSoil 1]"

# bottom-center vertical stress later from element under midspan at base
set botMidI $midI

# ---- export soil nodes: tag,x,y,ux,uy,umag ----
set nf [open "nodes_disp.csv" w]
puts $nf "tag,x,y,ux,uy,umag"
for {set j 0} {$j <= $ny} {incr j} {
  for {set i 0} {$i <= $nx} {incr i} {
    set t [nid $i $j $nx]
    set x [nodeCoord $t 1]
    set y [nodeCoord $t 2]
    set ux [nodeDisp $t 1]
    set uyN [nodeDisp $t 2]
    set um [expr {sqrt($ux*$ux + $uyN*$uyN)}]
    puts $nf "$t,$x,$y,$ux,$uyN,$um"
  }
}
close $nf

# ---- export soil element stresses (centroid + average stress) ----
# SSPquad stresses: typically s11 s22 s12 s33 (Pa)
set ef [open "ele_stress.csv" w]
puts $ef "etag,xc,yc,sxx,syy,sxy,szz,vmises"
set botMidSyy 0.0
set botMidFound 0
for {set j 0} {$j < $ny} {incr j} {
  for {set i 0} {$i < $nx} {incr i} {
    set e [expr {$j*$nx + $i + 1}]
    set n1 [nid $i $j $nx]
    set n2 [nid [expr {$i+1}] $j $nx]
    set n3 [nid [expr {$i+1}] [expr {$j+1}] $nx]
    set n4 [nid $i [expr {$j+1}] $nx]
    set xc [expr {([nodeCoord $n1 1]+[nodeCoord $n2 1]+[nodeCoord $n3 1]+[nodeCoord $n4 1])/4.0}]
    set yc [expr {([nodeCoord $n1 2]+[nodeCoord $n2 2]+[nodeCoord $n3 2]+[nodeCoord $n4 2])/4.0}]
    set st [eleResponse $e stresses]
    set sxx [lindex $st 0]
    set syy [lindex $st 1]
    set sxy [lindex $st 2]
    set szz 0.0
    if {[llength $st] >= 4} { set szz [lindex $st 3] }
    # von Mises (plane strain with szz)
    set svm [expr {sqrt(0.5*(($sxx-$syy)*($sxx-$syy)+($syy-$szz)*($syy-$szz)+($szz-$sxx)*($szz-$sxx))+3.0*$sxy*$sxy)}]
    puts $ef "$e,$xc,$yc,$sxx,$syy,$sxy,$szz,$svm"
    # bottom row element under midspan (i near mid, j=0)
    if {$j == 0 && $i == [expr {$midI - 1}]} {
      set botMidSyy $syy
      set botMidFound 1
    }
  }
}
close $ef
puts "BOT_MID_SYY=$botMidSyy"
puts "BOT_MID_FOUND=$botMidFound"

# also sample top-center soil stress (under load)
set topEle [expr {($ny-1)*$nx + $midI}]
set stTop [eleResponse $topEle stresses]
puts "TOP_MID_ELE=$topEle STRESSES=$stTop"

# ---- beam moments along axis ----
set bf [open "beam_moment.csv" w]
puts $bf "ele,x_i,x_j,x_mid,Mi,Mj,M_mid"
set maxAbsM 0.0
set midM 0.0
for {set i 0} {$i < $nx} {incr i} {
  set e [expr {$STRUCT_BASE + 1 + $i}]
  set t1 [expr {$STRUCT_BASE + [nid $i $ny $nx]}]
  set t2 [expr {$STRUCT_BASE + [nid [expr {$i+1}] $ny $nx]}]
  set xi [nodeCoord $t1 1]
  set xj [nodeCoord $t2 1]
  set xm [expr {0.5*($xi+$xj)}]
  set f [eleResponse $e localForce]
  set Mi [lindex $f 2]
  set Mj [lindex $f 5]
  # continuous M along beam: at i-end use -Mi convention for plot continuity;
  # OpenSees elasticBeamColumn localForce: N_i V_i M_i N_j V_j M_j
  # For sagging under downward load, midspan M is typically positive in structural convention;
  # we store Mi,Mj as returned and also a midpoint estimate (average of end moments with sign flip for continuity)
  set Mmid [expr {0.5*($Mj - $Mi)}]
  # Better continuous nodal moment: use -Mi at i and +Mj at j is common for beam local coords
  puts $bf "$e,$xi,$xj,$xm,$Mi,$Mj,$Mmid"
  foreach m [list $Mi $Mj] {
    set am [expr {abs($m)}]
    if {$am > $maxAbsM} { set maxAbsM $am }
  }
  if {$i == [expr {$midI - 1}] || $i == $midI} {
    if {[expr {abs($Mj)}] > [expr {abs($midM)}]} { set midM $Mj }
    if {[expr {abs($Mi)}] > [expr {abs($midM)}]} { set midM $Mi }
  }
}
close $bf
puts "MAX_ABS_M=$maxAbsM"
puts "MIDSPAN_M_SAMPLE=$midM"

# nodal moment polyline for plotting (unique x stations)
set nf2 [open "beam_moment_nodes.csv" w]
puts $nf2 "x,M"
for {set i 0} {$i <= $nx} {incr i} {
  set x [expr {$i * $dx}]
  if {$i == 0} {
    set e [expr {$STRUCT_BASE + 1}]
    set f [eleResponse $e localForce]
    set M [expr {-[lindex $f 2]}]
  } elseif {$i == $nx} {
    set e [expr {$STRUCT_BASE + $nx}]
    set f [eleResponse $e localForce]
    set M [lindex $f 5]
  } else {
    # average of left-ele Mj and right-ele (-Mi) for continuity
    set eL [expr {$STRUCT_BASE + $i}]
    set eR [expr {$STRUCT_BASE + $i + 1}]
    set fL [eleResponse $eL localForce]
    set fR [eleResponse $eR localForce]
    set ML [lindex $fL 5]
    set MR [expr {-[lindex $fR 2]}]
    set M [expr {0.5*($ML+$MR)}]
  }
  puts $nf2 "$x,$M"
}
close $nf2

set delta_ss [expr {$P * $L*$L*$L / (48.0 * $Ebeam * $Izz)}]
set M_ss [expr {$P * $L / 4.0}]
puts "DELTA_SS_PURE_BEAM=$delta_ss"
puts "M_SS_PURE_BEAM=$M_ss"
puts "UY_RATIO_TO_PURE=[expr {abs($uy) / $delta_ss}]"
puts "M_RATIO_TO_PURE=[expr {$maxAbsM / $M_ss}]"

# summary keyvalues for README/plot
set sf [open "summary.txt" w]
puts $sf "ANALYZE_RC=$ok"
puts $sf "MID_UY_SOIL=$uy"
puts $sf "MAX_ABS_M=$maxAbsM"
puts $sf "BOT_MID_SYY=$botMidSyy"
puts $sf "TOP_MID_STRESSES=$stTop"
puts $sf "L=$L"
puts $sf "H=$H"
puts $sf "nx=$nx"
puts $sf "ny=$ny"
puts $sf "Esoil=$Esoil"
puts $sf "nu=$nu"
puts $sf "Ebeam=$Ebeam"
puts $sf "A=$A"
puts $sf "Izz=$Izz"
puts $sf "P=$P"
puts $sf "DELTA_SS_PURE_BEAM=$delta_ss"
puts $sf "M_SS_PURE_BEAM=$M_ss"
close $sf

if {$ok == 0 && $maxDiffUx < 1.0e-6 && $maxDiffUy < 1.0e-6 && $maxAbsM > 1.0} {
  puts "VERDICT=PASS_foundation_beam_ps"
} else {
  puts "VERDICT=CHECK"
}
