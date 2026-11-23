# -*- coding: utf-8 -*-
"""HS verification summary bar chart from peak_summary.csv."""
from pathlib import Path
import csv
import matplotlib.pyplot as plt

HERE = Path(__file__).resolve().parent
VER = HERE.parent
csv_path = VER / "results" / "peak_summary.csv"
fig_dir = VER / "figures"
fig_dir.mkdir(parents=True, exist_ok=True)

rows = []
with csv_path.open(encoding="utf-8") as f:
    for r in csv.DictReader(f):
        rows.append(r)

labels, errs, colors = [], [], []
for r in rows:
    if r["metric"].startswith("count_"):
        continue
    try:
        e = abs(float(r["rel_err"].replace("~", "") or "0"))
    except ValueError:
        continue
    labels.append(r["case"][:28])
    errs.append(e * 100.0)
    colors.append("#2ca02c" if r["verdict"] == "PASS" else "#ff7f0e")

fig, ax = plt.subplots(figsize=(10, 4.5))
ax.bar(range(len(labels)), errs, color=colors)
ax.set_xticks(range(len(labels)))
ax.set_xticklabels(labels, rotation=25, ha="right", fontsize=8)
ax.set_ylabel("|rel err| %")
ax.set_title("Geo2D HardeningSoil verification — key relative errors")
ax.axhline(5.0, color="gray", ls="--", lw=0.8, label="5% (qf gate)")
ax.legend(loc="upper right")
fig.tight_layout()
out = fig_dir / "peak_compare_bar.png"
fig.savefig(out, dpi=140)
print("wrote", out)
