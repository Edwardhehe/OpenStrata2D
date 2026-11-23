# plane-strain soil column eigen (OpenSees only)
wipe
model basic -ndm 2 -ndf 2

set E    30.0e6
set nu   0.3
set rho  1800.0
set W    2.0
set H    10.0
set nx   1
set ny   8
set numModes 3
set thick 1.0

nDMaterial ElasticIsotropic 1 $E $nu $rho
proc nid {i j nx} { return [expr {$j*($nx+1) + $i + 1}] }

set dx [expr {$W/double($nx)}]
set dy [expr {$H/double($ny)}]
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
    set n1 [nid $i $j $nx]
    set n2 [nid [expr {$i+1}] $j $nx]
    set n3 [nid [expr {$i+1}] [expr {$j+1}] $nx]
    set n4 [nid $i [expr {$j+1}] $nx]
    element enhancedQuad $etag $n1 $n2 $n3 $n4 $thick PlaneStrain 1
    incr etag
  }
}

system BandGeneral
numberer RCM
constraints Transformation
set lambda [eigen -fullGenLapack $numModes]
puts "EIGEN_LAMBDA $lambda"