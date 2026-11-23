/* C ABI for Geo2D HardeningSoil Fortran core (hs_c_api.f90). */
#ifndef GEO2D_HS_C_API_H
#define GEO2D_HS_C_API_H

#ifdef __cplusplus
extern "C" {
#endif

enum { HS_NPROPS = 16, HS_NSTATEV = 73 };

/* Calibrate props[12]=alpha and props[13]=Hpp (0-based) in-place. ierr=0 ok. */
void hs_calibrate_alpha_hpp(double *props, int nprops, int *ierr);

/* One integration step. ddsdde length ntens*ntens, column-major.
 * Sign convention: compression NEGATIVE (numgeo). Caller flips OpenSees signs. */
void hs_integrate(double *stress, double *statev, double *ddsdde,
                  const double *dstrain, double time, double dtime,
                  int ntens, int nstatev, const double *props, int nprops,
                  int istep, int iinc, int *ierr);

#ifdef __cplusplus
}
#endif
#endif
