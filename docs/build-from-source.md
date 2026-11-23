# Build and run from source

[中文说明](./从源码构建.md)

This guide describes the current **preview** build.

After you clone the repository, the .NET 8 SDK is enough to compile the interface. Meshing and solving still need the extra components listed below; those binaries are not shipped with the repository.

## Build

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) with the Windows desktop workload.

```powershell
dotnet build OpenStrata2D.sln -c Release
dotnet test OpenStrata2D.sln -c Release
dotnet run --project src/Geo2D.App -c Release
```

You can also open `OpenStrata2D.sln` at the repository root in Visual Studio 2022. The startup project is `Geo2D.App`.

## Runtime dependencies

To see what is missing:

```powershell
.\scripts\check_deps.ps1
```

| Dependency | Purpose | Where to put it |
|---|---|---|
| OpenSees **3.8.x** (Tcl edition) | Mechanical, seepage, and modal solves | Set `GEO2D_OPENSEES_EXE` to `bin\OpenSees.exe`. You can also place it at `C:\OpenSees\OpenSees3.8.0\bin\` or `%USERPROFILE%\OpenSees\OpenSees3.8.0\bin\`. The same installation must include `lib\tcl8.6\init.tcl` (one level above `bin`). |
| `MohrCoulomb.dll` | Mohr–Coulomb constitutive model. A prebuilt DLL is included; source and build scripts are in `plugins/MohrCoulomb/` (`build/windows/build_windows.ps1`, MSYS2 gcc). | Default: `plugins/MohrCoulomb/build/windows/MohrCoulomb.dll`, or set `GEO2D_MC_PLUGIN`. |
| `HardeningSoil.dll` and MinGW / Intel runtimes | Hardening Soil constitutive model. A prebuilt DLL is included; source is in `plugins/HardeningSoil/`. On Windows, rebuild with `.\plugins\HardeningSoil\build_windows.ps1` (MSYS2 gfortran + g++). | Default: `plugins/HardeningSoil/build/windows/HardeningSoil.dll`, or set `GEO2D_HS_PLUGIN`. At load time, the same directory or `GEO2D_MINGW_BIN` must also provide `libgfortran-5.dll`, `libstdc++-6.dll`, `libgcc_s_seh-1.dll`, `libwinpthread-1.dll`, `libquadmath-0.dll`, and `libiomp5md.dll`. |
| Python 3.12 + `gmsh` + `meshio` | Meshing only | A `.venv` at the repository root, or set `GEO2D_PYTHON` to `python.exe`. Install with `pip install -r requirements.txt`. |

Elastic, seepage, and modal analyses do not need a custom material plugin. Choosing Mohr–Coulomb in the interface requires `MohrCoulomb.dll`. Choosing Hardening Soil requires `HardeningSoil.dll` and its runtimes. Construction-stage analyses that use either material also need the corresponding plugin.

## Optional check with examples

After OpenSees and Python are ready, you can run a scripted solve from the repository root, for example:

```powershell
python examples/rect_gravity/run.py
python examples/mmc_layered_backfill/run.py
```

The first case is elastic self-weight. The second loads the bundled `MohrCoulomb.dll`. More cases are under `examples/`.

License: the project's own code is Apache-2.0. Hardening Soil comes from numgeo HS-MN-Bricks (BSD-3-Clause); see `plugins/HardeningSoil/vendor/LICENSE`. OpenSees and Gmsh follow their own licenses; see `THIRD_PARTY_NOTICES.md`.
