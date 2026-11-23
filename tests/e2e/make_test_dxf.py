"""端到端测试 DXF：多图层、闭合多段线（含凸度圆弧段）、直线、圆、圆弧。
用法：python make_test_dxf.py <输出.dxf>"""
import sys, ezdxf

doc = ezdxf.new("R2010")
for n, c in (("SOIL_OUT", 7), ("LAYER", 3), ("PILE", 1), ("HOLE", 5), ("ARC", 4), ("NOTE", 2)):
    doc.layers.add(n, color=c)
msp = doc.modelspace()
# 外框 30 x 15（顶边中段含一个下凹凸度弧段：x 12→18，bulge=-0.25）
msp.add_lwpolyline([(0, -15, 0), (30, -15, 0), (30, 0, 0), (18, 0, -0.25), (12, 0, 0), (0, 0, 0)], format="xyb", close=True, dxfattribs={"layer": "SOIL_OUT"})
msp.add_line((0, -6), (30, -6), dxfattribs={"layer": "LAYER"})            # 分层线
msp.add_line((8, 0), (8, -10), dxfattribs={"layer": "PILE"})              # 桩
msp.add_circle((22, -10), 1.5, dxfattribs={"layer": "HOLE"})              # 圆孔（下层内）
msp.add_arc((5, -15), 2.0, 0, 180, dxfattribs={"layer": "ARC"})           # 底边上的半圆（独立圆弧，形成小面）
msp.add_text("Geo2D 测试", dxfattribs={"layer": "NOTE"}).set_placement((1, 1))
doc.saveas(sys.argv[1])
print("ok", sys.argv[1])
