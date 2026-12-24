! ISO_C_BINDING wrapper around hardening_soil_MN_bricks for Geo2D / OpenSees NDMaterial.
! Compression-negative (numgeo/Abaqus) on the Fortran side; C++ layer flips OpenSees signs.
module hs_c_api
  use iso_c_binding, only: c_double, c_int
  use ieee_arithmetic, only: ieee_is_finite
  use precision_, only: rk, ik
  use material_hardening_soil_MN_bricks_, only: hardening_soil_MN_bricks, optimize_hs_bricks_internal_constants
  implicit none
  private
  public :: hs_nprops, hs_nstatev
  public :: hs_calibrate_alpha_hpp, hs_integrate

  integer(c_int), parameter :: hs_nprops  = 16
  integer(c_int), parameter :: hs_nstatev = 73

contains

  logical function validate_props(p, n) result(ok)
    integer, intent(in) :: n
    real(rk), intent(inout) :: p(n)
    integer :: i
    real(rk) :: gur_ref
    ok = .false.
    if (n < 16) return
    do i = 1, 16
      if (.not. ieee_is_finite(p(i))) return
    end do
    if (.not. (p(1) > 0.0_rk .and. p(2) > 0.0_rk .and. p(3) > 0.0_rk .and. p(9) > 0.0_rk)) return
    if (p(5) < 0.0_rk) return
    if (.not. (p(6) > 0.0_rk .and. p(6) < 90.0_rk)) return
    if (p(7) < 0.0_rk .or. p(7) > p(6)) return
    if (.not. (p(8) >= 0.0_rk .and. p(8) < 0.5_rk)) return
    if (.not. (p(11) > 0.0_rk .and. p(11) < 1.0_rk)) return
    gur_ref = p(3) / (2.0_rk * (1.0_rk + p(8)))
    if (p(16) < gur_ref) then
      if (gur_ref - p(16) <= 1.0e-4_rk * gur_ref) then
        p(16) = gur_ref
      else
        return
      end if
    end if
    if (p(16) > gur_ref .and. p(15) <= 0.0_rk) return
    ok = .true.
  end function validate_props

  subroutine hs_calibrate_alpha_hpp(props, nprops, ierr) bind(C, name="hs_calibrate_alpha_hpp")
    real(c_double), intent(inout) :: props(*)
    integer(c_int), intent(in), value :: nprops
    integer(c_int), intent(out) :: ierr
    real(rk), allocatable :: p(:)
    integer :: n, i
    ierr = 0
    n = int(nprops)
    if (n < 16) then
      ierr = 1
      return
    end if
    allocate(p(n))
    do i = 1, n
      p(i) = real(props(i), rk)
    end do
    if (.not. validate_props(p, n)) then
      deallocate(p)
      ierr = 5
      return
    end if
    call optimize_hs_bricks_internal_constants(p, n)
    if (.not. ieee_is_finite(p(13)) .or. .not. ieee_is_finite(p(14)) .or. &
        p(13) <= 0.0_rk .or. p(14) <= 0.0_rk) then
      deallocate(p)
      ierr = 6
      return
    end if
    do i = 1, n
      props(i) = real(p(i), c_double)
    end do
    deallocate(p)
  end subroutine hs_calibrate_alpha_hpp

  subroutine hs_integrate(stress, statev, ddsdde, dstrain, time, dtime, &
                          ntens, nstatev, props, nprops, istep, iinc, ierr) &
                          bind(C, name="hs_integrate")
    real(c_double), intent(inout) :: stress(*)
    real(c_double), intent(inout) :: statev(*)
    real(c_double), intent(out)   :: ddsdde(*)
    real(c_double), intent(in)    :: dstrain(*)
    real(c_double), intent(in)    :: props(*)
    real(c_double), intent(in), value :: time
    real(c_double), intent(in), value :: dtime
    integer(c_int), intent(in), value :: ntens, nstatev, nprops, istep, iinc
    integer(c_int), intent(out) :: ierr

    real(rk) :: s(6), sv(73), dds(6,6), deps(6), p(16)
    integer :: nt, ns, np, i, j

    ierr = 0
    nt = int(ntens); ns = int(nstatev); np = int(nprops)
    if (nt /= 4 .and. nt /= 6) then
      ierr = 2
      return
    end if
    if (ns < 73) then
      ierr = 3
      return
    end if
    if (np < 16) then
      ierr = 4
      return
    end if

    s = 0.0_rk; deps = 0.0_rk; sv = 0.0_rk; dds = 0.0_rk; p = 0.0_rk
    do i = 1, nt
      s(i) = real(stress(i), rk)
      deps(i) = real(dstrain(i), rk)
      if (.not. ieee_is_finite(s(i)) .or. .not. ieee_is_finite(deps(i))) then
        ierr = 5
        return
      end if
    end do
    do i = 1, 73
      sv(i) = real(statev(i), rk)
      if (.not. ieee_is_finite(sv(i))) then
        ierr = 5
        return
      end if
    end do
    do i = 1, 16
      p(i) = real(props(i), rk)
    end do
    if (.not. validate_props(p, 16)) then
      ierr = 5
      return
    end if
    if (p(13) <= 0.0_rk .or. p(14) <= 0.0_rk) then
      ierr = 5
      return
    end if
    if (norm2(deps(1:nt)) > 0.5_rk) then
      ierr = 7
      return
    end if

    call hardening_soil_MN_bricks(s(1:nt), sv(1:73), dds(1:nt,1:nt), deps(1:nt), &
                                  real(time, rk), real(dtime, rk), &
                                  nt, 73, p, 16, int(istep, ik), int(iinc, ik))

    do i = 1, nt
      if (.not. ieee_is_finite(s(i))) then
        ierr = 6
        return
      end if
    end do
    do j = 1, nt
      do i = 1, nt
        if (.not. ieee_is_finite(dds(i,j))) then
          ierr = 6
          return
        end if
      end do
    end do

    do i = 1, nt
      stress(i) = real(s(i), c_double)
    end do
    do i = 1, 73
      statev(i) = real(sv(i), c_double)
    end do
    do j = 1, nt
      do i = 1, nt
        ddsdde((j-1)*nt + i) = real(dds(i,j), c_double)
      end do
    end do
  end subroutine hs_integrate

end module hs_c_api
