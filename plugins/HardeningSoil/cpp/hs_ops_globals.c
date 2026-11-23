/* setGlobalPointers for OpenSees 3.8.0 Windows plugin loading (packages.cpp).
 * C ABI only — MinGW ↔ MSVC compatible on Win64.
 */
#include "hs_elementAPI.h"
#include <stddef.h>

typedef int (*OPS_ErrorPtrType)(char *, int);
typedef int (*OPS_GetIntInputPtrType)(int *, int *);
typedef int (*OPS_GetDoubleInputPtrType)(int *, double *);
typedef int (*OPS_AllocateElementPtrType)(eleObj *, int *, int *);
typedef int (*OPS_AllocateMaterialPtrType)(matObj *);
typedef int (*OPS_GetNumRemainingInputArgsType)(void);
typedef int (*OPS_ResetCurrentInputArgType)(int);
typedef int (*OPS_ResetInputNoBuilderType)(void *, void *, int, int, const char **, void *);
typedef const char *(*OPS_GetStringType)(void);
typedef int (*OPS_GetStringCopyType)(char **);
typedef int (*OPS_GetIntPtrType)(void);
typedef int (*OPS_GetNodeInfoPtrType)(int *, int *, double *);
typedef int (*OPS_InvokeMaterialDirectlyPtrType)(matObj **, modelState *, double *, double *, double *, int *);

static OPS_ErrorPtrType g_OPS_Error = 0;
static OPS_GetIntInputPtrType g_OPS_GetIntInput = 0;
static OPS_GetDoubleInputPtrType g_OPS_GetDoubleInput = 0;
static OPS_AllocateMaterialPtrType g_OPS_AllocateMaterial = 0;
static OPS_GetNumRemainingInputArgsType g_OPS_GetNumRemainingInputArgs = 0;

int OPS_Error(char *msg, int len)
{
  if (g_OPS_Error) return g_OPS_Error(msg, len);
  return 0;
}
int OPS_GetIntInput(int *numData, int *data)
{
  if (!g_OPS_GetIntInput) return -1;
  return g_OPS_GetIntInput(numData, data);
}
int OPS_GetDoubleInput(int *numData, double *data)
{
  if (!g_OPS_GetDoubleInput) return -1;
  return g_OPS_GetDoubleInput(numData, data);
}
int OPS_AllocateMaterial(matObj *mat)
{
  if (!g_OPS_AllocateMaterial) return -1;
  return g_OPS_AllocateMaterial(mat);
}
int OPS_GetNumRemainingInputArgs(void)
{
  if (!g_OPS_GetNumRemainingInputArgs) return 0;
  return g_OPS_GetNumRemainingInputArgs();
}

/* Signature must match OpenSees 3.8.0 SRC/api/packages.cpp exactly (arg count/order). */
HS_OPS_EXPORT void setGlobalPointers(
    void *opserrPtr,
    void *ops_TheActiveDomain,
    void *theSimulationInfoPtr,
    OPS_ErrorPtrType errorFunct,
    OPS_GetIntInputPtrType getIntInputFunct,
    OPS_GetDoubleInputPtrType getDoubleInputFunct,
    OPS_AllocateElementPtrType allocateElementFunct,
    OPS_AllocateMaterialPtrType allocateMaterialFunct,
    void *getUniaxialMaterialFunct,
    void *getNDMaterialFunct,
    void *getSectionForceDeformationFunct,
    void *getCrdTransfFunct,
    void *getFrictionModelFunct,
    OPS_InvokeMaterialDirectlyPtrType invokeMaterialDirectlyFunct,
    OPS_GetNodeInfoPtrType getNodeCrdFunct,
    OPS_GetNodeInfoPtrType getNodeDispFunct,
    OPS_GetNodeInfoPtrType getNodeVelFunct,
    OPS_GetNodeInfoPtrType getNodeAccelFunct,
    OPS_GetNodeInfoPtrType getNodeIncrDispFunct,
    OPS_GetNodeInfoPtrType getNodeIncrDeltaDispFunct,
    OPS_GetNumRemainingInputArgsType getNumRemainingArgsFunct,
    OPS_ResetCurrentInputArgType resetCurrentInputArgFunct,
    OPS_ResetInputNoBuilderType resetInputNoBuilderFunct,
    OPS_GetStringType getStringFunct,
    OPS_GetStringCopyType getStringCopyFunct,
    OPS_GetIntPtrType getNDM_Funct,
    OPS_GetIntPtrType getNDF_Funct,
    void *getFEDatastoreFunct,
    void *getInterpPWD_Funct,
    void *getAnalysisModelFunct,
    void *getAlgorithmFunct,
    void *getHandlerFunct,
    void *getNumbererFunct,
    void *getSOEFunct,
    void *getEigenSOEFunct,
    void *getStaticAnalysisFunct,
    void *getTransientAnalysisFunct,
    void *getVariableTimeStepTransientAnalysisFunct,
    void *getNumEigenFunct,
    void *getStaticIntegratorFunct,
    void *getTransientIntegratorFunct,
    void *getTestFunct,
    void *builtModelFunct,
    void *getDomainPtr)
{
  (void)opserrPtr;
  (void)ops_TheActiveDomain;
  (void)theSimulationInfoPtr;
  (void)allocateElementFunct;
  (void)getUniaxialMaterialFunct;
  (void)getNDMaterialFunct;
  (void)getSectionForceDeformationFunct;
  (void)getCrdTransfFunct;
  (void)getFrictionModelFunct;
  (void)invokeMaterialDirectlyFunct;
  (void)getNodeCrdFunct;
  (void)getNodeDispFunct;
  (void)getNodeVelFunct;
  (void)getNodeAccelFunct;
  (void)getNodeIncrDispFunct;
  (void)getNodeIncrDeltaDispFunct;
  (void)resetCurrentInputArgFunct;
  (void)resetInputNoBuilderFunct;
  (void)getStringFunct;
  (void)getStringCopyFunct;
  (void)getNDM_Funct;
  (void)getNDF_Funct;
  (void)getFEDatastoreFunct;
  (void)getInterpPWD_Funct;
  (void)getAnalysisModelFunct;
  (void)getAlgorithmFunct;
  (void)getHandlerFunct;
  (void)getNumbererFunct;
  (void)getSOEFunct;
  (void)getEigenSOEFunct;
  (void)getStaticAnalysisFunct;
  (void)getTransientAnalysisFunct;
  (void)getVariableTimeStepTransientAnalysisFunct;
  (void)getNumEigenFunct;
  (void)getStaticIntegratorFunct;
  (void)getTransientIntegratorFunct;
  (void)getTestFunct;
  (void)builtModelFunct;
  (void)getDomainPtr;

  g_OPS_Error = errorFunct;
  g_OPS_GetIntInput = getIntInputFunct;
  g_OPS_GetDoubleInput = getDoubleInputFunct;
  g_OPS_AllocateMaterial = allocateMaterialFunct;
  g_OPS_GetNumRemainingInputArgs = getNumRemainingArgsFunct;
}
