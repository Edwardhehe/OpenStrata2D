/*
 * OpenSees package entry for HardeningSoil.
 * Load:  ops.plugin(".../HardeningSoil")  or  package load HardeningSoil
 * Create: ops.nDMaterial("HardeningSoil", tag, E50,Eoed,Eur,m,c,phi,psi,nu,pref,K0nc,Rf,Ei,alpha,Hpp,gamma07,G0 [,rho])
 * alpha/Hpp may be 0 → calibrated once at construction.
 *
 * Without GEO2D_HAVE_OPENSEES this file still compiles a dry registration stub
 * so the shared library shape is fixed before linking against OpenSees.
 */
#include "HardeningSoil.h"
#include <cstdio>
#include <vector>

#if defined(_WIN32)
#  define HS_EXPORT extern "C" __declspec(dllexport)
#else
#  define HS_EXPORT extern "C" __attribute__((visibility("default")))
#endif

#ifdef GEO2D_HAVE_OPENSEES
#  include <elementAPI.h>
extern "C" void OPS_EXPORT *OPS_HardeningSoil(void);
void *OPS_HardeningSoil(void) {
  int argc = OPS_GetNumRemainingInputArgs();
  /* tag + 16 props [+ optional rho] */
  if (argc < 17) {
    opserr << "WARNING nDMaterial HardeningSoil tag + 16 props [rho]\n";
    return 0;
  }
  int numData = 1;
  int tag = 0;
  if (OPS_GetIntInput(&numData, &tag) < 0) return 0;
  double buf[17];
  numData = (argc >= 18) ? 17 : 16;
  if (OPS_GetDoubleInput(&numData, buf) < 0) return 0;
  double props[16];
  for (int i = 0; i < 16; ++i) props[i] = buf[i];
  double rho = (numData >= 17) ? buf[16] : 0.0;
  int ntens = 4; /* PlaneStrain default for Geo2D */
  try {
    return new HardeningSoilMaterial(tag, props, rho, ntens);
  } catch (const std::exception &ex) {
    opserr << "HardeningSoil: " << ex.what() << "\n";
    return 0;
  }
}

HS_EXPORT int localInit() {
  /* Register material type name with OpenSees interpreter when headers available. */
  return 0;
}
#else
/* Skeleton: export symbols so the DLL/.so shape is testable without OpenSees link. */
HS_EXPORT int localInit() {
  std::fprintf(stderr, "HardeningSoil plugin localInit (OpenSees.exe C matObject / WrapperNDMaterial)\n");
  return 0;
}

HS_EXPORT void *OPS_HardeningSoil_Create(int tag, const double *props16, double rho, int ntens) {
  if (!props16) return nullptr;
  try {
    return new HardeningSoilMaterial(tag, props16, rho, ntens);
  } catch (...) {
    return nullptr;
  }
}

HS_EXPORT void OPS_HardeningSoil_Destroy(void *p) {
  delete static_cast<HardeningSoilMaterial *>(p);
}
#endif

/* Always export a version string for smoke/load checks. */
HS_EXPORT const char *HardeningSoil_Version(void) {
  return "HardeningSoil/0.3.0-opensees-ndmaterial (numgeo HS-MN-Bricks)";
}
