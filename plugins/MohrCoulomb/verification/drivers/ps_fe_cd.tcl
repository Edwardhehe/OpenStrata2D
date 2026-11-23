# Plane-strain single-element CD compression vs Mohr-Coulomb analytical peak
# Source adapted from Desktop\_mc_bench\mc_cd_ps_triax.tcl
# Params: c=20 kPa, phi=30, psi=0, E=30 MPa, nu=0.3, sig3=100 kPa
# Theory qf = 269.282032 kPa
wipe
model basic -ndm 2 -ndf 2

set c 20000.0
set phi 30.0
set psi 0.0
set E 30.0e6
set nu 0.3
set rho 1800.0
set sig3 -100000.0

nDMaterial MohrCoulomb 1 $c $phi $psi $E $nu $rho

node 1 0.0 0.0
node 2 1.0 0.0
node 3 1.0 1.0
node 4 0.0 1.0
element quad 1 1 2 3 4 1.0 PlaneStrain 1

fix 1 1 1
fix 2 0 1
fix 4 1 0

set Fh [expr {$sig3 * 0.5}]
set Fv [expr {$sig3 * 0.5}]

timeSeries Linear 1
pattern Plain 1 1 {
  load 2 $Fh 0.0
  load 3 $Fh $Fv
  load 4 0.0 $Fv
}

constraints Transformation
numberer RCM
system BandSPD
test NormDispIncr 1.0e-8 50 0
algorithm Newton
integrator LoadControl 0.1
analysis Static
set ok1 [analyze 10]
puts "STAGE1_RC=$ok1"
set s1 [eleResponse 1 stresses]
puts "STAGE1_S=[lindex $s1 0],[lindex $s1 1],[lindex $s1 2]"

loadConst -time 0.0
equalDOF 3 4 2

timeSeries Linear 2
pattern Plain 2 2 {
  load 3 0.0 0.0
}

set duy -0.00005
integrator DisplacementControl 3 2 $duy
test NormDispIncr 1.0e-7 100 0
algorithm Newton

set nstep 2000
set peakQ 0.0
set peakSyy 0.0
set peakSxx 0.0
set peakSig3 0.0
set lastOk 0
set yielded 0
set csvPath "results/fe/ps_fe_cd_curve.csv"
set fp [open $csvPath w]
puts $fp "step,uy_mm,sxx_kPa,syy_kPa,q_kPa,f_Pa"

for {set i 1} {$i <= $nstep} {incr i} {
  set ok [analyze 1]
  set lastOk $ok
  if {$ok != 0} {
    set duy [expr {$duy * 0.5}]
    if {abs($duy) < 1.0e-8} {
      puts "FAIL_AT_STEP=$i"
      break
    }
    integrator DisplacementControl 3 2 $duy
    set ok [analyze 1]
    set lastOk $ok
    if {$ok != 0} {
      algorithm ModifiedNewton -initial
      test NormDispIncr 1.0e-5 150 0
      set ok [analyze 1]
      set lastOk $ok
      algorithm Newton
      test NormDispIncr 1.0e-7 100 0
      if {$ok != 0} {
        puts "FAIL_AT_STEP=$i"
        break
      }
    }
  }
  set s [eleResponse 1 stresses]
  set sxx 0.0; set syy 0.0; set sxy 0.0
  for {set g 0} {$g < 4} {incr g} {
    set sxx [expr {$sxx + [lindex $s [expr {3*$g}]]}]
    set syy [expr {$syy + [lindex $s [expr {3*$g+1}]]}]
    set sxy [expr {$sxy + [lindex $s [expr {3*$g+2}]]}]
  }
  set sxx [expr {$sxx/4.0}]
  set syy [expr {$syy/4.0}]
  set sxy [expr {$sxy/4.0}]
  set mid [expr {0.5*($sxx+$syy)}]
  set r [expr {sqrt(0.25*($sxx-$syy)*($sxx-$syy)+$sxy*$sxy)}]
  set sa [expr {$mid+$r}]
  set sb [expr {$mid-$r}]
  set sig_c1 [expr {-($sb)}]
  set sig_c3 [expr {-($sa)}]
  if {$sig_c1 < $sig_c3} {
    set tmp $sig_c1; set sig_c1 $sig_c3; set sig_c3 $tmp
  }
  set q [expr {$sig_c1 - $sig_c3}]
  if {$q > $peakQ} {
    set peakQ $q
    set peakSyy $syy
    set peakSxx $sxx
    set peakSig3 $sig_c3
  }
  set phiR [expr {$phi*acos(-1.0)/180.0}]
  set f [expr {0.5*($sa-$sb) + 0.5*($sa+$sb)*sin($phiR) - $c*cos($phiR)}]
  if {$f > -1.0 && $yielded == 0 && $q > 200000} {
    set yielded 1
    puts [format "YIELD_ONSET step=%d uy=%.6f q=%.1f f=%.4f" $i [nodeDisp 3 2] $q $f]
  }
  if {$i % 20 == 0 || $i <= 3} {
    puts $fp [format "%d,%.6f,%.4f,%.4f,%.4f,%.2f" $i [expr {[nodeDisp 3 2]*1000.0}] [expr {$sxx/1000.0}] [expr {$syy/1000.0}] [expr {$q/1000.0}] $f]
  }
  if {$i % 50 == 0 || $i <= 3} {
    puts [format "STEP=%d uy=%.6f sxx=%.1f syy=%.1f q=%.1f f=%.2f" $i [nodeDisp 3 2] $sxx $syy $q $f]
  }
  if {$yielded && $i > 0} {
    incr yielded
    if {$yielded > 80} {
      puts "STOP_AFTER_PLASTIC"
      break
    }
  }
}
close $fp
set theory [expr {2.0*$c*cos($phi*acos(-1)/180.0)/(1.0-sin($phi*acos(-1)/180.0)) + 2.0*(-$sig3)*sin($phi*acos(-1)/180.0)/(1.0-sin($phi*acos(-1)/180.0))}]
puts [format "PEAK_Q_kPa=%.6f THEORY_Q_kPa=%.6f REL_ERR_pct=%.4f" [expr {$peakQ/1000.0}] [expr {$theory/1000.0}] [expr {100.0*($peakQ-$theory)/$theory}]]
puts [format "AT_PEAK sxx_kPa=%.4f syy_kPa=%.4f sig3_kPa=%.4f LAST_RC=%d" [expr {$peakSxx/1000.0}] [expr {$peakSyy/1000.0}] [expr {$peakSig3/1000.0}] $lastOk]
puts DONE
exit
