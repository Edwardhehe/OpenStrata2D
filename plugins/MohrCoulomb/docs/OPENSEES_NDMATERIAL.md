# MohrCoulomb → OpenSees nDMaterial（C 插件）

与 HardeningSoil 相同挂载约定：

| 项 | 值 |
|----|-----|
| DLL | `MohrCoulomb.dll`（导出 `MohrCoulomb` + `setGlobalPointers`） |
| 加载 | OpenSees `nDMaterial MohrCoulomb ...` → LoadLibrary 同名 DLL（目录须在 PATH） |
| 类型 | PlaneStrain（`OPS_PLANESTRAIN_TYPE=5`），WrapperNDMaterial |
| 参数 | `c φ(°) ψ(°) E ν ρ [sxx syy szz sxy]` |

```tcl
nDMaterial MohrCoulomb $tag $c $phiDeg $psiDeg $E $nu $rho
element quad $ele $n1 $n2 $n3 $n4 $thick PlaneStrain $tag
```

## 尖角 / 边

Clausen 风格六棱锥：正侧面 / 棱边 / 顶点返回映射；ψ=φ 关联，ψ&lt;φ 非关联。塑性切线暂用弹性切线（工程稳态 Newton）。

## 编译

```powershell
.\plugins\MohrCoulomb\build\windows\build_windows.ps1 -CopyToArtifacts
```

## 冒烟

```powershell
$env:PATH = "$(Resolve-Path .\plugins\MohrCoulomb\build\windows);$(Resolve-Path .\artifacts\solvers);C:\msys64\ucrt64\bin;$env:PATH"
& .\artifacts\solvers\OpenSees.exe .\plugins\MohrCoulomb\smoke\smoke_mc_ndmaterial_quad.tcl
```