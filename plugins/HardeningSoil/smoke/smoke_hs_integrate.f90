! Unit smoke: calibrate + one elastic-ish integration call (ntens=4 PlaneStrain layout).
program smoke_hs_integrate
  use precision_, only: rk
  use material_hardening_soil_MN_bricks_, only: hardening_soil_MN_bricks, optimize_hs_bricks_internal_constants
  implicit none
  integer, parameter :: ntens = 4, nstatev = 73, nprops = 16
  real(rk) :: props(nprops), stress(ntens), statev(nstatev), dds(ntens,ntens), dstrain(ntens)
  real(rk) :: time, dtime
  integer :: i

  ! Typical soft clay-ish; compression negative. Units: kPa / dimensionless / deg.
  props = 0.0_rk
  props(1)  = 30000.0_rk   ! E50
  props(2)  = 30000.0_rk   ! Eoed
  props(3)  = 90000.0_rk   ! Eur
  props(4)  = 0.5_rk       ! m
  props(5)  = 5.0_rk       ! c
  props(6)  = 25.0_rk      ! phi
  props(7)  = 0.0_rk       ! psi
  props(8)  = 0.2_rk       ! nu
  props(9)  = 100.0_rk     ! pref
  props(10) = 0.5_rk       ! K0nc
  props(11) = 0.9_rk       ! Rf
  props(12) = 90000.0_rk   ! Ei (approx = Eur for smoke)
  props(13) = 0.0_rk       ! alpha (calibrate)
  props(14) = 0.0_rk       ! Hpp  (calibrate)
  props(15) = 1.0e-4_rk    ! gamma07
  props(16) = props(3)/(2.0_rk*(1.0_rk+props(8)))  ! G0 = Gur_ref → bricks off

  write(*,*) 'smoke: calibrating alpha/Hpp ...'
  call optimize_hs_bricks_internal_constants(props, nprops)
  write(*,*) 'smoke: alpha=', props(13), ' Hpp=', props(14)
  if (.not. (props(13) > 0.0_rk .and. props(14) > 0.0_rk)) then
    write(*,*) 'FAIL: calibration did not produce positive alpha/Hpp'
    stop 1
  end if

  stress = 0.0_rk
  ! Initial isotropic compression -100 kPa (11,22,33) + zero shear
  stress(1) = -100.0_rk
  stress(2) = -100.0_rk
  stress(3) = -100.0_rk
  stress(4) = 0.0_rk
  statev = 0.0_rk
  dstrain = 0.0_rk
  dstrain(2) = -1.0e-4_rk   ! small compressive axial strain (yy)
  time = 0.0_rk
  dtime = 1.0_rk
  dds = 0.0_rk

  write(*,*) 'smoke: integrating one step (ntens=4) ...'
  call hardening_soil_MN_bricks(stress, statev, dds, dstrain, time, dtime, &
                                ntens, nstatev, props, nprops, 1, 1)

  write(*,*) 'smoke: stress=', (stress(i), i=1,ntens)
  write(*,*) 'smoke: statev(2:3)=', statev(2), statev(3)
  if (any(stress /= stress)) then
    write(*,*) 'FAIL: NaN in stress'
    stop 2
  end if
  write(*,*) 'smoke: OK'
end program smoke_hs_integrate
