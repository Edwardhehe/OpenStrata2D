# OpenStrata2D User Manual

| Item | Content |
|------|---------|
| Product | **OpenStrata2D** (2D geotechnical FE pre-/solve/post-processing) |
| Audience | Geotechnical engineers, researchers, and teaching users |
| Doc version | Product **0.3**; figures are real GUI screenshots |
| Written | 2026-10-21 (Asia/Shanghai); EN edition 2026-10-23 (English UI figures) |
| Solver | **OpenSees.exe (Tcl)**; zero-dependency installer — see Ch. 2 |

> UI strings, menus, and dialogs follow the build you have installed. If a button label differs slightly from this manual, trust the software UI and the screenshots. Screenshots in this edition were captured with **Language → English** (`--lang en-US`). UI chrome in every figure is English.

---

## Contents

1. [Product overview and workflow](#1-product-overview-and-workflow)
2. [Install and start](#2-install-and-start)
3. [New project and UI layout](#3-new-project-and-ui-layout)
4. [Geometry modeling](#4-geometry-modeling)
5. [Select, delete, move, and copy](#5-select-delete-move-and-copy)
6. [Materials and properties](#6-materials-and-properties)
7. [Meshing](#7-meshing)
8. [Boundaries and loads](#8-boundaries-and-loads)
9. [Water table and seepage BCs](#9-water-table-and-seepage-bcs)
10. [Construction stage sets and analysis cases](#10-construction-stage-sets-and-analysis-cases)
11. [Solve (OpenSees Tcl)](#11-solve-opensees-tcl)
12. [Post-processing](#12-post-processing)
13. [FAQ and conventions](#13-faq-and-conventions)

---

## 1. Product overview and workflow

OpenStrata2D targets **2D plane-strain** geotechnical problems on Windows: visual modeling, meshing, boundaries/loads, construction stages, OpenSees Tcl solve, and contour results. Stack: C# WPF + HelixToolkit viewport; geometry by sketch or DXF; mesh via embedded Gmsh; project data in SQLite (`project.db`).

**Recommended workflow (MIDAS GTS–style):**

```
New project → Geometry (draw / DXF) → Create faces → Materials / 1D·2D properties
→ Size control → Mesh → Boundaries & loads → Water / seepage BCs
→ Stage set & stages → Analysis case → Solve (OpenSees.exe Tcl) → Post-process
```

**Main analysis types currently supported:**

- Static (single / multi case)
- Construction stages (K0 / gravity initial stress; activate / deactivate)
- Slope stability **SRM** (strength reduction)
- **Steady seepage** (total head / pore pressure; can chain with stages)

Materials UI: **Elastic**, **Mohr-Coulomb**, **HardeningSoil (HS)** (if the build includes the HS plugin). Drucker-Prager has been removed: old projects still open, and solving them is rejected.

---

## 2. Install and start

### 2.1 System and zero-dependency baseline

| Item | Requirement |
|------|-------------|
| OS | Windows 10 / 11 (x64) |
| Installer | `OpenStrata2D-Setup-<version>.exe` (Inno Setup) |
| .NET | **Not required separately**: self-contained win-x64 |
| Solver | **OpenSees.exe** + Tcl package shipped in the install folder |
| Gmsh / runtime | Bundled with installer or portable runtime |

Default path: `%ProgramFiles%\OpenStrata2D`. Optional desktop shortcut and Start Menu entry.

### 2.2 First install

1. Get `OpenStrata2D-Setup-<version>.exe` from the release folder.
2. Run the wizard.
3. If SmartScreen warns about an unknown publisher, choose **Run anyway** after verifying the source.
4. Start **OpenStrata2D** from the Start Menu.

### 2.3 Dev / portable run (used for screenshots)

From the repo you can also run:

`src\Geo2D.App\bin\Release\net8.0-windows\OpenStrata2D.exe`

All screenshots in this manual are **real window captures** from that build (not mockups).

### 2.4 About dialog

**Help → About** shows product name, version, and license summary.

![About dialog](manual-assets-en/02g-about.png)

---

## 3. New project and UI layout

### 3.1 New project

1. If no project is open, the top bar prompts you to create one via **File → New**.
2. **File → New** (or toolbar New), pick a project folder, confirm.

![New project dialog](manual-assets-en/01-new-project.png)

Empty main window after creation:

![Empty main window](manual-assets-en/02b-main-empty.png)

### 3.2 Main layout

| Area | Role |
|------|------|
| Menu bar | File / View / Analysis / Tools / Post / Language / Help |
| Work tabs (Ribbon) | **Geometry → Mesh → Boundary → Analysis → Results → Tools** (and Quick Model when present) |
| Left model tree | Model / Analysis / Results; geometry, mesh groups, BCs, loads, stages |
| Center viewport | XY plane; wheel zoom, MMB pan, `Ctrl+F` zoom extents |
| Right / floating props | Name, material, mesh group, water summary for selection |
| Bottom | Command prompt and log |

![Main layout](manual-assets-en/02-main-layout.png)

**Model tree — Model:**

![Model tree](manual-assets-en/02c-sidetree-model.png)

**Model tree — Analysis / Results:**

![Analysis tree](manual-assets-en/02d-sidetree-analysis.png)

![Results tree](manual-assets-en/02e-sidetree-results.png)

**Geometry work tab ready:**

![Geometry tab](manual-assets-en/02f-worktab-geom.png)

### 3.3 Menu snapshots

| Menu | Shot |
|------|------|
| Geometry | ![Geom menu](manual-assets-en/13-menu-geom.png) |
| Mesh | ![Mesh menu](manual-assets-en/13b-menu-mesh.png) |
| Boundary | ![Boundary menu](manual-assets-en/13c-menu-boundary.png) |
| Analysis | ![Analysis menu](manual-assets-en/13d-menu-analysis.png) |

**File menu:** New, Open (`project.db`), Open project folder, Save, Import DXF, Load example, Exit.

### 3.4 Project folder layout

```
<project>/
  project.db      # SQLite project DB
  mesh/           # Mesh and maps
  scripts/        # Mesh script and Tcl written for the solve
  results/        # VTU / PVD / post.json / result.json
```

---

## 4. Geometry modeling

### 4.1 Draw (line / polyline / rectangle / circle / arc)

1. Switch to work tab **Geometry**.
2. Click tools such as **Line**, **Polyline**, **Rectangle**, **Circle**, **3-point arc**, **Start-center-end arc**.
3. Or open **Geometry/Region...** for precise coordinate input.

![Draw line](manual-assets-en/03-draw-line.png)

![Polyline](manual-assets-en/03b-draw-polyline.png)

![Rectangle](manual-assets-en/03c-draw-rect.png)

![Circle](manual-assets-en/03d-draw-circle.png)

![Geometry window](manual-assets-en/03e-geom-window.png)

**Viewport tips:**

- Polyline: double-click / Enter / RMB to finish; `C` to close.
- Command line: absolute `x,y`, relative `@dx,dy`.
- Enable snaps (end/mid/intersection/grid) and ortho (F8).

Example excavation geometry:

![Geometry done](manual-assets-en/03j-geometry-done.png)

### 4.2 Import DXF

1. **File → Import DXF**, or open the DXF dialog.
2. Map layers (soil region, water line, editable lines, ignore, …).
3. Imported lines edit like sketched lines.

![DXF import](manual-assets-en/03f-dxf.png)

### 4.3 Create / split faces

1. Select lines that form closed loops (pick or box).
2. Click **Create faces** (or confirm in the dialog).
3. The app splits at intersections, finds minimal loops; nested faces become holes.

![Create faces](manual-assets-en/03g-face-dialog.png)

![Faces in viewport](manual-assets-en/03h-faces-viewport.png)

To cut an existing face with a line: select face + cutter → **Split face by line**.

![Split face](manual-assets-en/03i-split-face.png)

---

## 5. Select, delete, move, and copy

### 5.1 Selection filter (important)

| Filter | Meaning |
|--------|---------|
| **Vertex** | Geometry point (sketch endpoint), **not** a mesh node |
| **Line** | Geometry line |
| **Face** | Geometry face / region |
| **Node** (in BC/load dialogs) | **Mesh node** (mesh first) |

![Filter labels](manual-assets-en/04d-filter-labels.png)

![Pick vertex](manual-assets-en/04-pick-vertex.png)

![Pick line](manual-assets-en/04b-pick-line.png)

![Pick face](manual-assets-en/04c-pick-face.png)

**Box select:** L→R window, R→L crossing; `Ctrl` adds.

### 5.2 Delete / move / copy

1. Use **Select**, pick objects.
2. `Delete` or toolbar **Delete**.
3. **Move** / **Copy**: base point → target; ortho/snaps help.
4. `Ctrl+Z` / `Ctrl+Y` undo / redo.

Break, break at intersection, cross-split, trim, extend live on the **Geometry** tab.

---

## 6. Materials and properties

Workflow: **Material → Property (1D/2D) → Assign to lines/faces → then mesh**.

### 6.1 Material list

**Materials...** (Mesh tab or Tools menu):

![Material list](manual-assets-en/05-material-list.png)

- **Add elastic**
- **Add Mohr-Coulomb**
- **Add HardeningSoil** (if available)

Double-click a row to edit.

### 6.2 Elastic

![Elastic editor](manual-assets-en/05b-material-elastic.png)

Parameters: E, ν, ρ (see UI unit hints), optional K0, permeability k (for seepage).

### 6.3 Mohr-Coulomb

UI type is **Mohr-Coulomb** (c, φ, ψ, E, ν, ρ). Solving writes the in-house `nDMaterial MohrCoulomb`. Drucker-Prager cannot be created; old materials are rejected at solve time.

| Param | Notes |
|-------|-------|
| E, ν, ρ | Elastic part |
| c, φ, ψ | Strength & dilation; often non-associated ψ=0 with 0≤ψ≤φ |
| K0 | Empty → auto (e.g. Jaky); editable |
| k | Permeability m/s for steady seepage |

### 6.4 HardeningSoil (HS)

If HS plugin is present: **Add HardeningSoil**.

![HS editor](manual-assets-en/05d-material-hs.png)

### 6.5 Permeability k

Before seepage, set **k (m/s)** on materials:

![Material k](manual-assets-en/05e-material-k.png)

If missing, validation warns; solve may fall back to 1e-5 m/s.

### 6.6 Properties (1D / 2D)

1. Open **Properties...**.
2. Create **2D/face property** (soil material) or **1D property** (beam/truss/pile section).
3. Assign to selected faces/lines.

![Property list](manual-assets-en/05f-props-list.png)

![2D face property](manual-assets-en/05g-face-prop.png)

![1D line property](manual-assets-en/05h-line-prop.png)

![Materials assigned](manual-assets-en/05i-materials-assigned.png)

---

## 7. Meshing

### 7.1 Size control (seeding)

After properties, before meshing: set size control on selected **lines** (segment count or size).

![Size control](manual-assets-en/06-size-control.png)

### 7.2 Mesh 1D (lines)

**Mesh** tab → **Mesh — Line (1D)**: targets → seed / 1D prop → mesh group → generate.

![1D mesh](manual-assets-en/06b-mesh-1d.png)

### 7.3 Mesh 2D (faces)

**Mesh — Face (2D)**: faces → size → optional FaceProp → mesh group → element type (quad/tri) → mesh.

![2D mesh](manual-assets-en/06c-mesh-2d.png)

![Meshed](manual-assets-en/06d-meshed.png)

![Mesh viewport](manual-assets-en/06e-mesh-2d-run.png)

Quality checks report aspect ratio, min angle, Jacobian, etc.

---

## 8. Boundaries and loads

Work tab **Boundary**. Toolbar: **Constraint**, **Displacement**, **Nodal head**, **Seepage face**, plus load buttons.

### 8.1 Mechanical constraints (Basic / Advanced)

**Constraint** opens the dialog.

**Basic:** fixed, horizontal/vertical roller; targets: vertex, line, or boxed mesh nodes (BOX).

![Constraint basic](manual-assets-en/07-boundary-basic.png)

**Advanced:** per-DOF settings.

![Constraint advanced](manual-assets-en/07b-boundary-advanced.png)

**Picking:**

- **Vertex** → geometry points  
- **Line** → geometry edges  
- **Node** → **box-select mesh nodes** or click nearest node  

![Pick vertex BC](manual-assets-en/07d-pick-vertex-bc.png)

![Box mesh nodes](manual-assets-en/07e-node-box.png)

![BCs applied](manual-assets-en/07c-boundary-applied.png)

### 8.2 Loads

| Type | Entry | Shot |
|------|-------|------|
| Point force | Boundary → Force | ![Force](manual-assets-en/08-load-force.png) |
| Edge pressure | Pressure | ![Pressure](manual-assets-en/08b-load-pressure.png) |
| Gravity | Gravity | ![Gravity](manual-assets-en/08c-load-gravity.png) |
| Moment / body / prestress | Matching buttons | (similar dialogs) |

Pick/box targets, fill components, **Apply/OK**.

![Loads applied](manual-assets-en/08d-loads-applied.png)

---

## 9. Water table and seepage BCs

### 9.1 Region water / piezometric line

- Set **groundwater level y** on face/region (horizontal WL).
- Or a **piezometric polyline** `x1,y1; x2,y2; …` (overrides y when non-empty).

![Water y](manual-assets-en/09-water-y.png)

![Piezometric](manual-assets-en/09b-water-piezo.png)

Stages can set **stage water** (global or per region/mesh group):

![Stage water](manual-assets-en/09c-stage-water.png)

If a stage checks **Seepage**, steady seepage runs first for that stage:

![Stage seepage](manual-assets-en/09d-stage-seepage.png)

### 9.2 Seepage BC group (nodal head / seepage face)

On **Boundary**: **Nodal head** or **Seepage face**, or Constraint dialog **Seepage** page. Separate from mechanical BCs (GTS-style).

**Nodal head:** total or pressure head; optional “Q=0 when total head &lt; elevation head”.

![Seepage head](manual-assets-en/07f-seepage-head.png)

**Seepage face:** exit/phreatic-type; pressure head = 0 (total head = elevation y).

![Seepage face](manual-assets-en/07g-seepage-face.png)

Targets: vertex / line / boxed mesh nodes. Groups can be activated in stages.

---

## 10. Construction stage sets and analysis cases

### 10.1 Stage sets

**Analysis** → **Construction stage set...**. Types include:

- Stress  
- Seepage  
- Stress–seepage–slope  

![Stage set](manual-assets-en/10-stage-set.png)

![Stage set seepage](manual-assets-en/10b-stage-set-seepage.png)

![Stage set slope](manual-assets-en/10c-stage-set-slope.png)

### 10.2 Stage manager

**Construction stages...**: initial stress (K0 / gravity / none), stage list, activate/deactivate regions·mesh groups·members·BCs·loads·water, optional end-of-stage SRM.

![Stage manager](manual-assets-en/10d-stage-manage.png)

![Add stage](manual-assets-en/10e-stage-add.png)

Suggested flow: check cumulative preview → Save → Solve.

### 10.3 Analysis cases (what actually solves)

**Analysis solve...** lists runnable types, e.g.:

- Static  
- Construction stages  
- Slope SRM  
- Steady seepage  

![Analysis window](manual-assets-en/11-analysis.png)

| Type | Shot |
|------|------|
| Static | ![Static](manual-assets-en/11b-analysis-static.png) |
| Staged | ![Staged](manual-assets-en/11c-analysis-staged.png) |
| SRM | ![SRM](manual-assets-en/11d-analysis-srm.png) |

![Ready to solve](manual-assets-en/11e-analysis-solve.png)

Staged construction and standalone SRM are usually mutually exclusive in the UI; details live in the stage manager. Eigenvalue analysis may also appear depending on build.

---

## 11. Solve (OpenSees Tcl)

### 11.1 How to run

1. **Save** the project.  
2. Confirm mesh, BCs/loads/stages are complete.  
3. In **Analysis solve**, pick type/target → **Solve**; or use Analysis tab / menu.  

The app writes Tcl, runs **OpenSees.exe**, and writes `results/` (`post.json`, `result.json`, VTU/PVD, …).

### 11.2 Kernel convention

| Correct | Note |
|---------|------|
| **OpenSees.exe + Tcl** | Default and recommended path |
| Removed / non-default OpenSeesPy | **Do not** treat as default; if old menu strings remain, the real backend is Tcl |

Log markers: `backend=tcl`, `OpenSees.exe`, `[tcl-mech]`, `[seepage-tcl]`.

### 11.3 After solve

![Solved](manual-assets-en/12-solved.png)

---

## 12. Post-processing

### 12.1 Open post

- Work tab **Results** → **Post-process...**  
- Or menu **Post-process**  

![Post window](manual-assets-en/12b-post.png)

### 12.2 Mechanical results

After picking result set / stage:

- Displacement components / magnitude  
- Stress / plastic zone (Mohr-Coulomb)  
- Structural forces, sections, query  

![Post results](manual-assets-en/12c-post-results.png)

### 12.3 Seepage results (total head / pore pressure + streamlines)

Switch field variables:

- **Total head h**  
- **Pore pressure u**  
- Gradient / Darcy velocity (build-dependent)  
- **Streamlines** (Results tab toggle)  

The figure below is the OpenStrata2D post-processing view of total-head contours (with the colour scale) after a steady seepage analysis of the diaphragm-wall / cut-off-wall example (flow around the wall):

![Post-processing: seepage total-head contours](manual-assets-en/12d-seepage-head-plot.png)

Log summaries include head range, max pore pressure, gradient, Darcy velocity.

---

## 13. FAQ and conventions

### 13.1 Create a project first

Geometry / mesh / BC buttons are gated until **File → New** (or Open).

### 13.2 Vertex ≠ mesh node

- **Vertex** = geometry point  
- **Node** = mesh node (mesh first, then box-select)  

Mixing them places constraints on the wrong entities.

### 13.3 Units

Default SI: length m; E, c, stress often shown/entered as kPa (stored Pa); ρ kg/m³; φ, ψ in degrees. Stay consistent within a project.

### 13.4 Solve troubleshooting

1. Check the bottom log: missing constraints, materials, mesh, head BCs.  
2. Mohr-Coulomb non-convergence: strength params, missing initial-stress stage, oversized loads, bad supports.  
3. Seepage: material k; water / nodal head / seepage face set.  
4. Confirm OpenSees.exe is under the solvers path of the install/run directory.

### 13.5 Paths not to rely on

- Do **not** treat removed OpenSeesPy as the default solve path.  
- Product name is **OpenStrata2D**.  
- Plastic soil is **Mohr-Coulomb** or **HardeningSoil**. Drucker-Prager is no longer a material choice.

### 13.6 Save and backup

Save regularly; copy the whole project folder for milestones. `project.db` is the source of truth — avoid half-editing it outside the app.

### 13.7 Language and this manual

- UI language follows the system by default (`zh*` → Chinese, otherwise English); a saved preference wins.  
- **Help → User Manual** opens the PDF matching the **current UI language**: Chinese UI → `OpenStrata2D用户说明书.pdf`; otherwise → `OpenStrata2D_User_Manual.pdf`.

---

## Appendix A. Screenshot sources

Figures live in `docs/manual-assets-en/` (English UI; Chinese edition keeps `docs/manual-assets/`). Captured with `--lang en-US` via built-in GUI audit/demo flags (`--ui-audit`, `--pit-gui-e2e`, `--water-set-demo`, `--button-audit`, `--today-gui-verify`, `--bc-load-button-audit`, `--pick-unify-audit`, `--geom-mesh-gui-audit2`, `--stage-case-gui-audit`).

## Appendix B. Quick checklist

- [ ] Project created and saved  
- [ ] Geometry closed; faces created  
- [ ] Materials (DP/elastic/HS + k) and 1D/2D properties assigned  
- [ ] Mesh acceptable quality  
- [ ] Mechanical BCs/loads; for seepage: water / nodal head / seepage face  
- [ ] Analysis type matches stage set  
- [ ] Backend is OpenSees.exe Tcl  
- [ ] Post can show displacement/stress or total head/pore pressure  

---

*OpenStrata2D User Manual · 0.3 · EN 2026-10-23 Asia/Shanghai*
