#pragma once
/*
 * Geo2D HardeningSoil NDMaterial skeleton.
 * Calls Fortran hardening_soil_MN_bricks via hs_c_api (ISO_C_BINDING).
 *
 * Sign convention bridge:
 *   OpenSees element (HardeningSoil_mat.c): tension POSITIVE
 *   this HS_* API:                          compression POSITIVE
 *   numgeo Fortran HS:                      compression NEGATIVE
 * The element flip is only in strain3_to_4 / stress4_to_3.
 * integrateFromTrial_ still maps this API onto Fortran.
 *
 * Voigt layout (ntens=4 PlaneStrain): [11, 22, 33, 12]
 * Full 3D (ntens=6):                  [11, 22, 33, 12, 13, 23]
 * nstatev = 73; nprops = 16 (alpha/Hpp calibrated at construction).
 */
#include <string>
#include <vector>
#include <cstring>

#ifndef GEO2D_HAVE_OPENSEES
/* Standalone compile: minimal NDMaterial-shaped interface for skeleton/smoke. */
class NDMaterial {
public:
  virtual ~NDMaterial() = default;
  virtual int setTrialStrain(const double *strain, int n) = 0;
  virtual const double *getStress() = 0;
  virtual const double *getTangent() = 0;
  virtual const double *getStrain() = 0;
  virtual int commitState() = 0;
  virtual int revertToLastCommit() = 0;
  virtual int revertToStart() = 0;
  virtual NDMaterial *getCopy(const char *code = nullptr) = 0;
  virtual const char *getType() const = 0;
  virtual int getOrder() const = 0;
};
#else
#include <NDMaterial.h>
#include <Vector.h>
#include <Matrix.h>
#include <ID.h>
#endif

void hs_alpha_hpp_cache_stats(int *entries, int *calibrations);

class HardeningSoilMaterial final : public NDMaterial {
public:
  static constexpr int NPROPS = 16;
  static constexpr int NSTATEV = 73;

  /* props[16] in Fortran order; rho for FE mass (not passed to Fortran).
   * Calibrates alpha/Hpp if both ~0. ntens=4 (PlaneStrain) or 6. */
  HardeningSoilMaterial(int tag, const double props[NPROPS], double rho, int ntens = 4);
  HardeningSoilMaterial(const HardeningSoilMaterial &other);
  ~HardeningSoilMaterial() override = default;

#ifndef GEO2D_HAVE_OPENSEES
  int setTrialStrain(const double *strain, int n) override;
  const double *getStress() override { return stress_.data(); }
  const double *getTangent() override { return tangent_.data(); }
  const double *getStrain() override { return strain_.data(); }
  int commitState() override;
  int revertToLastCommit() override;
  int revertToStart() override;
  NDMaterial *getCopy(const char *code = nullptr) override;
  const char *getType() const override { return "HardeningSoil"; }
  int getOrder() const override { return ntens_; }
#else
  int setTrialStrain(const Vector &v) override;
  const Vector &getStress() override;
  const Matrix &getTangent() override;
  const Vector &getStrain() override;
  int commitState() override;
  int revertToLastCommit() override;
  int revertToStart() override;
  NDMaterial *getCopy() override;
  NDMaterial *getCopy(const char *code) override;
  const char *getType() const override;
  int getOrder() const override;
  void Print(OPS_Stream &s, int flag = 0) override;
#endif

  int tag() const { return tag_; }
  double rho() const { return rho_; }
  const double *props() const { return props_; }
  const double *statev() const { return statev_.data(); }

  /* Seed committed stress in the HS_* compression-positive convention. */
  int setCommitStressOps(const double *stress_ops, int n);

private:
  int integrateFromTrial_(const double *trial_strain);
  void flipSignInPlace_(double *a, int n) const;
  void fillElasticTangent_(std::vector<double> &t) const;
#ifdef GEO2D_HAVE_OPENSEES
  void syncOpsViews_();
#endif

  int tag_ = 0;
  int ntens_ = 4;
  double rho_ = 0.0;
  double props_[NPROPS]{};
  int istep_ = 1;
  int committed_inc_ = 0;

  std::vector<double> strain_, Cstrain_;
  std::vector<double> stress_, Cstress_;
  std::vector<double> init_stress_; /* K0 IC; survive revertToStart */
  std::vector<double> init_statev_; /* statev after IC warmup */
  bool has_init_stress_ = false;
  std::vector<double> tangent_, Ctangent_, init_tangent_;
  std::vector<double> statev_, Cstatev_;

#ifdef GEO2D_HAVE_OPENSEES
  Vector stressVec_;
  Vector strainVec_;
  Matrix tangentMat_;
#endif
};
