/* IncrementalDriver-style C ABI over HardeningSoilMaterial (no OpenSees link). */
#include "hs_driver_api.h"
#include "HardeningSoil.h"
#include <cstdio>
#include <exception>
#include <cstring>
#include <mutex>
#include <unordered_map>

namespace {
std::mutex g_regMutex;
std::unordered_map<const void *, void *> g_regMap;
}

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
  try {
    delete static_cast<HardeningSoilMaterial *>(handle);
  } catch (...) {
  }
}

int HS_SetCommitStress(void *handle, const double *stress_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !stress_ops || n != m->getOrder()) return -1;
  try {
    return m->setCommitStressOps(stress_ops, n);
  } catch (...) {
    return -1;
  }
}

int HS_SetTrialStrain(void *handle, const double *strain_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !strain_ops) return -1;
  try {
    return m->setTrialStrain(strain_ops, n);
  } catch (...) {
    return -1;
  }
}

int HS_GetStress(void *handle, double *stress_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !stress_ops || n != m->getOrder()) return -1;
  try {
    std::memcpy(stress_ops, m->getStress(), sizeof(double) * n);
    return 0;
  } catch (...) {
    return -1;
  }
}

int HS_GetStrain(void *handle, double *strain_ops, int n) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !strain_ops || n != m->getOrder()) return -1;
  try {
    std::memcpy(strain_ops, m->getStrain(), sizeof(double) * n);
    return 0;
  } catch (...) {
    return -1;
  }
}

int HS_GetTangent(void *handle, double *tang, int n2) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !tang) return -1;
  int n = m->getOrder();
  if (n2 != n * n) return -1;
  try {
    std::memcpy(tang, m->getTangent(), sizeof(double) * n2);
    return 0;
  } catch (...) {
    return -1;
  }
}

int HS_CommitState(void *handle) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m) return -1;
  try {
    return m->commitState();
  } catch (...) {
    return -1;
  }
}

int HS_RevertToLastCommit(void *handle) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m) return -1;
  try {
    return m->revertToLastCommit();
  } catch (...) {
    return -1;
  }
}

int HS_RevertToStart(void *handle) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m) return -1;
  try {
    return m->revertToStart();
  } catch (...) {
    return -1;
  }
}

int HS_GetProps(void *handle, double *props16) {
  auto *m = static_cast<HardeningSoilMaterial *>(handle);
  if (!m || !props16) return -1;
  try {
    std::memcpy(props16, m->props(), sizeof(double) * HardeningSoilMaterial::NPROPS);
    return 0;
  } catch (...) {
    return -1;
  }
}

void *HS_RegFind(const void *key) {
  if (!key) return nullptr;
  try {
    std::lock_guard<std::mutex> lk(g_regMutex);
    auto it = g_regMap.find(key);
    return (it != g_regMap.end()) ? it->second : nullptr;
  } catch (...) {
    return nullptr;
  }
}

int HS_RegPut(const void *key, void *handle) {
  if (!key || !handle) return -1;
  void *stale = nullptr;
  try {
    std::lock_guard<std::mutex> lk(g_regMutex);
    auto it = g_regMap.find(key);
    if (it != g_regMap.end() && it->second != handle)
      stale = it->second;
    g_regMap[key] = handle;
  } catch (...) {
    return -1;
  }
  if (stale) HS_Destroy(stale);
  return 0;
}

void *HS_RegErase(const void *key) {
  if (!key) return nullptr;
  try {
    std::lock_guard<std::mutex> lk(g_regMutex);
    auto it = g_regMap.find(key);
    if (it == g_regMap.end()) return nullptr;
    void *h = it->second;
    g_regMap.erase(it);
    return h;
  } catch (...) {
    return nullptr;
  }
}

} /* extern "C" */
