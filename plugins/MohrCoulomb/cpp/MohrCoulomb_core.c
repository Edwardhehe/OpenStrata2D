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
  p->c = (c > 0.0) ? c : 0.0;
  p->phi = phi_deg * M_PI / 180.0;
  p->psi = psi_deg * M_PI / 180.0;
  if (p->psi < 0.0) p->psi = 0.0;
  if (p->psi > p->phi) p->psi = p->phi;
  p->E = (E > 1.0) ? E : 1.0;
  p->nu = nu;
  if (p->nu < 0.0) p->nu = 0.0;
  if (p->nu > 0.49) p->nu = 0.49;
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

static void sort_desc3(double *a, double *b, double *c)
{
  double t;
  if (*a < *b) { t = *a; *a = *b; *b = t; }
  if (*b < *c) { t = *b; *b = *c; *c = t; }
  if (*a < *b) { t = *a; *a = *b; *b = t; }
}

/* Face / edge / apex return in principal space (isotropic elasticity). */
static int return_prin(const McProps *p, double prin[3])
{
  double s1 = prin[0], s2 = prin[1], s3 = prin[2];
  double sp = sin(p->phi), cp = cos(p->phi);
  double sq = sin(p->psi);
  double f = 0.5 * (s1 - s3) + 0.5 * (s1 + s3) * sp - p->c * cp;
  double apex = (sp > 1.0e-12) ? (p->c * cp / sp) : 1.0e30;
  double scale = fabs(s1) + fabs(s2) + fabs(s3) + p->c + 1.0;
  /* 拉正：尖点 σ=c·cotφ 是屈服面最拉的一点。物理面上 σ1、σ3 都 ≤ 尖点；
   * 滑过尖点才是 σ > 尖点。受压区「σ≤尖点」几乎恒成立，不能据此送去尖点。 */
  double apex_tol = 1.0e-9 * scale;
  double A, B, Ap, Bp, d_s1, d_s2, d_s3, den, dlam;
  double tol = MC_FTOL * (p->c * cp + p->E * 1.0e-6 + 1.0);

  if (f <= tol)
    return 0;

  A = 0.5 * (1.0 + sp);
  B = 0.5 * (1.0 - sp);
  Ap = 0.5 * (1.0 + sq);
  Bp = 0.5 * (1.0 - sq);

  /* Apex: if hydrostatic above tip */
  if (s3 >= apex - 1.0e-9 * scale) {
    prin[0] = prin[1] = prin[2] = apex;
    return 3;
  }

  /* Regular face attempt */
  d_s1 = (p->lam + 2.0 * p->mu) * Ap + p->lam * (-Bp);
  d_s2 = p->lam * (Ap - Bp);
  d_s3 = p->lam * Ap + (p->lam + 2.0 * p->mu) * (-Bp);
  den = A * d_s1 - B * d_s3;
  if (fabs(den) < 1.0e-30) den = 1.0e-30;
  dlam = f / den;
  if (dlam < 0.0) dlam = 0.0;
  s1 -= dlam * d_s1;
  s2 -= dlam * d_s2;
  s3 -= dlam * d_s3;
  sort_desc3(&s1, &s2, &s3);

  /* 回映滑过抗拉尖点（σ3 跑到尖点的拉侧）才收到尖点。 */
  if (s3 > apex + apex_tol) {
    prin[0] = prin[1] = prin[2] = apex;
    return 3;
  }

  /* Crossed edge σ1≈σ2? → re-map on tension edge */
  if (s1 - s2 < MC_EDGE_REL * scale) {
    /* Two-surface: s1=s2, flow Ap on both, -Bp on s3 */
    double Ap2 = Ap; /* each of s1,s2 */
    d_s1 = (p->lam + 2.0 * p->mu) * Ap2 + p->lam * Ap2 + p->lam * (-Bp);
    d_s3 = p->lam * Ap2 + p->lam * Ap2 + (p->lam + 2.0 * p->mu) * (-Bp);
    /* Reset from trial stored in prin */
    s1 = prin[0]; s2 = prin[1]; s3 = prin[2];
    f = 0.5 * (s1 - s3) + 0.5 * (s1 + s3) * sp - p->c * cp;
    den = A * d_s1 - B * d_s3;
    if (fabs(den) < 1.0e-30) den = 1.0e-30;
    dlam = f / den;
    if (dlam < 0.0) dlam = 0.0;
    s1 -= dlam * d_s1;
    s2 = s1;
    s3 -= dlam * d_s3;
    if (s1 > apex + apex_tol || s3 > apex + apex_tol) {
      prin[0] = prin[1] = prin[2] = apex;
      return 3;
    }
    prin[0] = s1; prin[1] = s2; prin[2] = s3;
    return 2;
  }

  /* Crossed edge σ2≈σ3? */
  if (s2 - s3 < MC_EDGE_REL * scale) {
    double Bp2 = Bp;
    d_s1 = (p->lam + 2.0 * p->mu) * Ap + p->lam * (-Bp2) + p->lam * (-Bp2);
    d_s3 = p->lam * Ap + (p->lam + 2.0 * p->mu) * (-Bp2) + p->lam * (-Bp2);
    s1 = prin[0]; s2 = prin[1]; s3 = prin[2];
    f = 0.5 * (s1 - s3) + 0.5 * (s1 + s3) * sp - p->c * cp;
    den = A * d_s1 - B * d_s3;
    if (fabs(den) < 1.0e-30) den = 1.0e-30;
    dlam = f / den;
    if (dlam < 0.0) dlam = 0.0;
    s1 -= dlam * d_s1;
    s3 -= dlam * d_s3;
    s2 = s3;
    if (s1 > apex + apex_tol || s3 > apex + apex_tol) {
      prin[0] = prin[1] = prin[2] = apex;
      return 3;
    }
    prin[0] = s1; prin[1] = s2; prin[2] = s3;
    return 2;
  }

  prin[0] = s1; prin[1] = s2; prin[2] = s3;
  return 1;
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