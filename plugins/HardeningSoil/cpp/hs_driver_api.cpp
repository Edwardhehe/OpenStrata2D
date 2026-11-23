/* IncrementalDriver-style C ABI over HardeningSoilMaterial (no OpenSees link). */
#include "hs_driver_api.h"
#include "HardeningSoil.h"
#include <cstdio>
#include <exception>
#include <cstring>
#include <vector>

extern "C" {

void *HS_Create(int tag, const double *props16, double rho, int ntens) {
  if (!props16) return nullptr;
  try {
    return new HardeningSoilMaterial(tag, props16, rho, ntens);
  } catch (const std::exception &ex) {
    std::fprintf(stderr, "HS_Create: %s\n", ex.what());
    return nullptr;
  } catch (...) {
    return nullptr;
  }
}

void HS_Destroy(void *handle) {
  delete static_cast<HardeningSoilMaterial *>(handle);
}

int HS_SetCommitStress(void *handle, const double *stress_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !stress_ops || n != m->getOrder()) return -1;
  /* Reach into committed stress via trial+commit from zero strain with
   * a one-shot hack: use revertToStart then manually seed via public API.
   * HardeningSoilMaterial has no setStress; seed by copying through a
   * friendless path: construct temporary and use setTrialStrain after
   * exposing via getCopy internals — instead use a dedicated method if
   * available. Fallback: call private via extended API on material.
   */
  return m->setCommitStressOps(stress_ops, n);
}

int HS_SetTrialStrain(void *handle, const double *strain_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !strain_ops) return -1;
  return m->setTrialStrain(strain_ops, n);
}

int HS_GetStress(void *handle, double *stress_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !stress_ops || n != m->getOrder()) return -1;
  std::memcpy(stress_ops, m->getStress(), sizeof(double) * n);
  return 0;
}

int HS_GetStrain(void *handle, double *strain_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !strain_ops || n != m->getOrder()) return -1;
  std::memcpy(strain_ops, m->getStrain(), sizeof(double) * n);
  return 0;
}

int HS_GetTangent(void *handle, double *tang, int n2) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !tang) return -1;
  int n = m->getOrder();
  if (n2 != n * n) return -1;
  std::memcpy(tang, m->getTangent(), sizeof(double) * n2);
  return 0;
}

int HS_CommitState(void *handle) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  return m ? m->commitState() : -1;
}

int HS_RevertToLastCommit(void *handle) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  return m ? m->revertToLastCommit() : -1;
}

int HS_RevertToStart(void *handle) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  return m ? m->revertToStart() : -1;
}

int HS_GetProps(void *handle, double *props16) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !props16) return -1;
  std::memcpy(props16, m->props(), sizeof(double) * HardeningSoilMaterial::NPROPS);
  return 0;
}

} /* extern "C" */
