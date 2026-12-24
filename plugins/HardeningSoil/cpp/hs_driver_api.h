/* C driver ABI for IncrementalDriver-style / OpenSeesPy ctypes smoke.
 * Works without linking OpenSees; complements OPS_* package exports.
 */
#ifndef GEO2D_HS_DRIVER_API_H
#define GEO2D_HS_DRIVER_API_H

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32)
#  define HS_DRV_EXPORT __declspec(dllexport)
#else
#  define HS_DRV_EXPORT __attribute__((visibility("default")))
#endif

/* Create PlaneStrain (ntens=4) or 3D (ntens=6) material. props16 in Fortran order.
 * Returns opaque handle or NULL. Calibrates alpha/Hpp if both ~0. */
HS_DRV_EXPORT void *HS_Create(int tag, const double *props16, double rho, int ntens);

HS_DRV_EXPORT void HS_Destroy(void *handle);

/* Optional: set committed stress (HS_* compression-positive) before first step.
 * length == ntens. The OpenSees element boundary flips this in HardeningSoil_mat.c. */
HS_DRV_EXPORT int HS_SetCommitStress(void *handle, const double *stress_ops, int n);

/* Trial total strain (HS_* compression-positive). Integrates from last commit. */
HS_DRV_EXPORT int HS_SetTrialStrain(void *handle, const double *strain_ops, int n);

HS_DRV_EXPORT int HS_GetStress(void *handle, double *stress_ops, int n);
HS_DRV_EXPORT int HS_GetStrain(void *handle, double *strain_ops, int n);
HS_DRV_EXPORT int HS_GetTangent(void *handle, double *tang, int n2); /* n2 = ntens*ntens col-major */

HS_DRV_EXPORT int HS_CommitState(void *handle);
HS_DRV_EXPORT int HS_RevertToLastCommit(void *handle);
HS_DRV_EXPORT int HS_RevertToStart(void *handle);

/* props after construction/calibration (16 doubles). */
HS_DRV_EXPORT int HS_GetProps(void *handle, double *props16);

HS_DRV_EXPORT const char *HardeningSoil_Version(void);
HS_DRV_EXPORT int localInit(void);

/* Thread-safe O(1) matObj* -> handle registry for HardeningSoil_mat.c. */
HS_DRV_EXPORT void *HS_RegFind(const void *key);
HS_DRV_EXPORT int HS_RegPut(const void *key, void *handle);
HS_DRV_EXPORT void *HS_RegErase(const void *key);

#ifdef __cplusplus
}
#endif
#endif
