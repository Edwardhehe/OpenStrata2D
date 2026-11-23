/* Plane-strain Mohr-Coulomb return mapping (tension +).
 *
 * Tip/edge: Clausen-style exact return on the hexagonal cone —
 *   regular face when σ1>σ2>σ3; edge when two principals coincide;
 *   apex when all three meet the tensile tip.
 * Non-associated flow uses ψ for plastic potential (ψ=φ → associated).
 */
#ifndef GEO2D_MOHRCOULOMB_CORE_H
#define GEO2D_MOHRCOULOMB_CORE_H

#ifdef __cplusplus
extern "C" {
#endif

typedef struct McProps {
  double c;
  double phi;
  double psi;
  double E;
  double nu;
  double lam;
  double mu;
} McProps;

void mc_props_init(McProps *p, double c, double phi_deg, double psi_deg, double E, double nu);

/* Incremental elastic: stress4 += C:dstrain3 (εzz=0). Also fills elastic tang3. */
void mc_elastic_increment(const McProps *p, const double dstrain3[3],
                          double stress4[4], double tang3[9]);

/* Return-map from trial stress4 (in/out). Elastic tang3 if elastic; elastic tang if plastic (eng.). */
int mc_return_from_trial(const McProps *p, double stress4[4], double tang3[9],
                         double *f_out, int *yielded);

double mc_yield_f(const double stress4[4], double c, double phi_rad);

#ifdef __cplusplus
}
#endif
#endif