! ISO_C_BINDING wrapper around hardening_soil_MN_bricks for Geo2D / OpenSees NDMaterial.
! Compression-negative (numgeo/Abaqus) on the Fortran side; C++ layer flips OpenSees signs.
module hs_c_api
  use iso_c_binding, only: c_double, c_int
  use precision_, only: rk, ik
  use material_hardening_soil_MN_bricks_, only: hardening_soil_MN_bricks, optimize_hs_bricks_internal_constants
  implicit none
  private
  public :: hs_nprops, hs_nstatev
  public :: hs_calibrate_alpha_hpp, hs_integrate

  integer(c_int), parameter :: hs_nprops  = 16
  integer(c_int), parameter :: hs_nstatev = 73

contains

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
    call optimize_hs_bricks_internal_constants(p, n)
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

    real(rk), allocatable :: s(:), sv(:), dds(:,:), deps(:), p(:)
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

    allocate(s(nt), sv(ns), dds(nt,nt), deps(nt), p(np))
    do i = 1, nt
      s(i) = real(stress(i), rk)
      deps(i) = real(dstrain(i), rk)
    end do
    do i = 1, ns
      sv(i) = real(statev(i), rk)
    end do
    do i = 1, np
      p(i) = real(props(i), rk)
    end do
    dds = 0.0_rk

    call hardening_soil_MN_bricks(s, sv, dds, deps, real(time, rk), real(dtime, rk), &
                                  nt, ns, p, np, int(istep, ik), int(iinc, ik))

    do i = 1, nt
      stress(i) = real(s(i), c_double)
    end do
    do i = 1, ns
      statev(i) = real(sv(i), c_double)
    end do
    do j = 1, nt
      do i = 1, nt
        ddsdde((j-1)*nt + i) = real(dds(i,j), c_double)
      end do
    end do
    deallocate(s, sv, dds, deps, p)
  end subroutine hs_integrate

end module hs_c_api
