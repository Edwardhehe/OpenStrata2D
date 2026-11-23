/* C++ smoke: IC +100 kPa (OPS+), eyy=+1e-4 → match Fortran IncrementalDriver magnitudes. */
#include "HardeningSoil.h"
#include <cstdio>
#include <cmath>
#include <cstring>

int main() {
  double props[16] = {
    30000, 30000, 90000, 0.5,
    5.0, 25.0, 0.0, 0.2,
    100.0, 0.5, 0.9, 90000,
    0.0, 0.0,           /* alpha, Hpp → calibrate */
    1e-4, 90000/(2.0*(1.0+0.2))  /* gamma07, G0=Gur */
  };
  const double ref[4] = {102.5, 110.0, 102.5, 0.0};
  try {
    HardeningSoilMaterial mat(1, props, 1800.0, 4);
    int entries = 0, cals = 0;
    hs_alpha_hpp_cache_stats(&entries, &cals);
    if (entries != 1 || cals != 1 || mat.props()[12] <= 0.0 || mat.props()[13] <= 0.0) {
      std::printf("FAIL cache first entry=%d cals=%d alpha=%g Hpp=%g\n",
                  entries, cals, mat.props()[12], mat.props()[13]);
      return 4;
    }
    HardeningSoilMaterial again(2, props, 1900.0, 4);
    int entries2 = 0, cals2 = 0;
    hs_alpha_hpp_cache_stats(&entries2, &cals2);
    if (entries2 != 1 || cals2 != 1
        || again.props()[12] != mat.props()[12] || again.props()[13] != mat.props()[13]) {
      std::printf("FAIL cache hit entry=%d cals=%d\n", entries2, cals2);
      return 4;
    }
    double given[16];
    std::memcpy(given, props, sizeof(given));
    given[12] = 0.33;
    given[13] = 2.5;
    HardeningSoilMaterial preset(3, given, 1800.0, 4);
    hs_alpha_hpp_cache_stats(&entries2, &cals2);
    if (cals2 != 1 || preset.props()[12] != 0.33 || preset.props()[13] != 2.5) {
      std::printf("FAIL preset alpha was recalibrated cals=%d alpha=%g\n", cals2, preset.props()[12]);
      return 4;
    }
    double other[16];
    std::memcpy(other, props, sizeof(other));
    other[5] = 32.0; /* phi */
    HardeningSoilMaterial diff(4, other, 1800.0, 4);
    hs_alpha_hpp_cache_stats(&entries2, &cals2);
    if (entries2 != 2 || cals2 != 2) {
      std::printf("FAIL distinct soil did not calibrate entry=%d cals=%d\n", entries2, cals2);
      return 4;
    }
    std::printf("calibrated alpha=%g Hpp=%g cache=%d\n", mat.props()[12], mat.props()[13], entries2);
    double sig0[4] = {100.0, 100.0, 100.0, 0.0};
    if (mat.setCommitStressOps(sig0, 4) != 0) {
      std::printf("FAIL setCommitStressOps\n");
      return 1;
    }
    double eps[4] = {0, 1e-4, 0, 0}; /* OPS compression+ axial */
    if (mat.setTrialStrain(eps, 4) != 0) {
      std::printf("FAIL setTrialStrain\n");
      return 1;
    }
    const double *s = mat.getStress();
    std::printf("stress = %g %g %g %g\n", s[0], s[1], s[2], s[3]);
    mat.commitState();
    bool ok = true;
    for (int i = 0; i < 4; ++i) {
      double tol = std::max(1.0, 0.05 * std::fabs(ref[i]));
      if (std::fabs(s[i] - ref[i]) > tol) ok = false;
    }
    if (!ok) {
      std::printf("FAIL: stress mismatch vs ref [102.5,110,102.5,0]\n");
      return 3;
    }
    std::printf("smoke_cpp: OK\n");
    return 0;
  } catch (const std::exception &ex) {
    std::printf("FAIL: %s\n", ex.what());
    return 2;
  }
}
