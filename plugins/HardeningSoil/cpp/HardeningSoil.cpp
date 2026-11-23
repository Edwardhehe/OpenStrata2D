#include "HardeningSoil.h"
#include "hs_c_api.h"
#include <cmath>
#include <stdexcept>
#include <algorithm>
#include <iostream>
#include <map>
#include <utility>

constexpr double kAlphaHppEps = 1.0e-6;

/// <summary>同一组土参数只校准一次。K0 初应力按单元复制材料时，alpha/Hpp 与初应力无关。</summary>
struct AlphaHppKey {
  double p[HardeningSoilMaterial::NPROPS];
  bool operator<(const AlphaHppKey &o) const {
    for (int i = 0; i < HardeningSoilMaterial::NPROPS; ++i) {
      if (i == 12 || i == 13) continue;
      if (p[i] < o.p[i]) return true;
      if (p[i] > o.p[i]) return false;
    }
    return false;
  }
};

AlphaHppKey makeAlphaHppKey(const double props[HardeningSoilMaterial::NPROPS]) {
  AlphaHppKey k{};
  for (int i = 0; i < HardeningSoilMaterial::NPROPS; ++i)
    k.p[i] = (i == 12 || i == 13) ? 0.0 : props[i];
  return k;
}

std::map<AlphaHppKey, std::pair<double, double>> g_alphaHpp;
int g_alphaHppCalibrations = 0;

void hs_alpha_hpp_cache_stats(int *entries, int *calibrations) {
  if (entries) *entries = static_cast<int>(g_alphaHpp.size());
  if (calibrations) *calibrations = g_alphaHppCalibrations;
}

HardeningSoilMaterial::HardeningSoilMaterial(int tag, const double props[NPROPS], double rho, int ntens)
  : tag_(tag), ntens_(ntens), rho_(rho)
{
  if (ntens_ != 4 && ntens_ != 6)
    throw std::invalid_argument("HardeningSoil: ntens must be 4 (PlaneStrain) or 6");
  std::memcpy(props_, props, sizeof(props_));
  if (props_[12] <= kAlphaHppEps && props_[13] <= kAlphaHppEps) {
    const AlphaHppKey key = makeAlphaHppKey(props_);
    const auto found = g_alphaHpp.find(key);
    if (found != g_alphaHpp.end()) {
      props_[12] = found->second.first;
      props_[13] = found->second.second;
    } else {
      int ierr = 0;
      hs_calibrate_alpha_hpp(props_, NPROPS, &ierr);
      if (ierr != 0)
        throw std::runtime_error("HardeningSoil: alpha/Hpp calibration failed, ierr=" + std::to_string(ierr));
      g_alphaHpp.emplace(key, std::make_pair(props_[12], props_[13]));
      ++g_alphaHppCalibrations;
    }
  }
  strain_.assign(ntens_, 0.0);
  Cstrain_.assign(ntens_, 0.0);
  stress_.assign(ntens_, 0.0);
  Cstress_.assign(ntens_, 0.0);
  init_stress_.assign(ntens_, 0.0);
  init_statev_.assign(NSTATEV, 0.0);
  has_init_stress_ = false;
  tangent_.assign(ntens_ * ntens_, 0.0);
  statev_.assign(NSTATEV, 0.0);
  Cstatev_.assign(NSTATEV, 0.0);
#ifdef GEO2D_HAVE_OPENSEES
  stressVec_ = Vector(ntens_);
  strainVec_ = Vector(ntens_);
  tangentMat_ = Matrix(ntens_, ntens_);
#endif
}

HardeningSoilMaterial::HardeningSoilMaterial(const HardeningSoilMaterial &o)
  : tag_(o.tag_), ntens_(o.ntens_), rho_(o.rho_), istep_(o.istep_), iinc_(o.iinc_),
    strain_(o.strain_), Cstrain_(o.Cstrain_),
    stress_(o.stress_), Cstress_(o.Cstress_),
    init_stress_(o.init_stress_), init_statev_(o.init_statev_), has_init_stress_(o.has_init_stress_),
    tangent_(o.tangent_), statev_(o.statev_), Cstatev_(o.Cstatev_)
{
  std::memcpy(props_, o.props_, sizeof(props_));
#ifdef GEO2D_HAVE_OPENSEES
  stressVec_ = o.stressVec_;
  strainVec_ = o.strainVec_;
  tangentMat_ = o.tangentMat_;
#endif
}

void HardeningSoilMaterial::flipSignInPlace_(double *a, int n) const {
  for (int i = 0; i < n; ++i) a[i] = -a[i];
}

int HardeningSoilMaterial::integrateFromTrial_() {
  /* HS_* strain (comp+) → numgeo dstrain (comp-) */
  std::vector<double> dstrain(ntens_);
  for (int i = 0; i < ntens_; ++i)
    dstrain[i] = -(strain_[i] - Cstrain_[i]);

  std::vector<double> s = Cstress_;
  flipSignInPlace_(s.data(), ntens_); /* HS_* stress+ → numgeo stress- */

  std::vector<double> sv = Cstatev_;
  std::vector<double> dds(ntens_ * ntens_, 0.0);
  int ierr = 0;
  ++iinc_;
  hs_integrate(s.data(), sv.data(), dds.data(), dstrain.data(),
               /*time*/ 0.0, /*dtime*/ 1.0,
               ntens_, NSTATEV, props_, NPROPS, istep_, iinc_, &ierr);
  if (ierr != 0) {
    std::cerr << "HardeningSoil: hs_integrate ierr=" << ierr << "\n";
    return -1;
  }

  flipSignInPlace_(s.data(), ntens_); /* back to HS_* compression+ */
  stress_ = s;
  statev_ = sv;
  /* Tangent: sign flip on both stress and strain → same numerical tangent */
  tangent_ = dds;
  return 0;
}

#ifndef GEO2D_HAVE_OPENSEES

int HardeningSoilMaterial::setTrialStrain(const double *strain, int n) {
  if (n != ntens_) return -1;
  std::memcpy(strain_.data(), strain, sizeof(double) * ntens_);
  return integrateFromTrial_();
}

int HardeningSoilMaterial::commitState() {
  Cstrain_ = strain_;
  Cstress_ = stress_;
  Cstatev_ = statev_;
  return 0;
}

int HardeningSoilMaterial::revertToLastCommit() {
  strain_ = Cstrain_;
  stress_ = Cstress_;
  statev_ = Cstatev_;
  return 0;
}

int HardeningSoilMaterial::revertToStart() {
  std::fill(strain_.begin(), strain_.end(), 0.0);
  std::fill(Cstrain_.begin(), Cstrain_.end(), 0.0);
  if (has_init_stress_) {
    stress_ = init_stress_;
    Cstress_ = init_stress_;
    statev_ = init_statev_;
    Cstatev_ = init_statev_;
  } else {
    std::fill(stress_.begin(), stress_.end(), 0.0);
    std::fill(Cstress_.begin(), Cstress_.end(), 0.0);
    std::fill(statev_.begin(), statev_.end(), 0.0);
    std::fill(Cstatev_.begin(), Cstatev_.end(), 0.0);
  }
  std::fill(tangent_.begin(), tangent_.end(), 0.0);
  iinc_ = 0;
  istep_ = 1;
  return 0;
}

NDMaterial *HardeningSoilMaterial::getCopy(const char *) {
  return new HardeningSoilMaterial(*this);
}

#else
/* Full OpenSees overrides implemented when GEO2D_HAVE_OPENSEES + headers available. */
int HardeningSoilMaterial::setTrialStrain(const Vector &v) {
  if (v.Size() != ntens_) return -1;
  for (int i = 0; i < ntens_; ++i) strain_[i] = v(i);
  int rc = integrateFromTrial_();
  for (int i = 0; i < ntens_; ++i) {
    stressVec_(i) = stress_[i];
    strainVec_(i) = strain_[i];
  }
  for (int j = 0; j < ntens_; ++j)
    for (int i = 0; i < ntens_; ++i)
      tangentMat_(i, j) = tangent_[j * ntens_ + i];
  return rc;
}
const Vector &HardeningSoilMaterial::getStress() { return stressVec_; }
const Matrix &HardeningSoilMaterial::getTangent() { return tangentMat_; }
const Vector &HardeningSoilMaterial::getStrain() { return strainVec_; }
int HardeningSoilMaterial::commitState() {
  Cstrain_ = strain_; Cstress_ = stress_; Cstatev_ = statev_; return 0;
}
int HardeningSoilMaterial::revertToLastCommit() {
  strain_ = Cstrain_; stress_ = Cstress_; statev_ = Cstatev_; return 0;
}
int HardeningSoilMaterial::revertToStart() {
  std::fill(strain_.begin(), strain_.end(), 0.0);
  std::fill(Cstrain_.begin(), Cstrain_.end(), 0.0);
  if (has_init_stress_) {
    stress_ = init_stress_;
    Cstress_ = init_stress_;
    statev_ = init_statev_;
    Cstatev_ = init_statev_;
  } else {
    std::fill(stress_.begin(), stress_.end(), 0.0);
    std::fill(Cstress_.begin(), Cstress_.end(), 0.0);
    std::fill(statev_.begin(), statev_.end(), 0.0);
    std::fill(Cstatev_.begin(), Cstatev_.end(), 0.0);
  }
  std::fill(tangent_.begin(), tangent_.end(), 0.0);
  iinc_ = 0;
  istep_ = 1;
  return 0;
}
NDMaterial *HardeningSoilMaterial::getCopy() { return new HardeningSoilMaterial(*this); }
NDMaterial *HardeningSoilMaterial::getCopy(const char *) { return getCopy(); }
const char *HardeningSoilMaterial::getType() const { return "PlaneStrain"; }
int HardeningSoilMaterial::getOrder() const { return ntens_; }
void HardeningSoilMaterial::Print(OPS_Stream &s, int) {
  s << "HardeningSoil tag=" << tag_ << " ntens=" << ntens_ << "\n";
}
#endif

int HardeningSoilMaterial::setCommitStressOps(const double *stress_ops, int n) {
  if (n != ntens_ || !stress_ops) return -1;
  if ((int)init_stress_.size() != ntens_) init_stress_.assign(ntens_, 0.0);
  if ((int)init_statev_.size() != NSTATEV) init_statev_.assign(NSTATEV, 0.0);
  std::memcpy(init_stress_.data(), stress_ops, sizeof(double) * ntens_);
  has_init_stress_ = true;
  std::memcpy(Cstress_.data(), stress_ops, sizeof(double) * ntens_);
  std::memcpy(stress_.data(), stress_ops, sizeof(double) * ntens_);
  /* Warm up statev at zero strain. numgeo HS bricks keep module-level state;
   * without this, multi-GP/multi-element K0 IC corrupts stress on later forms. */
  std::fill(strain_.begin(), strain_.end(), 0.0);
  if (integrateFromTrial_() != 0) return -1;
  Cstrain_ = strain_;
  Cstress_ = stress_;
  Cstatev_ = statev_;
  init_statev_ = Cstatev_;
  /* Re-seed exact IC stress (warmup should not drift; keep exact overburden). */
  std::memcpy(init_stress_.data(), stress_ops, sizeof(double) * ntens_);
  std::memcpy(Cstress_.data(), stress_ops, sizeof(double) * ntens_);
  std::memcpy(stress_.data(), stress_ops, sizeof(double) * ntens_);
  return 0;
}
