#include "HardeningSoil.h"
#include "hs_c_api.h"
#include <cmath>
#include <stdexcept>
#include <algorithm>
#include <iostream>
#include <map>
#include <mutex>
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

static AlphaHppKey makeAlphaHppKey(const double props[HardeningSoilMaterial::NPROPS]) {
  AlphaHppKey k{};
  for (int i = 0; i < HardeningSoilMaterial::NPROPS; ++i)
    k.p[i] = (i == 12 || i == 13) ? 0.0 : props[i];
  return k;
}

static std::mutex g_alphaHppMutex;
static std::map<AlphaHppKey, std::pair<double, double>> g_alphaHpp;
static int g_alphaHppCalibrations = 0;

void hs_alpha_hpp_cache_stats(int *entries, int *calibrations) {
  std::lock_guard<std::mutex> lk(g_alphaHppMutex);
  if (entries) *entries = static_cast<int>(g_alphaHpp.size());
  if (calibrations) *calibrations = g_alphaHppCalibrations;
}

static void validateAndNormalizeProps(double props[HardeningSoilMaterial::NPROPS]) {
  for (int i = 0; i < HardeningSoilMaterial::NPROPS; ++i) {
    if (!std::isfinite(props[i]))
      throw std::invalid_argument("HardeningSoil: non-finite material property");
  }
  const double e50 = props[0];
  const double eoed = props[1];
  const double eur = props[2];
  const double c = props[4];
  const double phi = props[5];
  const double psi = props[6];
  const double nu = props[7];
  const double pref = props[8];
  const double rf = props[10];
  const double gamma07 = props[14];
  double &g0 = props[15];

  if (!(e50 > 0.0 && eoed > 0.0 && eur > 0.0 && pref > 0.0))
    throw std::invalid_argument("HardeningSoil: E50/Eoed/Eur/pref must be positive");
  if (c < 0.0)
    throw std::invalid_argument("HardeningSoil: cohesion c must be >= 0");
  if (!(phi > 0.0 && phi < 90.0))
    throw std::invalid_argument("HardeningSoil: phi (deg) must be in (0, 90)");
  if (psi < 0.0 || psi > phi)
    throw std::invalid_argument("HardeningSoil: psi (deg) must be in [0, phi]");
  if (!(nu >= 0.0 && nu < 0.5))
    throw std::invalid_argument("HardeningSoil: nu must be in [0, 0.5)");
  if (!(rf > 0.0 && rf < 1.0))
    throw std::invalid_argument("HardeningSoil: Rf must be in (0, 1)");

  const double gur_ref = eur / (2.0 * (1.0 + nu));
  if (g0 < gur_ref) {
    if (gur_ref - g0 <= 1.0e-4 * gur_ref) {
      g0 = gur_ref; /* absorb G8 formatting rounding */
    } else {
      throw std::invalid_argument("HardeningSoil: G0 must be >= Eur/(2*(1+nu))");
    }
  }
  if (g0 > gur_ref && !(gamma07 > 0.0))
    throw std::invalid_argument("HardeningSoil: gamma07 must be > 0 when G0 > Gur_ref");
}

HardeningSoilMaterial::HardeningSoilMaterial(int tag, const double props[NPROPS], double rho, int ntens)
  : tag_(tag), ntens_(ntens), rho_(rho)
{
  if (!props)
    throw std::invalid_argument("HardeningSoil: props pointer is null");
  if (ntens_ != 4 && ntens_ != 6)
    throw std::invalid_argument("HardeningSoil: ntens must be 4 (PlaneStrain) or 6");
  if (!std::isfinite(rho_))
    throw std::invalid_argument("HardeningSoil: rho must be finite");
  std::memcpy(props_, props, sizeof(props_));
  validateAndNormalizeProps(props_);

  if (props_[12] <= kAlphaHppEps || props_[13] <= kAlphaHppEps) {
    const AlphaHppKey key = makeAlphaHppKey(props_);
    bool hit = false;
    {
      std::lock_guard<std::mutex> lk(g_alphaHppMutex);
      const auto found = g_alphaHpp.find(key);
      if (found != g_alphaHpp.end()) {
        props_[12] = found->second.first;
        props_[13] = found->second.second;
        hit = true;
      }
    }
    if (!hit) {
      double calProps[NPROPS];
      std::memcpy(calProps, props_, sizeof(calProps));
      calProps[12] = 0.0;
      calProps[13] = 0.0;
      int ierr = 0;
      hs_calibrate_alpha_hpp(calProps, NPROPS, &ierr);
      if (ierr != 0 || !std::isfinite(calProps[12]) || !std::isfinite(calProps[13]) ||
          calProps[12] <= 0.0 || calProps[13] <= 0.0) {
        throw std::runtime_error("HardeningSoil: alpha/Hpp calibration failed, ierr=" + std::to_string(ierr));
      }
      props_[12] = calProps[12];
      props_[13] = calProps[13];
      std::lock_guard<std::mutex> lk(g_alphaHppMutex);
      const auto res = g_alphaHpp.emplace(key, std::make_pair(props_[12], props_[13]));
      if (res.second) ++g_alphaHppCalibrations;
    }
  }
  strain_.assign(ntens_, 0.0);
  Cstrain_.assign(ntens_, 0.0);
  stress_.assign(ntens_, 0.0);
  Cstress_.assign(ntens_, 0.0);
  init_stress_.assign(ntens_, 0.0);
  init_statev_.assign(NSTATEV, 0.0);
  has_init_stress_ = false;
  fillElasticTangent_(init_tangent_);
  tangent_ = init_tangent_;
  Ctangent_ = init_tangent_;
  statev_.assign(NSTATEV, 0.0);
  Cstatev_.assign(NSTATEV, 0.0);
#ifdef GEO2D_HAVE_OPENSEES
  const int opsOrder = (ntens_ == 4) ? 3 : ntens_;
  stressVec_ = Vector(opsOrder);
  strainVec_ = Vector(opsOrder);
  tangentMat_ = Matrix(opsOrder, opsOrder);
  syncOpsViews_();
#endif
}

HardeningSoilMaterial::HardeningSoilMaterial(const HardeningSoilMaterial &o)
  : tag_(o.tag_), ntens_(o.ntens_), rho_(o.rho_), istep_(o.istep_), committed_inc_(o.committed_inc_),
    strain_(o.strain_), Cstrain_(o.Cstrain_),
    stress_(o.stress_), Cstress_(o.Cstress_),
    init_stress_(o.init_stress_), init_statev_(o.init_statev_), has_init_stress_(o.has_init_stress_),
    tangent_(o.tangent_), Ctangent_(o.Ctangent_), init_tangent_(o.init_tangent_),
    statev_(o.statev_), Cstatev_(o.Cstatev_)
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

void HardeningSoilMaterial::fillElasticTangent_(std::vector<double> &t) const {
  t.assign(ntens_ * ntens_, 0.0);
  const double eur = props_[2];
  const double nu = props_[7];
  const double lam = eur * nu / ((1.0 + nu) * (1.0 - 2.0 * nu));
  const double mu = eur / (2.0 * (1.0 + nu));
  const double d11 = lam + 2.0 * mu;
  for (int i = 0; i < 3; ++i) {
    for (int j = 0; j < 3; ++j)
      t[j * ntens_ + i] = (i == j) ? d11 : lam;
  }
  for (int i = 3; i < ntens_; ++i)
    t[i * ntens_ + i] = mu;
}

int HardeningSoilMaterial::integrateFromTrial_(const double *trial_strain) {
  if (!trial_strain) return -1;
  double dstrain[6]{};
  double s[6]{};
  double sv[NSTATEV]{};
  double dds[36]{};

  /* HS_* strain (comp+) → numgeo dstrain (comp-) */
  for (int i = 0; i < ntens_; ++i) {
    if (!std::isfinite(trial_strain[i])) return -1;
    dstrain[i] = -(trial_strain[i] - Cstrain_[i]);
    s[i] = -Cstress_[i]; /* HS_* stress+ → numgeo stress- */
  }
  std::memcpy(sv, Cstatev_.data(), sizeof(double) * NSTATEV);

  int ierr = 0;
  const int trial_inc = committed_inc_ + 1;
  hs_integrate(s, sv, dds, dstrain,
               /*time*/ 0.0, /*dtime*/ 1.0,
               ntens_, NSTATEV, props_, NPROPS, istep_, trial_inc, &ierr);
  if (ierr != 0) {
    std::cerr << "HardeningSoil: hs_integrate ierr=" << ierr << "\n";
    return -1;
  }
  for (int i = 0; i < ntens_; ++i) {
    if (!std::isfinite(s[i])) return -1;
  }
  for (int i = 0; i < ntens_ * ntens_; ++i) {
    if (!std::isfinite(dds[i])) return -1;
  }

  flipSignInPlace_(s, ntens_); /* back to HS_* compression+ */
  std::memcpy(strain_.data(), trial_strain, sizeof(double) * ntens_);
  std::memcpy(stress_.data(), s, sizeof(double) * ntens_);
  std::memcpy(statev_.data(), sv, sizeof(double) * NSTATEV);
  std::memcpy(tangent_.data(), dds, sizeof(double) * ntens_ * ntens_);
  return 0;
}

#ifndef GEO2D_HAVE_OPENSEES

int HardeningSoilMaterial::setTrialStrain(const double *strain, int n) {
  if (n != ntens_ || !strain) return -1;
  return integrateFromTrial_(strain);
}

int HardeningSoilMaterial::commitState() {
  Cstrain_ = strain_;
  Cstress_ = stress_;
  Cstatev_ = statev_;
  Ctangent_ = tangent_;
  ++committed_inc_;
  return 0;
}

int HardeningSoilMaterial::revertToLastCommit() {
  strain_ = Cstrain_;
  stress_ = Cstress_;
  statev_ = Cstatev_;
  tangent_ = Ctangent_;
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
    committed_inc_ = 1;
  } else {
    std::fill(stress_.begin(), stress_.end(), 0.0);
    std::fill(Cstress_.begin(), Cstress_.end(), 0.0);
    std::fill(statev_.begin(), statev_.end(), 0.0);
    std::fill(Cstatev_.begin(), Cstatev_.end(), 0.0);
    committed_inc_ = 0;
  }
  tangent_ = init_tangent_;
  Ctangent_ = init_tangent_;
  istep_ = 1;
  return 0;
}

NDMaterial *HardeningSoilMaterial::getCopy(const char *) {
  return new HardeningSoilMaterial(*this);
}

#else
/* Full OpenSees overrides implemented when GEO2D_HAVE_OPENSEES + headers available. */
void HardeningSoilMaterial::syncOpsViews_() {
  if (ntens_ == 4) {
    /* OpenSees PlaneStrain uses 3 tension-positive components [11, 22, 12]. */
    static const int ix[3] = {0, 1, 3};
    for (int i = 0; i < 3; ++i) {
      stressVec_(i) = -stress_[ix[i]];
      strainVec_(i) = -strain_[ix[i]];
    }
    for (int j = 0; j < 3; ++j)
      for (int i = 0; i < 3; ++i)
        tangentMat_(i, j) = tangent_[ix[j] * 4 + ix[i]];
  } else {
    for (int i = 0; i < ntens_; ++i) {
      stressVec_(i) = -stress_[i];
      strainVec_(i) = -strain_[i];
    }
    for (int j = 0; j < ntens_; ++j)
      for (int i = 0; i < ntens_; ++i)
        tangentMat_(i, j) = tangent_[j * ntens_ + i];
  }
}

int HardeningSoilMaterial::setTrialStrain(const Vector &v) {
  const int opsOrder = (ntens_ == 4) ? 3 : ntens_;
  if (v.Size() != opsOrder) return -1;
  double trial[6]{};
  if (ntens_ == 4) {
    trial[0] = -v(0);
    trial[1] = -v(1);
    trial[2] = 0.0;
    trial[3] = -v(2);
  } else {
    for (int i = 0; i < ntens_; ++i) trial[i] = -v(i);
  }
  int rc = integrateFromTrial_(trial);
  if (rc == 0) syncOpsViews_();
  return rc;
}
const Vector &HardeningSoilMaterial::getStress() { return stressVec_; }
const Matrix &HardeningSoilMaterial::getTangent() { return tangentMat_; }
const Vector &HardeningSoilMaterial::getStrain() { return strainVec_; }
int HardeningSoilMaterial::commitState() {
  Cstrain_ = strain_;
  Cstress_ = stress_;
  Cstatev_ = statev_;
  Ctangent_ = tangent_;
  ++committed_inc_;
  return 0;
}
int HardeningSoilMaterial::revertToLastCommit() {
  strain_ = Cstrain_;
  stress_ = Cstress_;
  statev_ = Cstatev_;
  tangent_ = Ctangent_;
  syncOpsViews_();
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
    committed_inc_ = 1;
  } else {
    std::fill(stress_.begin(), stress_.end(), 0.0);
    std::fill(Cstress_.begin(), Cstress_.end(), 0.0);
    std::fill(statev_.begin(), statev_.end(), 0.0);
    std::fill(Cstatev_.begin(), Cstatev_.end(), 0.0);
    committed_inc_ = 0;
  }
  tangent_ = init_tangent_;
  Ctangent_ = init_tangent_;
  istep_ = 1;
  syncOpsViews_();
  return 0;
}
NDMaterial *HardeningSoilMaterial::getCopy() { return new HardeningSoilMaterial(*this); }
NDMaterial *HardeningSoilMaterial::getCopy(const char *) { return getCopy(); }
const char *HardeningSoilMaterial::getType() const { return (ntens_ == 4) ? "PlaneStrain" : "ThreeDimensional"; }
int HardeningSoilMaterial::getOrder() const { return (ntens_ == 4) ? 3 : ntens_; }
void HardeningSoilMaterial::Print(OPS_Stream &s, int) {
  s << "HardeningSoil tag=" << tag_ << " ntens=" << ntens_ << "\n";
}
#endif

int HardeningSoilMaterial::setCommitStressOps(const double *stress_ops, int n) {
  if (n != ntens_ || !stress_ops) return -1;
  for (int i = 0; i < ntens_; ++i) {
    if (!std::isfinite(stress_ops[i])) return -1;
  }
  if ((int)init_stress_.size() != ntens_) init_stress_.assign(ntens_, 0.0);
  if ((int)init_statev_.size() != NSTATEV) init_statev_.assign(NSTATEV, 0.0);

  /* Reset strain/statev and increment counter before zero-strain K0 warmup so
   * stale history never leaks into gammapss0 / pp0 / BRICK initialization. */
  std::fill(strain_.begin(), strain_.end(), 0.0);
  std::fill(Cstrain_.begin(), Cstrain_.end(), 0.0);
  std::fill(statev_.begin(), statev_.end(), 0.0);
  std::fill(Cstatev_.begin(), Cstatev_.end(), 0.0);
  committed_inc_ = 0;
  istep_ = 1;
  std::memcpy(Cstress_.data(), stress_ops, sizeof(double) * ntens_);
  std::memcpy(stress_.data(), stress_ops, sizeof(double) * ntens_);

  double zero_strain[6]{};
  if (integrateFromTrial_(zero_strain) != 0) return -1;
  /* Keep warmup-consistent (stress_, statev_, tangent_) so Cstress_ and Cstatev_ never contradict. */
  Cstrain_ = strain_;
  Cstress_ = stress_;
  Cstatev_ = statev_;
  Ctangent_ = tangent_;
  init_stress_ = stress_;
  init_statev_ = statev_;
  init_tangent_ = tangent_;
  has_init_stress_ = true;
  committed_inc_ = 1;
#ifdef GEO2D_HAVE_OPENSEES
  syncOpsViews_();
#endif
  return 0;
}
