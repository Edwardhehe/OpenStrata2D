wipe
fconfigure stdout -buffering line
fconfigure stderr -buffering line
model basic -ndm 2 -ndf 2
puts "GEOSTATIC k0 fallback="
nDMaterial HardeningSoil 1 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800
nDMaterial HardeningSoil 100000 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 30000 60000 30000 0
nDMaterial HardeningSoil 100001 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 22500 45000 22500 0
nDMaterial HardeningSoil 100002 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 12500 25000 12500 0
nDMaterial HardeningSoil 100003 30000000 30000000 90000000 0.5 200000 30 0 0.20000000000000001 100000 0.5 0.90000000000000002 90000000 0 0 0.0001 37500000.000037506 1800 5000 10000 5000 0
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
timeSeries Constant 1
set geo2d_staged_ok 1
element quad 1 1 2 4 3 1 PlaneStrain 100000
element quad 2 3 4 6 5 1 PlaneStrain 100001
element quad 3 5 6 8 7 1 PlaneStrain 100002
element quad 4 7 8 10 9 1 PlaneStrain 100003
puts {[hs-nd] stage 1/2 __ begin}
flush stdout
pattern Plain 1 1 {
  load 1 0 -4414.5
  load 2 0 -4414.5
  load 3 0 -8829
  load 4 0 -8829
  load 5 0 -8829
  load 6 0 -8829
  load 7 0 -8829
  load 8 0 -8829
  load 9 0 -4414.5
  load 10 0 -4414.5
}
wipeAnalysis
system UmfPack
numberer RCM
constraints Transformation
integrator LoadControl 1.0
test NormUnbalance 1.0e6 2 1
algorithm Linear
analysis Static
set ok [analyze 1]
puts {K0_AFTER_LINEAR}
flush stdout
if {$ok != 0} {
  catch {revertToLastCommit}
  puts {K0_RETRY ModifiedNewton}
  flush stdout
  test NormUnbalance 2.0e6 40 1
  algorithm ModifiedNewton -initial
  set ok [analyze 1]
}
if {$ok == 0} {
  loadConst -time 0.0
  puts {K0_EQUILIBRATED_LOADCONST}
} else {
  puts {K0_FAILED}
}
flush stdout
puts ANALYZE_RC=$ok
if {$ok != 0} { set geo2d_staged_ok 0 }
puts "STAGE_BEGIN=0:初始"
foreach e [getEleTags] { if {![catch {set _tf [eleForce $e]}]} { set _k0f($e) $_tf } }
set fp [open "hs_stage_0_disp.out" w]
foreach n [getNodeTags] { puts $fp "$n 0.0 0.0" }
close $fp
puts DISP_FILE_OK
set fs [open "hs_stage_0_stress.out" w]
puts $fs "1 30901.5 61803 0"
puts $fs "2 22072.5 44145 0"
puts $fs "3 13243.5 26487 0"
puts $fs "4 4414.5 8829 0"
close $fs
puts STRESS_FILE_OK
reset
puts {K0_PRESCRIBED}
set ff [open "hs_stage_0_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForces]}]} {
    if {[catch {set f [eleResponse $e localForce]}]} {
      if {[catch {set f [localForce $e]}]} {
        if {[catch {set f [eleResponse $e forces]}]} { continue }
      }
    }
  }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
puts "STAGE_END=0"
puts {[hs-nd] stage 2/2 __ begin}
flush stdout
loadConst -time 0.0
catch {remove timeSeries 2}
timeSeries Linear 2
pattern Plain 2 2 {
  load 9 0 -10000
  load 10 0 -10000
}
wipeAnalysis
puts {EXC_SETTLE_BEGIN}
flush stdout
system UmfPack
numberer RCM
constraints Transformation
test NormUnbalance 2.0e6 2 1
algorithm Linear
integrator LoadControl 0.0
analysis Static
if {![info exists ok]} { set ok 0 }
if {$ok == -3} { puts {EXC_ABORT_NO_RELEASE}; flush stdout }
if {$ok != -3} {
  set ok [analyze 1]
  puts "EXC_SETTLE_RC=$ok"
  flush stdout
  if {$ok != 0} {
    catch {revertToLastCommit}
    puts {EXC_SETTLE_RETRY}
    flush stdout
    wipeAnalysis
system UmfPack
numberer RCM
constraints Transformation
test NormUnbalance 5.0e6 2 1
algorithm Linear
    integrator LoadControl 0.0
    analysis Static
    set ok [analyze 1]
  }
  if {$ok != 0} { puts {EXC_SETTLE_FAILED}; flush stdout }
}
if {$ok == 0} {
  puts {EXC_SETTLED}
  flush stdout
  set uy0 0.0
  catch {set uy0 [nodeDisp [lindex [getNodeTags] 0] 2]}
  puts "EXC_SETTLE_UY=$uy0"
  flush stdout
  set dlam 0.01
  set dlam_min 0.0002
  set dlam_max [expr {$dlam * 1.2}]
  set t_target [expr {[getTime] + 1.0}]
  set step 0
  set rc 0
  set uy_prev $uy0
  set uy_start $uy0
  while {[getTime] < [expr {$t_target - 1.0e-12}]} {
    incr step
    set t_before [getTime]
    if {[expr {[getTime] + $dlam}] > $t_target} {
      set dlam [expr {$t_target - [getTime]}]
    }
    wipeAnalysis
system UmfPack
numberer RCM
constraints Transformation
test NormUnbalance 2.0e6 2 1
algorithm Linear
    integrator LoadControl $dlam
    analysis Static
    set rc [analyze 1]
    if {$rc != 0} {
      catch {revertToLastCommit}
      catch {setTime $t_before}
      puts {EXC_RETRY}
      flush stdout
      wipeAnalysis
system UmfPack
numberer RCM
constraints Transformation
test NormUnbalance 5.0e6 2 1
algorithm Linear
      integrator LoadControl $dlam
      analysis Static
      set rc [analyze 1]
    }
    if {$rc != 0} {
      catch {revertToLastCommit}
      catch {setTime $t_before}
      set dlam [expr {$dlam * 0.5}]
      puts "EXC_CUT_STEP dlam=$dlam"
      flush stdout
      if {$dlam < $dlam_min} { set ok $rc; break }
      continue
    }
    set uy_now $uy_prev
    catch {set uy_now [nodeDisp [lindex [getNodeTags] 0] 2]}
    set duy [expr {abs($uy_now - $uy_prev)}]
    puts "SUBSTEP $step t=[getTime] dlam=$dlam duy=$duy rc=$rc"
    flush stdout
    set duy_lim [expr {0.002 * ($dlam / 0.01)}]
    if {$duy_lim < 0.0005} { set duy_lim 0.0005 }
    if {$duy_lim > 0.004} { set duy_lim 0.004 }
    if {$duy > $duy_lim} {
      catch {revertToLastCommit}
      catch {setTime $t_before}
      puts "EXC_DUY_CUT duy=$duy lim=$duy_lim"
      flush stdout
      set dlam [expr {$dlam * 0.5}]
      catch {set uy_prev [nodeDisp [lindex [getNodeTags] 0] 2]}
      if {$dlam < $dlam_min} {
        puts "EXC_DRIFT_FAIL duy=$duy lim=$duy_lim"
        set ok -2
        break
      }
      continue
    }
    set uy_prev $uy_now
    set duy_tot [expr {abs($uy_now - $uy_start)}]
    if {$duy_tot > 0.08} {
      puts "EXC_TOTAL_DRIFT duy_tot=$duy_tot"
      flush stdout
      set ok -2
      break
    }
    if {$dlam < $dlam_max} { set dlam [expr {$dlam * 1.08}] }
    if {$step > 600} { set ok -1; puts {EXC_TOO_MANY_STEPS}; break }
  }
  if {$ok == 0 && $rc != 0} { set ok $rc }
  if {$ok == 0 && [getTime] < [expr {$t_target - 1.0e-6}]} { set ok -1 }
  if {$ok == 0} { loadConst -time 0.0; puts {EXC_RAMP_DONE_LOADCONST} }
}
puts ANALYZE_RC=$ok
if {$ok != 0} { set geo2d_staged_ok 0 }
flush stdout
puts "STAGE_BEGIN=1:超载"
set fp [open "hs_stage_1_disp.out" w]
foreach n [getNodeTags] {
  puts $fp "$n [nodeDisp $n 1] [nodeDisp $n 2]"
}
close $fp
puts DISP_FILE_OK
set fs [open "hs_stage_1_stress.out" w]
foreach e [getEleTags] {
  if {[catch {set s [eleResponse $e stresses]}]} { continue }
  if {[llength $s] >= 3} {
    set n [expr {[llength $s] / 3}]
    set sxx 0.0; set syy 0.0; set sxy 0.0
    for {set i 0} {$i < $n} {incr i} {
      set sxx [expr {$sxx + [lindex $s [expr {3*$i}]]}]
      set syy [expr {$syy + [lindex $s [expr {3*$i+1}]]}]
      set sxy [expr {$sxy + [lindex $s [expr {3*$i+2}]]}]
    }
    puts $fs "$e [expr {$sxx/$n}] [expr {$syy/$n}] [expr {$sxy/$n}]"
  }
}
close $fs
puts STRESS_FILE_OK
set ff [open "hs_stage_1_force.out" w]
foreach e [getEleTags] {
  if {[catch {set f [eleResponse $e localForces]}]} {
    if {[catch {set f [eleResponse $e localForce]}]} {
      if {[catch {set f [localForce $e]}]} {
        if {[catch {set f [eleResponse $e forces]}]} { continue }
      }
    }
  }
  if {[llength $f] >= 2} {
    puts $ff "$e $f"
  }
}
close $ff
puts FORCE_FILE_OK
puts "STAGE_END=1"
if {$geo2d_staged_ok == 1} { puts STAGED_OK } else { puts STAGED_FAIL }
exit
