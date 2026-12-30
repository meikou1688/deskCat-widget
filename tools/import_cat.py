"""把設計交付的貓圖資料夾匯入 Assets/cat/。

只複製動作與表情實際用到的圖，並把圖片縮小一半（原圖是放大過的，細節只有一半），
同時把 sprites.json 裡的像素數值跟著減半。這樣安裝檔比較小，執行時也省記憶體。

用法：python3 tools/import_cat.py <來源資料夾>
"""
import json, os, shutil, subprocess, sys

src = sys.argv[1]
dst = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "Assets", "cat")
KEEP = {"crouch"}   # 面板上緣那隻貓平常用的姿勢
SCALE = 0.5

m = json.load(open(os.path.join(src, "sprites.json"), encoding="utf-8"))
used = {f for a in m["actions"].values() for f in a["frames"]} | set(m.get("expressions", {}).values()) | KEEP
used |= set(m.get("top", {}).get("frames", []))
m["sprites"] = {k: v for k, v in m["sprites"].items() if k in used}

shutil.rmtree(dst, ignore_errors=True)
os.makedirs(dst)
for name, s in list(m["sprites"].items()) + list(m.get("props", {}).items()):
    w, h = round(s["width"] * SCALE), round(s["height"] * SCALE)
    subprocess.run(["convert", os.path.join(src, s["file"]), "-filter", "Lanczos", "-resize", f"{w}x{h}!",
                    "-strip", "-define", "png:compression-level=9", os.path.join(dst, s["file"])], check=True)
    s["width"], s["height"] = w, h
    for k in ("anchorX", "anchorY"):
        if k in s:
            s[k] = round(s[k] * SCALE, 1)
json.dump(m, open(os.path.join(dst, "sprites.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(f"{len(m['sprites'])} 張圖匯入 {dst}")
