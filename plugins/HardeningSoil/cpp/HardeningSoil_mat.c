/* OpenSees C nDMaterial plugin: HardeningSoil (PlaneStrain via WrapperNDMaterial).
 *
 * nDMaterial HardeningSoil $tag E50..G0 [rho [sxx syy s33 sxy]]
 * Optional trailing stress is the HS_* compression-positive K0 commit stress.
 * The element itself is tension-positive; strain3_to_4 / stress4_to_3 flip once.
 * The tangent is not flipped: both stress and strain change sign, so dσ/dε is unchanged.
 *
 * WrapperNDMaterial PlaneStrain uses 3 Voigt components [11,22,12].
 * Internally HS_* uses ntens=4 [11,22,33,12] with ε33=0.
 *
 * NOTE: WrapperNDMaterial::getCopy does NOT copy matObjectPtr, so we keep a
 * registry keyed by matObj* and (re)create HS handles from theParam as needed.
 */
#include "hs_elementAPI.h"
#include "hs_driver_api.h"
#include <stdio.h>
#include <string.h>
#include <stdlib.h>

#ifndef HS_OPS_EXPORT
#  if defined(_WIN32)
#    define HS_OPS_EXPORT __declspec(dllexport)
#  else
#    define HS_OPS_EXPORT __attribute__((visibility("default")))
#  endif
#endif

static int g_hs_mat_banner = 0;

static void *hs_get_or_create(matObj *obj)
{
  void *h;
  double props[16];
  double rho;
  double sig4[4];
  int i;
  if (!obj || !obj->theParam) return 0;
  h = HS_RegFind(obj);
  if (h) return h;
  for (i = 0; i < 16; ++i) props[i] = obj->theParam[i];
  rho = (obj->nParam >= 17) ? obj->theParam[16] : 0.0;
  h = HS_Create(obj->tag, props, rho, 4);
  if (!h) return 0;
  if (obj->nParam >= 21) {
    sig4[0] = obj->theParam[17];
    sig4[1] = obj->theParam[18];
    sig4[2] = obj->theParam[19];
    sig4[3] = obj->theParam[20];
    if (sig4[0] != 0.0 || sig4[1] != 0.0 || sig4[2] != 0.0 || sig4[3] != 0.0) {
      if (HS_SetCommitStress(h, sig4, 4) != 0) {
        HS_Destroy(h);
        return 0;
      }
    }
  }
  if (HS_RegPut(obj, h) != 0) {
    HS_Destroy(h);
    return 0;
  }
  obj->matObjectPtr = h;
  return h;
}

/** Element tension-positive [11,22,12] → HS_* compression-positive [11,22,33,12]. */
static void strain3_to_4(const double s3[3], double s4[4])
{
  s4[0] = -s3[0];
  s4[1] = -s3[1];
  s4[2] = 0.0;
  s4[3] = -s3[2];
}

/** HS_* compression-positive stress → element tension-positive [11,22,12]. */
static void stress4_to_3(const double s4[4], double s3[3])
{
  s3[0] = -s4[0];
  s3[1] = -s4[1];
  s3[2] = -s4[3];
}

static void tang4_to_3(const double t4[16], double t3[9])
{
  static const int ix[3] = {0, 1, 3};
  int a, b;
  for (b = 0; b < 3; ++b)
    for (a = 0; a < 3; ++a)
      t3[a + 3 * b] = t4[ix[a] + 4 * ix[b]];
}

HS_OPS_EXPORT void
HardeningSoil(matObj *thisObj, modelState *model, double *strain, double *tang,
              double *stress, int *isw, int *result)
{
  void *handle;
  (void)model;
  *result = 0;

  if (*isw == ISW_INIT) {
    int tag = 0;
    int numData = 1;
    double props[16];
    double rho = 0.0;
    int nRem;
    int i;

    if (g_hs_mat_banner == 0) {
      OPS_Error("HardeningSoil nDMaterial (Geo2D / numgeo HS-MN-Bricks) — PlaneStrain C plugin\n", 1);
      g_hs_mat_banner = 1;
    }

    if (OPS_GetIntInput(&numData, &tag) < 0) { *result = -1; return; }

    nRem = OPS_GetNumRemainingInputArgs();
    if (nRem != 16 && nRem != 17 && nRem != 21) {
      OPS_Error("HardeningSoil: need 16, 17, or 21 args: 16 props [+ rho] [+ sxx syy s33 sxy]\n", 1);
      *result = -1;
      return;
    }
    {
      double buf2[21];
      int want = nRem;
      double sig4[4];
      numData = want;
      if (OPS_GetDoubleInput(&numData, buf2) < 0) { *result = -1; return; }
      for (i = 0; i < 16; ++i) props[i] = buf2[i];
      if (want >= 17) rho = buf2[16];

      thisObj->tag = tag;
      thisObj->nParam = (want >= 21) ? 21 : 17;
      thisObj->nState = 4;
      if (OPS_AllocateMaterial(thisObj) != 0) {
        OPS_Error("HardeningSoil: OPS_AllocateMaterial failed\n", 1);
        *result = -1;
        return;
      }
      for (i = 0; i < 16; ++i) thisObj->theParam[i] = props[i];
      thisObj->theParam[16] = rho;
      if (want >= 21) {
        thisObj->theParam[17] = buf2[17];
        thisObj->theParam[18] = buf2[18];
        thisObj->theParam[19] = buf2[19];
        thisObj->theParam[20] = buf2[20];
      }
      if (thisObj->cState && thisObj->tState) {
        for (i = 0; i < 4; ++i) {
          thisObj->cState[i] = 0.0;
          thisObj->tState[i] = 0.0;
        }
      }
      thisObj->matObjectPtr = 0;

      handle = HS_Create(tag, props, rho, 4);
      if (!handle) {
        OPS_Error("HardeningSoil: HS_Create failed\n", 1);
        *result = -1;
        return;
      }
      if (want >= 21) {
        sig4[0] = buf2[17]; sig4[1] = buf2[18]; sig4[2] = buf2[19]; sig4[3] = buf2[20];
        if (sig4[0] != 0.0 || sig4[1] != 0.0 || sig4[2] != 0.0 || sig4[3] != 0.0) {
          if (HS_SetCommitStress(handle, sig4, 4) != 0) {
            HS_Destroy(handle);
            OPS_Error("HardeningSoil: HS_SetCommitStress failed\n", 1);
            *result = -1;
            return;
          }
        }
      }
      if (HS_RegPut(thisObj, handle) != 0) {
        HS_Destroy(handle);
        OPS_Error("HardeningSoil: handle registration failed\n", 1);
        *result = -1;
        return;
      }
      thisObj->matObjectPtr = handle;
    }
    thisObj->matType = OPS_PLANESTRAIN_TYPE;
    /* OpenSees 3.8 WrapperND: *result==0 on success; type lives in matType */
    *result = 0;
    return;
  }

  if (!thisObj) { *result = -1; return; }

  if (*isw == ISW_DELETE) {
    handle = HS_RegErase(thisObj);
    if (handle) HS_Destroy(handle);
    thisObj->matObjectPtr = 0;
    return;
  }

  handle = hs_get_or_create(thisObj);
  if (!handle) {
    OPS_Error("HardeningSoil: missing handle (getCopy?)\n", 1);
    *result = -1;
    return;
  }

  if (*isw == ISW_COMMIT) {
    int rc = HS_CommitState(handle);
    if (rc == 0 && thisObj->cState && thisObj->tState) {
      int i;
      for (i = 0; i < thisObj->nState; ++i)
        thisObj->cState[i] = thisObj->tState[i];
    }
    *result = rc;
    return;
  }
  if (*isw == ISW_REVERT) {
    int rc = HS_RevertToLastCommit(handle);
    if (rc == 0 && thisObj->cState && thisObj->tState) {
      int i;
      for (i = 0; i < thisObj->nState; ++i)
        thisObj->tState[i] = thisObj->cState[i];
    }
    *result = rc;
    return;
  }
  if (*isw == ISW_REVERT_TO_START) {
    int rc = HS_RevertToStart(handle);
    if (rc == 0 && thisObj->cState && thisObj->tState) {
      int i;
      for (i = 0; i < thisObj->nState; ++i) {
        thisObj->cState[i] = 0.0;
        thisObj->tState[i] = 0.0;
      }
    }
    /* OpenSees analysis start wipes stress; re-seed K0 IC from theParam. */
    if (rc == 0 && thisObj->nParam >= 21) {
      double sig4[4];
      sig4[0] = thisObj->theParam[17];
      sig4[1] = thisObj->theParam[18];
      sig4[2] = thisObj->theParam[19];
      sig4[3] = thisObj->theParam[20];
      if (sig4[0] != 0.0 || sig4[1] != 0.0 || sig4[2] != 0.0 || sig4[3] != 0.0)
        rc = HS_SetCommitStress(handle, sig4, 4);
    }
    *result = rc;
    return;
  }
  if (*isw == ISW_FORM_TANG_AND_RESID) {
    double s4[4], stress4[4], tang4[16];
    int rc;
    if (!strain || !stress || !tang) { *result = -1; return; }
    strain3_to_4(strain, s4);
    rc = HS_SetTrialStrain(handle, s4, 4);
    if (rc != 0) { *result = rc; return; }
    HS_GetStress(handle, stress4, 4);
    HS_GetTangent(handle, tang4, 16);
    stress4_to_3(stress4, stress);
    tang4_to_3(tang4, tang);
    if (thisObj->tState) {
      thisObj->tState[0] = s4[0];
      thisObj->tState[1] = s4[1];
      thisObj->tState[2] = s4[2];
      thisObj->tState[3] = s4[3];
    }
    *result = 0;
    return;
  }
}
