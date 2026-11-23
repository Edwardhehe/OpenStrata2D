#!/usr/bin/env bash
# Build Fortran core + C API + C++ skeleton (+ optional smoke) on Linux.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
BUILD="$ROOT/build/linux"
mkdir -p "$BUILD"
cd "$BUILD"

FC="${FC:-gfortran}"
CXX="${CXX:-g++}"
FFLAGS="${FFLAGS:--O2 -fPIC -ffree-line-length-none}"
CXXFLAGS="${CXXFLAGS:--O2 -fPIC -std=c++17 -I$ROOT/cpp -I$ROOT/fortran}"

echo "[1/5] Fortran modules + C API"
$FC $FFLAGS -c "$ROOT/vendor/numgeo-hs-bricks/precision_.f90"
$FC $FFLAGS -c "$ROOT/vendor/numgeo-hs-bricks/compatibility_numgeo_.f90"
$FC $FFLAGS -c "$ROOT/vendor/numgeo-hs-bricks/numgeo_hardening_soil_MN_bricks_.f90"
$FC $FFLAGS -c "$ROOT/fortran/hs_c_api.f90"

echo "[2/5] Fortran unit smoke"
$FC $FFLAGS -o smoke_hs_integrate \
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o \
  "$ROOT/smoke/smoke_hs_integrate.f90"
./smoke_hs_integrate

echo "[3/5] Shared lib HardeningSoil.so (skeleton)"
$CXX $CXXFLAGS -c "$ROOT/cpp/HardeningSoil.cpp"
$CXX $CXXFLAGS -c "$ROOT/cpp/OPS_HardeningSoil.cpp"
$CXX $CXXFLAGS -c "$ROOT/cpp/hs_driver_api.cpp"
$FC $FFLAGS -shared -o HardeningSoil.so \
  HardeningSoil.o OPS_HardeningSoil.o hs_driver_api.o \
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o hs_c_api.o \
  -lstdc++ -lm

echo "[4/5] C++ smoke linked to .so"
$CXX $CXXFLAGS -o smoke_cpp_integrate "$ROOT/cpp/smoke_cpp_integrate.cpp" \
  HardeningSoil.o \
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o hs_c_api.o \
  -lgfortran -lquadmath -lm
./smoke_cpp_integrate

echo "[5/5] Python ctypes HS_* PlaneStrain smoke"
python3 "$ROOT/smoke/smoke_planestrain_openseespy.py"

echo "OK: $BUILD/HardeningSoil.so"
