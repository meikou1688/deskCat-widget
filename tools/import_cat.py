"""把設計交付的貓圖資料夾匯入 Assets/cat/。

只複製動作與表情實際用到的圖，並把圖片縮小一半（原圖是放大過的，細節只有一半），
同時把 sprites.json 裡的像素數值跟著減半。這樣安裝檔比較小，執行時也省記憶體。

用法：python3 tools/import_cat.py <來源資料夾>
"""
import json, os, shutil, subprocess, sys

src = sys.argv[1]
dst = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "Assets", "cat")
KEEP = set()
SCALE = 0.5

m = json.load(open(os.path.join(src, "sprites.json"), encoding="utf-8"))
used = {f for a in m["actions"].values() for f in a["frames"]} | set(m.get("expressions", {}).values()) | KEEP
top = m.get("top", {})
for key in ("frames", "blink", "tail"):
    used |= set(top.get(key, []))
m["sprites"] = {k: v for k, v in m["sprites"].items() if k in used}

shutil.rmtree(dst, ignore_errors=True)
os.makedirs(dst)
for name, s in list(m["sprites"].items()) + list(m.get("props", {}).items()):
    w, h = round(s["width"] * SCALE), round(s["height"] * SCALE)
    # facing 只接受 1 或 -1；正面的圖當作 1
    if s.get("facing") not in (1, -1):
        s["facing"] = 1
    # 這幾張去背後邊緣留有一圈深色殘影，把透明邊界往內收一點
    # 做法：把不透明的範圍往內縮幾個像素當遮罩，再和原本的透明度相乘
    fringe = []
    if name.startswith("top_"):
        fringe = ["(", "-clone", "0", "-alpha", "extract", ")",
                  "(", "-clone", "1", "-threshold", "60%", "-morphology", "Erode", "Disk:5", "-blur", "0x1", ")",
                  "(", "-clone", "1,2", "-compose", "Multiply", "-composite", ")",
                  "-delete", "1,2", "-alpha", "off", "-compose", "CopyOpacity", "-composite"]
    subprocess.run(["convert", os.path.join(src, s["file"]), *fringe, "-filter", "Lanczos", "-resize", f"{w}x{h}!",
                    "-strip", "-define", "png:compression-level=9", os.path.join(dst, s["file"])], check=True)
    s["width"], s["height"] = w, h
    for k in ("anchorX", "anchorY"):
        if k in s:
            s[k] = round(s[k] * SCALE, 1)
json.dump(m, open(os.path.join(dst, "sprites.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(f"{len(m['sprites'])} 張圖匯入 {dst}")
