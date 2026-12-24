#include "MohrCoulomb_core.h"
#include <math.h>
#include <string.h>

#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif

#define MC_FTOL 1.0e-9
#define MC_EDGE_REL 1.0e-6

void mc_props_init(McProps *p, double c, double phi_deg, double psi_deg, double E, double nu)
{
  double phi_clamped = isfinite(phi_deg) ? phi_deg : 0.0;
  double psi_clamped = isfinite(psi_deg) ? psi_deg : 0.0;
  if (phi_clamped < 0.0) phi_clamped = 0.0;
  if (phi_clamped > 89.9) phi_clamped = 89.9;
  if (psi_clamped < 0.0) psi_clamped = 0.0;
  if (psi_clamped > phi_clamped) psi_clamped = phi_clamped;

  p->c = (isfinite(c) && c > 0.0) ? c : 0.0;
  p->phi = phi_clamped * M_PI / 180.0;
  p->psi = psi_clamped * M_PI / 180.0;
  p->E = (isfinite(E) && E > 1.0) ? E : 1.0;
  p->nu = isfinite(nu) ? nu : 0.0;
  if (p->nu < 0.0) p->nu = 0.0;
  if (p->nu > 0.4999) p->nu = 0.4999;
  p->lam = p->E * p->nu / ((1.0 + p->nu) * (1.0 - 2.0 * p->nu));
  p->mu = p->E / (2.0 * (1.0 + p->nu));
}

static void eigen3_sym(double sxx, double syy, double szz, double txy,
                       double prin[3], double vec[3][3])
{
  double diff = sxx - syy;
  double r = sqrt(0.25 * diff * diff + txy * txy);
  double mid = 0.5 * (sxx + syy);
  double sp = mid + r;
  double sm = mid - r;
  double c, s, nrm;
  if (r > 1.0e-14 * (fabs(mid) + fabs(txy) + 1.0)) {
    double vx = txy;
    double vy = sp - sxx;
    nrm = sqrt(vx * vx + vy * vy);
    if (nrm < 1.0e-30) { vx = 1.0; vy = 0.0; nrm = 1.0; }
    c = vx / nrm;
    s = vy / nrm;
  } else {
    c = 1.0;
    s = 0.0;
  }
  {
    double vals[3] = { sp, sm, szz };
    double dirs[3][3] = {
      { c, s, 0.0 },
      { -s, c, 0.0 },
      { 0.0, 0.0, 1.0 }
    };
    int order[3] = { 0, 1, 2 };
    int i, j;
    for (i = 0; i < 2; ++i)
      for (j = i + 1; j < 3; ++j)
        if (vals[order[j]] > vals[order[i]]) {
          int tmp = order[i];
          order[i] = order[j];
          order[j] = tmp;
        }
    for (i = 0; i < 3; ++i) {
      prin[i] = vals[order[i]];
      vec[i][0] = dirs[order[i]][0];
      vec[i][1] = dirs[order[i]][1];
      vec[i][2] = dirs[order[i]][2];
    }
  }
}

double mc_yield_f(const double stress4[4], double c, double phi_rad)
{
  double prin[3], vec[3][3];
  double s1, s3, sp, cp;
  eigen3_sym(stress4[0], stress4[1], stress4[2], stress4[3], prin, vec);
  s1 = prin[0];
  s3 = prin[2];
  sp = sin(phi_rad);
  cp = cos(phi_rad);
  return 0.5 * (s1 - s3) + 0.5 * (s1 + s3) * sp - c * cp;
}

static void elastic_tang_ps(const McProps *p, double tang3[9])
{
  double d11 = p->lam + 2.0 * p->mu;
  double d12 = p->lam;
  tang3[0] = d11; tang3[1] = d12; tang3[2] = 0.0;
  tang3[3] = d12; tang3[4] = d11; tang3[5] = 0.0;
  tang3[6] = 0.0; tang3[7] = 0.0; tang3[8] = p->mu;
}

void mc_elastic_increment(const McProps *p, const double dstrain3[3],
                          double stress4[4], double tang3[9])
{
  double dex = dstrain3[0], dey = dstrain3[1], dg = dstrain3[2];
  double vol = dex + dey; /* dezz = 0 */
  stress4[0] += p->lam * vol + 2.0 * p->mu * dex;
  stress4[1] += p->lam * vol + 2.0 * p->mu * dey;
  stress4[2] += p->lam * vol; /* szz, ezz=0 */
  stress4[3] += p->mu * dg;
  elastic_tang_ps(p, tang3);
}

static void from_prin(const double prin[3], const double vec[3][3], double stress4[4])
{
  int a;
  double sxx = 0, syy = 0, szz = 0, txy = 0;
  for (a = 0; a < 3; ++a) {
    double s = prin[a];
    double nx = vec[a][0], ny = vec[a][1], nz = vec[a][2];
    sxx += s * nx * nx;
    syy += s * ny * ny;
    szz += s * nz * nz;
    txy += s * nx * ny;
  }
  stress4[0] = sxx; stress4[1] = syy; stress4[2] = szz; stress4[3] = txy;
}

static void apply_D_prin(const McProps *p, const double g[3], double a[3])
{
  double tr = g[0] + g[1] + g[2];
  a[0] = p->lam * tr + 2.0 * p->mu * g[0];
  a[1] = p->lam * tr + 2.0 * p->mu * g[1];
  a[2] = p->lam * tr + 2.0 * p->mu * g[2];
}

/*
 * Exact Clausen / de Souza Neto face / edge / apex return in principal space.
 * IMPORTANT: prin[0] >= prin[1] >= prin[2] stays paired 1-to-1 with vec[0..2];
 * never re-sort prin without permuting vec (which would swap szz with in-plane stress).
 */
static int return_prin(const McProps *p, double prin[3])
{
  const double s1_tr = prin[0], s2_tr = prin[1], s3_tr = prin[2];
  const double sp = sin(p->phi), cp = cos(p->phi);
  const double sq = sin(p->psi);
  const double A = 0.5 * (1.0 + sp);
  const double B = 0.5 * (1.0 - sp);
  const double Ap = 0.5 * (1.0 + sq);
  const double Bp = 0.5 * (1.0 - sq);
  const double ccp = p->c * cp;
  const int has_apex = (sp > 1.0e-12);
  const double apex = has_apex ? (ccp / sp) : 1.0e30;
  const double scale = fabs(s1_tr) + fabs(s2_tr) + fabs(s3_tr) + p->c + 1.0;
  const double tol = MC_FTOL * (ccp + p->E * 1.0e-6 + 1.0);
  const double order_tol = 1.0e-9 * scale;
  const double apex_tol = 1.0e-9 * scale;

  const double f1_tr = A * s1_tr - B * s3_tr - ccp;
  if (f1_tr <= tol)
    return 0;

  /* Principal plastic return vectors a_k = D^e : g_k for faces 1 (1-3), 2 (2-3), 3 (1-2). */
  const double g1[3] = { Ap,  0.0, -Bp };
  const double g2[3] = { 0.0, Ap,  -Bp };
  const double g3[3] = { Ap, -Bp,  0.0 };
  double a1[3], a2[3], a3[3];
  apply_D_prin(p, g1, a1);
  apply_D_prin(p, g2, a2);
  apply_D_prin(p, g3, a3);

  /* 1. Regular face (s1 > s2 > s3, single active face f1 = 0). */
  {
    double den = A * a1[0] - B * a1[2];
    if (den > 1.0e-30) {
      double dlam = f1_tr / den;
      if (dlam >= 0.0) {
        double s1 = s1_tr - dlam * a1[0];
        double s2 = s2_tr - dlam * a1[1];
        double s3 = s3_tr - dlam * a1[2];
        if (s1 >= s2 - order_tol && s2 >= s3 - order_tol &&
            (!has_apex || s1 <= apex + apex_tol)) {
          prin[0] = s1;
          prin[1] = s2;
          prin[2] = s3;
          return 1;
        }
      }
    }
  }

  /* 2a. Tension edge (s1 = s2 > s3, active faces f1 = 0 and f2 = 0). */
  {
    const double f2_tr = A * s2_tr - B * s3_tr - ccp;
    const double M11 = A * a1[0] - B * a1[2];
    const double M12 = A * a2[0] - B * a2[2];
    const double M21 = A * a1[1] - B * a1[2];
    const double M22 = A * a2[1] - B * a2[2];
    const double det = M11 * M22 - M12 * M21;
    if (fabs(det) > 1.0e-30 * (fabs(M11 * M22) + 1.0)) {
      const double dl1 = (M22 * f1_tr - M12 * f2_tr) / det;
      const double dl2 = (-M21 * f1_tr + M11 * f2_tr) / det;
      const double lam_tol = 1.0e-12 * (fabs(dl1) + fabs(dl2) + 1.0);
      if (dl1 >= -lam_tol && dl2 >= -lam_tol) {
        double s1 = s1_tr - dl1 * a1[0] - dl2 * a2[0];
        double s2 = s2_tr - dl1 * a1[1] - dl2 * a2[1];
        double s3 = s3_tr - dl1 * a1[2] - dl2 * a2[2];
        double s12 = 0.5 * (s1 + s2);
        if (s12 >= s3 - order_tol && (!has_apex || s12 <= apex + apex_tol)) {
          prin[0] = s12;
          prin[1] = s12;
          prin[2] = s3;
          return 2;
        }
      }
    }
  }

  /* 2b. Compression edge (s1 > s2 = s3, active faces f1 = 0 and f3 = 0). */
  {
    const double f3_tr = A * s1_tr - B * s2_tr - ccp;
    const double M11 = A * a1[0] - B * a1[2];
    const double M12 = A * a3[0] - B * a3[2];
    const double M21 = A * a1[0] - B * a1[1];
    const double M22 = A * a3[0] - B * a3[1];
    const double det = M11 * M22 - M12 * M21;
    if (fabs(det) > 1.0e-30 * (fabs(M11 * M22) + 1.0)) {
      const double dl1 = (M22 * f1_tr - M12 * f3_tr) / det;
      const double dl3 = (-M21 * f1_tr + M11 * f3_tr) / det;
      const double lam_tol = 1.0e-12 * (fabs(dl1) + fabs(dl3) + 1.0);
      if (dl1 >= -lam_tol && dl3 >= -lam_tol) {
        double s1 = s1_tr - dl1 * a1[0] - dl3 * a3[0];
        double s2 = s2_tr - dl1 * a1[1] - dl3 * a3[1];
        double s3 = s3_tr - dl1 * a1[2] - dl3 * a3[2];
        double s23 = 0.5 * (s2 + s3);
        if (s1 >= s23 - order_tol && (!has_apex || s1 <= apex + apex_tol)) {
          prin[0] = s1;
          prin[1] = s23;
          prin[2] = s23;
          return 2;
        }
      }
    }
  }

  /* 3. Apex return (s1 = s2 = s3 = c * cot(phi)). */
  if (has_apex) {
    prin[0] = apex;
    prin[1] = apex;
    prin[2] = apex;
    return 3;
  }

  /* Tresca (phi == 0) fallback: project onto principal shear cylinder preserving mean stress. */
  {
    double p_mean = (s1_tr + s2_tr + s3_tr) / 3.0;
    double dev1 = s1_tr - p_mean, dev2 = s2_tr - p_mean, dev3 = s3_tr - p_mean;
    double span = dev1 - dev3;
    double fac = (span > 1.0e-30) ? ((2.0 * p->c) / span) : 0.0;
    if (fac > 1.0) fac = 1.0;
    prin[0] = p_mean + fac * dev1;
    prin[1] = p_mean + fac * dev2;
    prin[2] = p_mean + fac * dev3;
    return 2;
  }
}

int mc_return_from_trial(const McProps *p, double stress4[4], double tang3[9],
                         double *f_out, int *yielded)
{
  double prin[3], vec[3][3];
  double f;
  int region;
  double tol = MC_FTOL * (p->c * cos(p->phi) + p->E * 1.0e-6 + 1.0);

  elastic_tang_ps(p, tang3);
  f = mc_yield_f(stress4, p->c, p->phi);
  if (f_out) *f_out = f;
  if (f <= tol) {
    if (yielded) *yielded = 0;
    return 0;
  }
  eigen3_sym(stress4[0], stress4[1], stress4[2], stress4[3], prin, vec);
  region = return_prin(p, prin);
  from_prin(prin, vec, stress4);
  f = mc_yield_f(stress4, p->c, p->phi);
  if (f_out) *f_out = f;
  if (yielded) *yielded = (region > 0) ? 1 : 0;
  /* Engineering: keep elastic tangent (stable Newton); consistent D later. */
  elastic_tang_ps(p, tang3);
  return 0;
}