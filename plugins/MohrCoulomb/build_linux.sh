#!/usr/bin/env bash
# Build MohrCoulomb OpenSees nDMaterial plugin (.so) on Linux with hidden internal symbols.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
BUILD="$ROOT/build/linux"
mkdir -p "$BUILD"
cd "$BUILD"

CC="${CC:-gcc}"
CFLAGS="${CFLAGS:--O2 -std=c11 -fPIC -fvisibility=hidden -Wall -Wextra -I$ROOT/cpp}"

echo "[1/2] Compile MohrCoulomb C sources"
$CC $CFLAGS -c "$ROOT/cpp/mc_ops_globals.c" -o mc_ops_globals.o
$CC $CFLAGS -c "$ROOT/cpp/MohrCoulomb_core.c" -o MohrCoulomb_core.o
$CC $CFLAGS -c "$ROOT/cpp/MohrCoulomb_mat.c" -o MohrCoulomb_mat.o

echo "[2/2] Link MohrCoulomb.so"
$CC -shared -o MohrCoulomb.so mc_ops_globals.o MohrCoulomb_core.o MohrCoulomb_mat.o -lm
echo "OK: $BUILD/MohrCoulomb.so"
