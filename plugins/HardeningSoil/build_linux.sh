#!/usr/bin/env bash
# Build Fortran core + C API + C++ skeleton (+ optional smoke) on Linux.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
BUILD="$ROOT/build/linux"
mkdir -p "$BUILD"
cd "$BUILD"

FC="${FC:-gfortran}"
CC="${CC:-gcc}"
CXX="${CXX:-g++}"
FFLAGS="${FFLAGS:--O2 -fPIC -ffree-line-length-none -fvisibility=hidden}"
CFLAGS="${CFLAGS:--O2 -fPIC -fvisibility=hidden -I$ROOT/cpp}"
CXXFLAGS="${CXXFLAGS:--O2 -fPIC -std=c++17 -fvisibility=hidden -I$ROOT/cpp}"

QUADMATH=""
if [ "$(uname -m)" = "x86_64" ]; then
  QUADMATH="-lquadmath"
fi

echo "[1/4] Fortran modules + C API"
$FC $FFLAGS -c "$ROOT/vendor/numgeo-hs-bricks/precision_.f90"
$FC $FFLAGS -c "$ROOT/vendor/numgeo-hs-bricks/compatibility_numgeo_.f90"
$FC $FFLAGS -c "$ROOT/vendor/numgeo-hs-bricks/numgeo_hardening_soil_MN_bricks_.f90"
$FC $FFLAGS -c "$ROOT/fortran/hs_c_api.f90"

echo "[2/4] Fortran unit smoke"
$FC $FFLAGS -o smoke_hs_integrate \
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o \
  "$ROOT/smoke/smoke_hs_integrate.f90"
./smoke_hs_integrate

echo "[3/4] Shared lib HardeningSoil.so (OpenSees C plugin + C++ driver)"
$CC $CFLAGS -c "$ROOT/cpp/hs_ops_globals.c"
$CC $CFLAGS -c "$ROOT/cpp/HardeningSoil_mat.c"
$CXX $CXXFLAGS -c "$ROOT/cpp/HardeningSoil.cpp"
$CXX $CXXFLAGS -c "$ROOT/cpp/OPS_HardeningSoil.cpp"
$CXX $CXXFLAGS -c "$ROOT/cpp/hs_driver_api.cpp"
$FC $FFLAGS -shared -o HardeningSoil.so \
  HardeningSoil.o OPS_HardeningSoil.o hs_driver_api.o hs_ops_globals.o HardeningSoil_mat.o \
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o hs_c_api.o \
  -lstdc++ -lm

echo "[4/4] C++ smoke linked to objects"
$CXX $CXXFLAGS -o smoke_cpp_integrate "$ROOT/cpp/smoke_cpp_integrate.cpp" \
  HardeningSoil.o \
  precision_.o compatibility_numgeo_.o numgeo_hardening_soil_MN_bricks_.o hs_c_api.o \
  -lgfortran $QUADMATH -lm
./smoke_cpp_integrate

echo "OK: $BUILD/HardeningSoil.so"
