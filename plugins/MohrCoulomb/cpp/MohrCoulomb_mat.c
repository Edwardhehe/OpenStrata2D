/* OpenSees C nDMaterial plugin: MohrCoulomb (PlaneStrain via WrapperNDMaterial).
 *
 * nDMaterial MohrCoulomb $tag $c $phiDeg $psiDeg $E $nu $rho [$sxx $syy $szz $sxy]
 *
 * WrapperNDMaterial PlaneStrain uses 3 Voigt components [11,22,12].
 * Internally we keep σzz (εzz=0) in state.
 *
 * Tip/edge: Clausen-style face / edge / apex (see MohrCoulomb_core.c).
 * Incremental: σ_trial = σ_commit + C:Δε, then return-map.
 */
#include "mc_elementAPI.h"
#include "MohrCoulomb_core.h"
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <math.h>

static int g_mc_banner = 0;

/* Param: c, phi_deg, psi_deg, E, nu, rho [, sxx,syy,szz,sxy] */
/* State (nState=8):
 *  0..2 strain exx,eyy,gxy (committed / trial)
 *  3..6 stress sxx,syy,szz,txy
 *  7    yield f (Pa)
 */

static void fill_props(const matObj *obj, McProps *p)
{
  mc_props_init(p,
                obj->theParam[0],
                obj->theParam[1],
                obj->theParam[2],
                obj->theParam[3],
                obj->theParam[4]);
}

static void apply_init_stress(matObj *obj)
{
  if (!obj || !obj->cState || obj->nParam < 10) return;
  obj->cState[3] = obj->theParam[6];
  obj->cState[4] = obj->theParam[7];
  obj->cState[5] = obj->theParam[8];
  obj->cState[6] = obj->theParam[9];
  if (obj->tState) {
    obj->tState[3] = obj->cState[3];
    obj->tState[4] = obj->cState[4];
    obj->tState[5] = obj->cState[5];
    obj->tState[6] = obj->cState[6];
  }
}

MC_OPS_EXPORT void
MohrCoulomb(matObj *thisObj, modelState *model, double *strain, double *tang,
            double *stress, int *isw, int *result)
{
  int i;
  (void)model;
  *result = 0;

  if (*isw == ISW_INIT) {
    int tag = 0;
    int numData = 1;
    int nRem;
    double buf[10];
    int want;

    if (g_mc_banner == 0) {
      OPS_Error("MohrCoulomb nDMaterial (Geo2D) — PlaneStrain C plugin\n", 1);
      g_mc_banner = 1;
    }

    if (OPS_GetIntInput(&numData, &tag) < 0) { *result = -1; return; }

    nRem = OPS_GetNumRemainingInputArgs();
    if (nRem != 6 && nRem != 10) {
      OPS_Error("MohrCoulomb: need 6 or 10 args: c phi(deg) psi(deg) E nu rho [sxx syy szz sxy]\n", 1);
      *result = -1;
      return;
    }
    want = nRem;
    numData = want;
    if (OPS_GetDoubleInput(&numData, buf) < 0) { *result = -1; return; }
    for (i = 0; i < want; ++i) {
      if (!isfinite(buf[i])) {
        OPS_Error("MohrCoulomb: non-finite input parameter\n", 1);
        *result = -1;
        return;
      }
    }
    if (buf[0] < 0.0 || buf[1] < 0.0 || buf[1] >= 90.0 || buf[2] < 0.0 || buf[2] > buf[1] ||
        buf[3] <= 0.0 || buf[4] < 0.0 || buf[4] >= 0.5) {
      OPS_Error("MohrCoulomb: invalid parameter range (need c>=0, 0<=phi<90, 0<=psi<=phi, E>0, 0<=nu<0.5)\n", 1);
      *result = -1;
      return;
    }

    thisObj->tag = tag;
    thisObj->nParam = want;
    thisObj->nState = 8;
    if (OPS_AllocateMaterial(thisObj) != 0) {
      OPS_Error("MohrCoulomb: OPS_AllocateMaterial failed\n", 1);
      *result = -1;
      return;
    }
    for (i = 0; i < want; ++i) thisObj->theParam[i] = buf[i];
    for (i = 0; i < 8; ++i) {
      thisObj->cState[i] = 0.0;
      thisObj->tState[i] = 0.0;
    }
    apply_init_stress(thisObj);
    thisObj->matObjectPtr = 0;
    thisObj->matType = OPS_PLANESTRAIN_TYPE;
    *result = 0;
    return;
  }

  if (!thisObj) { *result = -1; return; }

  if (*isw == ISW_DELETE) {
    return;
  }

  if (*isw == ISW_COMMIT) {
    if (thisObj->cState && thisObj->tState)
      for (i = 0; i < thisObj->nState; ++i)
        thisObj->cState[i] = thisObj->tState[i];
    return;
  }
  if (*isw == ISW_REVERT) {
    if (thisObj->cState && thisObj->tState)
      for (i = 0; i < thisObj->nState; ++i)
        thisObj->tState[i] = thisObj->cState[i];
    return;
  }
  if (*isw == ISW_REVERT_TO_START) {
    if (thisObj->cState && thisObj->tState) {
      for (i = 0; i < thisObj->nState; ++i) {
        thisObj->cState[i] = 0.0;
        thisObj->tState[i] = 0.0;
      }
      apply_init_stress(thisObj);
    }
    return;
  }

  if (*isw == ISW_FORM_TANG_AND_RESID) {
    McProps props;
    double stress4[4];
    double dstrain[3];
    double f = 0.0;
    int yielded = 0;
    if (!strain || !stress || !tang || !thisObj->theParam || !thisObj->cState) {
      *result = -1;
      return;
    }

    fill_props(thisObj, &props);

    /* Incremental from committed state */
    dstrain[0] = strain[0] - thisObj->cState[0];
    dstrain[1] = strain[1] - thisObj->cState[1];
    dstrain[2] = strain[2] - thisObj->cState[2];
    stress4[0] = thisObj->cState[3];
    stress4[1] = thisObj->cState[4];
    stress4[2] = thisObj->cState[5];
    stress4[3] = thisObj->cState[6];

    mc_elastic_increment(&props, dstrain, stress4, tang);
    mc_return_from_trial(&props, stress4, tang, &f, &yielded);

    stress[0] = stress4[0];
    stress[1] = stress4[1];
    stress[2] = stress4[3]; /* txy */

    if (thisObj->tState) {
      thisObj->tState[0] = strain[0];
      thisObj->tState[1] = strain[1];
      thisObj->tState[2] = strain[2];
      thisObj->tState[3] = stress4[0];
      thisObj->tState[4] = stress4[1];
      thisObj->tState[5] = stress4[2];
      thisObj->tState[6] = stress4[3];
      thisObj->tState[7] = f;
    }
    *result = 0;
    return;
  }
}