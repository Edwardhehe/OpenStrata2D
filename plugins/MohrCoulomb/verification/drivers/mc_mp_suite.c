/* mc_mp_suite.c — Geo2D MohrCoulomb_core material-point verification suite
 * Cases: elastic, uniaxial qu, true-triaxial CD, plane-strain MP CD,
 *        pure shear, dilatancy psi=0 vs psi=phi.
 * Links same MohrCoulomb_core as MohrCoulomb.dll.
 */
#include "MohrCoulomb_core.h"
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif

static void elastic_3d(const McProps *p, const double de[3], double s[4])
{
  double vol = de[0] + de[1] + de[2];
  s[0] += p->lam * vol + 2.0 * p->mu * de[0];
  s[1] += p->lam * vol + 2.0 * p->mu * de[1];
  s[2] += p->lam * vol + 2.0 * p->mu * de[2];
}

static void copy4(double d[4], const double s[4])
{
  d[0]=s[0]; d[1]=s[1]; d[2]=s[2]; d[3]=s[3];
}

static void principals_comp(const double s[4], double *s1c, double *s3c, double *q)
{
  double a = s[0], b = s[1], c3 = s[2];
  double mx = a, mn = a;
  if (b > mx) mx = b; if (c3 > mx) mx = c3;
  if (b < mn) mn = b; if (c3 < mn) mn = c3;
  *s1c = -mn;
  *s3c = -mx;
  *q = (*s1c) - (*s3c);
}

static double theory_qu(double c, double phi_deg)
{
  double phiR = phi_deg * M_PI / 180.0;
  return 2.0 * c * cos(phiR) / (1.0 - sin(phiR));
}

static double theory_qf(double c, double phi_deg, double sig3_comp)
{
  double phiR = phi_deg * M_PI / 180.0;
  return theory_qu(c, phi_deg) + 2.0 * sig3_comp * sin(phiR) / (1.0 - sin(phiR));
}

static int step_cd_3d(const McProps *p, double s[4], double d_eps_a, double sig3_tgt,
                      double *f_out, int *yielded, double *d_eps_lat_out)
{
  double dlat = -p->nu * d_eps_a;
  double tang[9];
  int it, yld = 0;
  double f = 0.0;
  for (it = 0; it < 40; ++it) {
    double trial[4], de[3], r, dr, dlat2, r2;
    copy4(trial, s);
    de[0] = dlat; de[1] = d_eps_a; de[2] = dlat;
    elastic_3d(p, de, trial);
    mc_return_from_trial(p, trial, tang, &f, &yld);
    r = 0.5 * ((trial[0] - sig3_tgt) + (trial[2] - sig3_tgt));
    if (fabs(r) < 1.0e-3 + 1.0e-8 * (1.0 + fabs(sig3_tgt))) {
      copy4(s, trial);
      if (f_out) *f_out = f;
      if (yielded) *yielded = yld;
      if (d_eps_lat_out) *d_eps_lat_out = dlat;
      return 0;
    }
    dlat2 = dlat + 1.0e-9;
    copy4(trial, s);
    de[0] = dlat2; de[1] = d_eps_a; de[2] = dlat2;
    elastic_3d(p, de, trial);
    mc_return_from_trial(p, trial, tang, &f, &yld);
    r2 = 0.5 * ((trial[0] - sig3_tgt) + (trial[2] - sig3_tgt));
    dr = (r2 - r) / 1.0e-9;
    if (fabs(dr) < 1.0e-20) dr = (dr >= 0 ? 1.0e-20 : -1.0e-20);
    dlat -= r / dr;
  }
  return -1;
}

static int step_cd_ps(const McProps *p, double s[4], double d_eps_a, double sig3_tgt,
                      double *f_out, int *yielded, double *d_eps_x_out)
{
  double dx = -p->nu / (1.0 - p->nu) * d_eps_a;
  double tang[9];
  int it, yld = 0;
  double f = 0.0;
  for (it = 0; it < 40; ++it) {
    double trial[4], de[3], r, dr, dx2, r2;
    copy4(trial, s);
    de[0] = dx; de[1] = d_eps_a; de[2] = 0.0;
    mc_elastic_increment(p, de, trial, tang);
    mc_return_from_trial(p, trial, tang, &f, &yld);
    r = trial[0] - sig3_tgt;
    if (fabs(r) < 1.0e-3 + 1.0e-8 * (1.0 + fabs(sig3_tgt))) {
      copy4(s, trial);
      if (f_out) *f_out = f;
      if (yielded) *yielded = yld;
      if (d_eps_x_out) *d_eps_x_out = dx;
      return 0;
    }
    dx2 = dx + 1.0e-9;
    copy4(trial, s);
    de[0] = dx2; de[1] = d_eps_a; de[2] = 0.0;
    mc_elastic_increment(p, de, trial, tang);
    mc_return_from_trial(p, trial, tang, &f, &yld);
    r2 = trial[0] - sig3_tgt;
    dr = (r2 - r) / 1.0e-9;
    if (fabs(dr) < 1.0e-20) dr = (dr >= 0 ? 1.0e-20 : -1.0e-20);
    dx -= r / dr;
  }
  return -1;
}

static int run_elastic(const char *outdir)
{
  McProps p;
  double c = 20000.0, phi = 30.0, psi = 0.0, E = 30.0e6, nu = 0.3;
  double s[4] = {0}, tang[9], de[3] = {-1.0e-4, -2.0e-4, 5.0e-5};
  double s_expect[4], err_max = 0.0;
  char path[512];
  FILE *fp;
  int i, ok;

  mc_props_init(&p, c, phi, psi, E, nu);
  s_expect[0] = p.lam * (de[0] + de[1]) + 2.0 * p.mu * de[0];
  s_expect[1] = p.lam * (de[0] + de[1]) + 2.0 * p.mu * de[1];
  s_expect[2] = p.lam * (de[0] + de[1]);
  s_expect[3] = p.mu * de[2];

  mc_elastic_increment(&p, de, s, tang);
  for (i = 0; i < 4; ++i) {
    double e = fabs(s[i] - s_expect[i]);
    if (e > err_max) err_max = e;
  }
  ok = (err_max < 1.0e-6);

  snprintf(path, sizeof(path), "%s/elastic_ps.csv", outdir);
  fp = fopen(path, "w");
  if (!fp) return 2;
  fprintf(fp, "comp,numerical_Pa,theory_Pa,abs_err_Pa\n");
  fprintf(fp, "sxx,%.10e,%.10e,%.10e\n", s[0], s_expect[0], fabs(s[0]-s_expect[0]));
  fprintf(fp, "syy,%.10e,%.10e,%.10e\n", s[1], s_expect[1], fabs(s[1]-s_expect[1]));
  fprintf(fp, "szz,%.10e,%.10e,%.10e\n", s[2], s_expect[2], fabs(s[2]-s_expect[2]));
  fprintf(fp, "sxy,%.10e,%.10e,%.10e\n", s[3], s_expect[3], fabs(s[3]-s_expect[3]));
  fclose(fp);

  printf("CASE=elastic_ps max_abs_err_Pa=%.6e PASS=%d\n", err_max, ok);
  return ok ? 0 : 1;
}

static int run_cd_generic(const char *name, int plane_strain, double sig3,
                          double psi_deg, const char *outdir, double *peak_q_out,
                          double *vol_at_peak_out)
{
  McProps props;
  double c = 20000.0, phi = 30.0, E = 30.0e6, nu = 0.3;
  double s[4];
  double eps_a = 0.0, eps_v = 0.0, peak_q = 0.0, peak_eps = 0.0, vol_at_peak = 0.0;
  double theory, f = 0.0, d_eps = -1.0e-6;
  int i, yld = 0, nplast = 0;
  char path[512];
  FILE *fp;

  mc_props_init(&props, c, phi, psi_deg, E, nu);
  s[0] = sig3; s[1] = sig3; s[2] = sig3; s[3] = 0.0;
  theory = theory_qf(c, phi, -sig3);

  snprintf(path, sizeof(path), "%s/%s.csv", outdir, name);
  fp = fopen(path, "w");
  if (!fp) { perror(path); return 2; }
  fprintf(fp, "step,eps_a,eps_v,sxx_kPa,syy_kPa,szz_kPa,q_kPa,f_Pa,yielded\n");

  printf("CASE=%s psi=%.1f plane_strain=%d sig3_kPa=%.1f THEORY_Q_kPa=%.6f\n",
         name, psi_deg, plane_strain, -sig3 / 1000.0, theory / 1000.0);

  for (i = 1; i <= 40000; ++i) {
    double dlat = 0.0, q, s1c, s3c;
    int rc;
    if (plane_strain)
      rc = step_cd_ps(&props, s, d_eps, sig3, &f, &yld, &dlat);
    else
      rc = step_cd_3d(&props, s, d_eps, sig3, &f, &yld, &dlat);
    if (rc != 0) {
      d_eps *= 0.5;
      if (fabs(d_eps) < 1.0e-11) { printf("FAIL_NESTED step=%d\n", i); break; }
      i--; continue;
    }
    eps_a += d_eps;
    if (plane_strain)
      eps_v += dlat + d_eps;
    else
      eps_v += 2.0 * dlat + d_eps;
    principals_comp(s, &s1c, &s3c, &q);
    if (q > peak_q) { peak_q = q; peak_eps = eps_a; vol_at_peak = eps_v; }
    if (i % 50 == 0 || i <= 3 || (yld && nplast < 5)) {
      fprintf(fp, "%d,%.10f,%.10f,%.6f,%.6f,%.6f,%.6f,%.4f,%d\n",
              i, eps_a, eps_v,
              s[0]/1000.0, s[1]/1000.0, s[2]/1000.0,
              q/1000.0, f, yld);
    }
    if (yld) {
      nplast++;
      if (nplast > 120) break;
    }
  }
  fclose(fp);
  if (peak_q_out) *peak_q_out = peak_q;
  if (vol_at_peak_out) *vol_at_peak_out = vol_at_peak;
  printf("PEAK_Q_kPa=%.6f THEORY_Q_kPa=%.6f REL_ERR_pct=%.6f peak_eps_a=%.8f eps_v_at_peak=%.8f\n",
         peak_q/1000.0, theory/1000.0,
         100.0 * (peak_q - theory) / (theory > 0 ? theory : 1.0),
         peak_eps, vol_at_peak);
  return 0;
}

static int run_pure_shear(const char *outdir)
{
  McProps props;
  double c = 20000.0, phi = 30.0, psi = 0.0, E = 30.0e6, nu = 0.3;
  double p0 = 100000.0;
  double sig0 = -p0;
  double s[4] = {sig0, sig0, sig0, 0.0};
  double gxy = 0.0, peak_tau = 0.0, theory_tau, phiR;
  double d_g = 1.0e-6;
  double tang[9], f = 0.0;
  int i, yld = 0, nplast = 0;
  char path[512];
  FILE *fp;

  mc_props_init(&props, c, phi, psi, E, nu);
  phiR = phi * M_PI / 180.0;
  theory_tau = c * cos(phiR) + p0 * sin(phiR);

  snprintf(path, sizeof(path), "%s/pure_shear.csv", outdir);
  fp = fopen(path, "w");
  if (!fp) return 2;
  fprintf(fp, "step,gxy,tau_kPa,sxx_kPa,syy_kPa,szz_kPa,f_Pa,yielded\n");

  printf("CASE=pure_shear THEORY_TAU_kPa=%.6f (c cos+p0 sin)\n", theory_tau/1000.0);

  for (i = 1; i <= 50000; ++i) {
    double de[3] = {0.0, 0.0, d_g};
    double trial[4];
    copy4(trial, s);
    mc_elastic_increment(&props, de, trial, tang);
    mc_return_from_trial(&props, trial, tang, &f, &yld);
    copy4(s, trial);
    gxy += d_g;
    if (fabs(s[3]) > peak_tau) peak_tau = fabs(s[3]);
    if (i % 100 == 0 || i <= 3 || (yld && nplast < 5)) {
      fprintf(fp, "%d,%.10f,%.6f,%.6f,%.6f,%.6f,%.4f,%d\n",
              i, gxy, s[3]/1000.0, s[0]/1000.0, s[1]/1000.0, s[2]/1000.0, f, yld);
    }
    if (yld) {
      nplast++;
      if (nplast > 80) break;
    }
  }
  fclose(fp);
  printf("PEAK_TAU_kPa=%.6f THEORY_TAU_kPa=%.6f REL_ERR_pct=%.6f\n",
         peak_tau/1000.0, theory_tau/1000.0,
         100.0 * (peak_tau - theory_tau) / theory_tau);
  return 0;
}


/* Dilatancy: (1) regular-face return-map step (distinct principals);
 * (2) 1D confined compression ezz=exx=0 — lateral stress rises more for psi=phi. */
static int run_dilatancy(const char *outdir)
{
  McProps p0, p30;
  double E = 30.0e6, nu = 0.3, c = 20000.0, phi = 30.0;
  double trial[4], s0[4], s30[4], tang[9], f;
  double ds0[4], ds30[4], evp0, evp30, lam, mu, a, b;
  int y;
  char path[512];
  FILE *fp;
  int i;

  mc_props_init(&p0, c, phi, 0.0, E, nu);
  mc_props_init(&p30, c, phi, 30.0, E, nu);

  /* Regular face trial: s1>s2>s3 (tension+), clearly off the edge */
  trial[0] = -80000.0;   /* sxx */
  trial[1] = -450000.0;  /* syy most compressive */
  trial[2] = -180000.0;  /* szz intermediate */
  trial[3] = 0.0;
  for (i = 0; i < 4; ++i) { s0[i] = trial[i]; s30[i] = trial[i]; }
  mc_return_from_trial(&p0, s0, tang, &f, &y);
  mc_return_from_trial(&p30, s30, tang, &f, &y);
  for (i = 0; i < 3; ++i) {
    ds0[i] = trial[i] - s0[i];
    ds30[i] = trial[i] - s30[i];
  }
  lam = p0.lam; mu = p0.mu;
  a = 1.0 / (2.0 * mu);
  b = -lam / (2.0 * mu * (3.0 * lam + 2.0 * mu));
  evp0 = (a + 3.0 * b) * (ds0[0] + ds0[1] + ds0[2]);
  evp30 = (a + 3.0 * b) * (ds30[0] + ds30[1] + ds30[2]);

  snprintf(path, sizeof(path), "%s/dilatancy_face_return.csv", outdir);
  fp = fopen(path, "w");
  if (!fp) return 2;
  fprintf(fp, "psi_deg,sxx_kPa,syy_kPa,szz_kPa,tr_eps_p,region_note\n");
  fprintf(fp, "0,%.6f,%.6f,%.6f,%.10e,face_expected\n",
          s0[0]/1000.0, s0[1]/1000.0, s0[2]/1000.0, evp0);
  fprintf(fp, "30,%.6f,%.6f,%.6f,%.10e,face_expected\n",
          s30[0]/1000.0, s30[1]/1000.0, s30[2]/1000.0, evp30);
  fclose(fp);
  printf("FACE_RETURN psi0 s=(%.3f,%.3f,%.3f) tr_epsp=%.6e\n",
         s0[0]/1000.0, s0[1]/1000.0, s0[2]/1000.0, evp0);
  printf("FACE_RETURN psi30 s=(%.3f,%.3f,%.3f) tr_epsp=%.6e\n",
         s30[0]/1000.0, s30[1]/1000.0, s30[2]/1000.0, evp30);
  printf("FACE_DILAT_DELTA tr_epsp(psi30-psi0)=%.6e (expect >0 more dilation)\n",
         evp30 - evp0);

  /* 1D compression: dex=dez=0, dey<0; track lateral stress after yield */
  {
    double sA[4] = {-100000.0, -100000.0, -100000.0, 0.0};
    double sB[4] = {-100000.0, -100000.0, -100000.0, 0.0};
    double dey = -2.0e-6, eps_a = 0.0;
    double latA_at_yld = 0, latB_at_yld = 0, latA_end, latB_end;
    int yldA = 0, yldB = 0, nplast = 0;
    snprintf(path, sizeof(path), "%s/dilatancy_1d.csv", outdir);
    fp = fopen(path, "w");
    fprintf(fp, "step,eps_a,sxx_psi0_kPa,syy_psi0_kPa,sxx_psi30_kPa,syy_psi30_kPa,yld0,yld30\n");
    for (i = 1; i <= 30000; ++i) {
      double de[3] = {0.0, dey, 0.0};
      double tA[4], tB[4];
      int k;
      for (k = 0; k < 4; ++k) { tA[k] = sA[k]; tB[k] = sB[k]; }
      mc_elastic_increment(&p0, de, tA, tang);
      mc_return_from_trial(&p0, tA, tang, &f, &yldA);
      mc_elastic_increment(&p30, de, tB, tang);
      mc_return_from_trial(&p30, tB, tang, &f, &yldB);
      for (k = 0; k < 4; ++k) { sA[k] = tA[k]; sB[k] = tB[k]; }
      eps_a += dey;
      if (yldA && latA_at_yld == 0) latA_at_yld = sA[0];
      if (yldB && latB_at_yld == 0) latB_at_yld = sB[0];
      if (i % 100 == 0 || i <= 3 || (yldA && nplast < 3)) {
        fprintf(fp, "%d,%.10f,%.6f,%.6f,%.6f,%.6f,%d,%d\n",
                i, eps_a, sA[0]/1000.0, sA[1]/1000.0,
                sB[0]/1000.0, sB[1]/1000.0, yldA, yldB);
      }
      if (yldA || yldB) {
        nplast++;
        if (nplast > 2500) break;
      }
    }
    latA_end = sA[0]; latB_end = sB[0];
    fclose(fp);
    snprintf(path, sizeof(path), "%s/dilatancy_summary.csv", outdir);
    fp = fopen(path, "w");
    fprintf(fp, "metric,psi0,psi30,delta_psi30_minus_psi0,note\n");
    fprintf(fp, "face_tr_eps_p,%.10e,%.10e,%.10e,face return-map plastic vol\n",
            evp0, evp30, evp30 - evp0);
    fprintf(fp, "1d_sxx_end_kPa,%.6f,%.6f,%.6f,1D compression lateral stress (more compressive = more negative)\n",
            latA_end/1000.0, latB_end/1000.0, (latB_end - latA_end)/1000.0);
    fprintf(fp, "1d_sxx_at_yield_kPa,%.6f,%.6f,%.6f,lateral at first yield\n",
            latA_at_yld/1000.0, latB_at_yld/1000.0, (latB_at_yld - latA_at_yld)/1000.0);
    fclose(fp);
    printf("1D_COMPRESS sxx_end_psi0=%.3f sxx_end_psi30=%.3f delta=%.3f kPa\n",
           latA_end/1000.0, latB_end/1000.0, (latB_end - latA_end)/1000.0);
    printf("1D note: associated (psi=phi) should develop more compressive lateral stress if dilatancy locked.\n");
  }
  return 0;
}

int main(int argc, char **argv)
{
  const char *outdir = ".";
  double q, v;
  int fail = 0;
  if (argc >= 2) outdir = argv[1];

  printf("MC_MP_SUITE core=MohrCoulomb_core outdir=%s\n", outdir);
  fail |= run_elastic(outdir);
  fail |= run_cd_generic("uniaxial", 0, 0.0, 0.0, outdir, &q, &v);
  fail |= run_cd_generic("triax_cd", 0, -100000.0, 0.0, outdir, &q, &v);
  fail |= run_cd_generic("ps_mp_cd", 1, -100000.0, 0.0, outdir, &q, &v);
  fail |= run_pure_shear(outdir);
  fail |= run_dilatancy(outdir);
  printf("SUITE_DONE fail_bits=%d\n", fail);
  return fail ? 1 : 0;
}
