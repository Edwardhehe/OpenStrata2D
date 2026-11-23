/* True-triaxial (axisymmetric CD) material-point driver using Geo2D MohrCoulomb_core.
 * Elastic predictor is full 3D isotropic; return-map is the same Clausen core as the DLL.
 * MohrCoulomb.dll / MohrCoulomb_mat.c only expose PlaneStrain (εzz=0) to OpenSees FE,
 * so SSPbrick/stdBrick cannot host this material. This MP path is the closest true-TX check.
 */
#include "MohrCoulomb_core.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void elastic_3d(const McProps *p, const double de[3], double s[4])
{
  double vol = de[0] + de[1] + de[2];
  s[0] += p->lam * vol + 2.0 * p->mu * de[0];
  s[1] += p->lam * vol + 2.0 * p->mu * de[1];
  s[2] += p->lam * vol + 2.0 * p->mu * de[2];
  /* s[3] txy unchanged */
}

static void copy4(double d[4], const double s[4])
{
  d[0]=s[0]; d[1]=s[1]; d[2]=s[2]; d[3]=s[3];
}

/* One CD step: impose d_eps_axial on ey; solve d_eps_lat (ex=ez) so sxx≈szz≈sig3_tgt after return-map. */
static int step_cd(const McProps *p, double s[4], double d_eps_a, double sig3_tgt,
                   double *f_out, int *yielded, double *d_eps_lat_out)
{
  double dlat = -p->nu * d_eps_a; /* elastic guess for σ3 held, εx=εz */
  double tang[9];
  int it, yld = 0;
  double f = 0.0;
  for (it = 0; it < 25; ++it) {
    double trial[4], de[3], r, dr, dlat2, r2;
    copy4(trial, s);
    de[0] = dlat; de[1] = d_eps_a; de[2] = dlat;
    elastic_3d(p, de, trial);
    mc_return_from_trial(p, trial, tang, &f, &yld);
    r = 0.5 * ((trial[0] - sig3_tgt) + (trial[2] - sig3_tgt));
    if (fabs(r) < 1.0e-3 + 1.0e-8 * fabs(sig3_tgt)) {
      copy4(s, trial);
      if (f_out) *f_out = f;
      if (yielded) *yielded = yld;
      if (d_eps_lat_out) *d_eps_lat_out = dlat;
      return 0;
    }
    /* numerical d(res)/d(dlat) */
    dlat2 = dlat + 1.0e-8;
    copy4(trial, s);
    de[0] = dlat2; de[1] = d_eps_a; de[2] = dlat2;
    elastic_3d(p, de, trial);
    mc_return_from_trial(p, trial, tang, &f, &yld);
    r2 = 0.5 * ((trial[0] - sig3_tgt) + (trial[2] - sig3_tgt));
    dr = (r2 - r) / 1.0e-8;
    if (fabs(dr) < 1.0e-20) dr = (dr >= 0 ? 1.0e-20 : -1.0e-20);
    dlat -= r / dr;
  }
  return -1;
}

int main(void)
{
  McProps props;
  double c = 20000.0, phi = 30.0, psi = 0.0, E = 30.0e6, nu = 0.3;
  double sig3 = -100000.0; /* tension + */
  double s[4] = {sig3, sig3, sig3, 0.0};
  double eps_a = 0.0, peak_q = 0.0, peak_eps = 0.0;
  double theory, phiR, f = 0.0;
  int i, yld = 0, nplast = 0;
  double d_eps = -2.0e-6;
  FILE *fp;
  const char *csv = "mc_triax_curve.csv";

  mc_props_init(&props, c, phi, psi, E, nu);
  phiR = phi * acos(-1.0) / 180.0;
  theory = 2.0 * c * cos(phiR) / (1.0 - sin(phiR))
         + 2.0 * (-sig3) * sin(phiR) / (1.0 - sin(phiR));

  fp = fopen(csv, "w");
  if (!fp) { perror("csv"); return 2; }
  fprintf(fp, "step,uy_mm,eps_a,sxx_kPa,syy_kPa,szz_kPa,q_kPa,f_Pa,yielded\n");

  printf("MC_TRUE_TRIAX_MP core=MohrCoulomb_core (same as DLL)\n");
  printf("PATH=axisymmetric_CD sigma2=sigma3 held, axial strain control\n");
  printf("PARAMS c=%.0f Pa phi=%.0f psi=%.0f E=%.0f nu=%.2f sig3=%.0f Pa\n",
         c, phi, psi, E, nu, -sig3);
  printf("THEORY_Q_kPa=%.6f\n", theory / 1000.0);

  for (i = 1; i <= 20000; ++i) {
    double dlat = 0.0, q, s1c, s3c;
    int rc = step_cd(&props, s, d_eps, sig3, &f, &yld, &dlat);
    if (rc != 0) {
      d_eps *= 0.5;
      if (fabs(d_eps) < 1.0e-10) { printf("FAIL_NESTED step=%d\n", i); break; }
      i--; continue;
    }
    eps_a += d_eps;
    /* geotech compression +: sig1_c = -min(algebraic), sig3_c = -max(algebraic) among principals */
    {
      double a = s[0], b = s[1], c3 = s[2];
      double mx = a, mn = a;
      if (b > mx) mx = b; if (c3 > mx) mx = c3;
      if (b < mn) mn = b; if (c3 < mn) mn = c3;
      s1c = -mn; /* most compressive */
      s3c = -mx; /* least compressive */
      q = s1c - s3c;
    }
    if (q > peak_q) { peak_q = q; peak_eps = eps_a; }
    if (i % 50 == 0 || i <= 3 || (yld && nplast < 3)) {
      fprintf(fp, "%d,%.6f,%.8f,%.6f,%.6f,%.6f,%.6f,%.4f,%d\n",
              i, fabs(eps_a) * 1000.0, eps_a,
              s[0] / 1000.0, s[1] / 1000.0, s[2] / 1000.0,
              q / 1000.0, f, yld);
      fflush(fp);
    }
    if (i % 200 == 0 || i <= 3) {
      printf("STEP=%d uy_mm=%.4f q=%.3f f=%.2f yld=%d sxx=%.1f syy=%.1f szz=%.1f\n",
             i, fabs(eps_a) * 1000.0, q / 1000.0, f, yld,
             s[0] / 1000.0, s[1] / 1000.0, s[2] / 1000.0);
    }
    if (yld) {
      nplast++;
      if (nplast > 100) { printf("STOP_AFTER_PLASTIC\n"); break; }
    }
  }
  fclose(fp);
  printf("PEAK_Q_kPa=%.6f THEORY_Q_kPa=%.6f REL_ERR_pct=%.4f peak_uy_mm=%.4f\n",
         peak_q / 1000.0, theory / 1000.0,
         100.0 * (peak_q - theory) / theory,
         fabs(peak_eps) * 1000.0);
  printf("AT_PEAK sxx_kPa=%.4f syy_kPa=%.4f szz_kPa=%.4f\n",
         s[0] / 1000.0, s[1] / 1000.0, s[2] / 1000.0);
  printf("DONE\n");
  return 0;
}
