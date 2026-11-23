/* Minimal OpenSees C matObject API (matched to OpenSees 3.8.0 packages.cpp).
 * Used by HardeningSoil DLL as an nDMaterial plugin for OpenSees.exe (Tcl).
 */
#ifndef GEO2D_HS_ELEMENT_API_H
#define GEO2D_HS_ELEMENT_API_H

#ifdef __cplusplus
extern "C" {
#endif

#define ISW_INIT 0
#define ISW_COMMIT 1
#define ISW_REVERT 2
#define ISW_FORM_TANG_AND_RESID 3
#define ISW_FORM_MASS 4
#define ISW_REVERT_TO_START 5
#define ISW_DELETE 6

#define OPS_UNIAXIAL_MATERIAL_TYPE 1
#define OPS_PLANESTRESS_TYPE 4
#define OPS_PLANESTRAIN_TYPE 5
#define OPS_THREEDIMENSIONAL_TYPE 6

struct modState {
  double time;
  double dt;
};
typedef struct modState modelState;

struct matObject;
typedef void (*matFunct)(struct matObject *, modelState *, double *strain,
                         double *tang, double *stress, int *isw, int *error);

struct matObject {
  int tag;
  int matType;
  int nParam;
  int nState;
  double *theParam;
  double *cState;
  double *tState;
  matFunct matFunctPtr;
  void *matObjectPtr;
};
typedef struct matObject matObj;

struct eleObject;
typedef struct eleObject eleObj;

#if defined(_WIN32)
#  define HS_OPS_EXPORT __declspec(dllexport)
#else
#  define HS_OPS_EXPORT __attribute__((visibility("default")))
#endif

/* Forwarders filled by setGlobalPointers (from OpenSees.exe). */
int OPS_Error(char *msg, int len);
int OPS_GetIntInput(int *numData, int *data);
int OPS_GetDoubleInput(int *numData, double *data);
int OPS_AllocateMaterial(matObj *mat);
int OPS_GetNumRemainingInputArgs(void);

#ifdef __cplusplus
}
#endif
#endif
