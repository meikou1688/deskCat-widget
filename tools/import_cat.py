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
    for k in ("anchorX", "anchorY", "poleLeft", "poleRight", "surfaceY", "discLeft", "discRight", "pawX", "pawY", "contactX"):
        if k in s:
            s[k] = round(s[k] * SCALE, 1)

# ---- 量出接觸點，讓程式依圖片的實際內容對位，而不是靠猜的偏移值 ----
def opaque_rows(path):
    """回傳 {y: (最左, 最右)}，只算不透明度超過一半的像素。"""
    txt = subprocess.check_output(["convert", path, "-alpha", "extract", "-threshold", "50%", "txt:-"]).decode()
    rows = {}
    for line in txt.splitlines()[1:]:
        if "white" not in line and "#FFFFFF" not in line:
            continue
        xy = line.split(":")[0].split(",")
        x, y = int(xy[0]), int(xy[1])
        a, b = rows.get(y, (x, x))
        rows[y] = (min(a, x), max(b, x))
    return rows

# 每張圖：腳底（看得到的最低點）離錨點多遠。跳躍圖的畫布包含騰空的高度，從圓盤跳下時要扣掉
for name, s in m["sprites"].items():
    rows = opaque_rows(os.path.join(dst, s["file"]))
    s["footGap"] = round(s.get("anchorY", s["height"]) - (max(rows) + 1), 1)

climb = [m["sprites"][f] for f in m["actions"].get("Climb", {}).get("frames", [])]
if climb:
    # 攀爬圖是側面、腹部朝右：下半身最靠右的是後腳（尾巴在左邊），上半身最靠右的是前爪
    def feet(s):
        rows = opaque_rows(os.path.join(dst, s["file"]))
        half = s["height"] * 0.5
        right = max(b for y, (a, b) in rows.items() if y > half)
        foot = max(y for y, (a, b) in rows.items() if y > half and b >= right - s["width"] * 0.12)
        reach_x = max(b for a, b in rows.values())
        paw = min(y for y, (a, b) in rows.items() if b >= reach_x - s["width"] * 0.04)
        return right, foot, paw
    data = [feet(s) for s in climb]
    ext = max(range(len(data)), key=lambda i: data[i][1])       # 腿伸得最直（腳最低）的那一格
    tucked = min(range(len(data)), key=lambda i: data[i][1])    # 腿收得最高的那一格
    anchor = climb[ext].get("anchorY", climb[ext]["height"])
    for sp, d in zip(climb, data):
        sp["contactX"] = d[0]                                   # 每一格後腳最靠右的位置，播放時各自貼到柱子上
    m["climb"] = {"contactX": data[ext][0], "step": data[ext][1] - data[tucked][1],
                  "reach": round(anchor - min(d[2] for d in data), 1)}

tree = m.get("props", {}).get("tree")
if tree:
    rows = opaque_rows(os.path.join(dst, tree["file"]))
    widest = max(b - a for a, b in rows.values())
    mid = rows[tree["height"] // 2]
    tree.setdefault("poleLeft", mid[0]); tree.setdefault("poleRight", mid[1])
    top = min(y for y in rows if rows[y][1] - rows[y][0] >= widest * 0.92)   # 圓盤最寬處的上緣
    tree.setdefault("surfaceY", top)
    tree.setdefault("discLeft", rows[top][0]); tree.setdefault("discRight", rows[top][1])
    # ---- 重新組裝跳台 ----
    # 原圖是 T 形：圓盤往柱子左邊伸出一大截，貓沿著柱子爬到圓盤下方會被擋住，只能穿過去。
    # 所以把圓盤往右移到「左緣對齊柱子左緣」，貓沿柱子一路爬到頂，前爪就能直接搭上圓盤。
    # 另外原圖只比伸長身體的貓高一點，根本沒有可以爬的距離，所以把柱子接長。
    # 圓盤頂面離地的高度：貓伸長前爪構得到的高度再加兩步。跳台立在面板裡面，越矮越不會蓋到內容
    cu = climb[0]["size"] / climb[0]["height"] if climb else 0.16
    TARGET = round((m["climb"]["reach"] + 2 * m["climb"]["step"]) * cu, 1) if climb else 128.0
    path = os.path.join(dst, tree["file"])
    W, H = tree["width"], tree["height"]
    pole_w = tree["poleRight"] - tree["poleLeft"]
    ys = sorted(rows)
    disc_end = next(y for y in ys if y > tree["surfaceY"] + 5 and rows[y][1] - rows[y][0] <= pole_w + 8)
    base_start = next(y for y in ys if y > H * 0.6 and rows[y][1] - rows[y][0] > pole_w + 8)   # 底座從這裡開始變寬
    unit = tree["size"] / H                          # 每像素是幾個單位
    extra = max(0, round((TARGET - (H - tree["surfaceY"]) * unit) / unit))
    shift = round(tree["poleLeft"] - tree["discLeft"])
    pole_h = base_start - disc_end
    reps = extra // pole_h + 1
    newW, newH = W + shift, H + extra
    cmd = ["convert", "-size", f"{newW}x{newH}", "xc:none"]
    y = disc_end
    for i in range(reps + 1):                        # 柱子：原本的一段，再往下接上重複的片段
        h = pole_h if i < reps else extra - pole_h * (reps - 1) if reps > 1 else extra
        if i == 0: h = pole_h
        elif i == reps: h = extra - pole_h * (reps - 1)
        else: h = pole_h
        if h <= 0: continue
        cmd += ["(", path, "-crop", f"{W}x{h}+0+{disc_end}", "+repage", ")", "-geometry", f"+0+{y}", "-composite"]
        y += h
    cmd += ["(", path, "-crop", f"{W}x{H - base_start}+0+{base_start}", "+repage", ")", "-geometry", f"+0+{y}", "-composite"]
    # 圓盤只靠左邊一根柱子撐著看起來會倒，所以在右端再立一根同樣的柱子（連底座）
    bx0 = min(rows[r][0] for r in ys if r >= base_start); bx1 = max(rows[r][1] for r in ys if r >= base_start)
    post = path + ".post.png"
    subprocess.run(cmd + ["-crop", f"{bx1 - bx0 + 1}x{newH - disc_end}+{bx0}+{disc_end}", "+repage", post], check=True)
    dx2 = round(tree["discRight"] + shift - 60 - tree["poleRight"])
    newW = max(newW, bx1 + dx2 + 2)
    cmd[2] = f"{newW}x{newH}"
    cmd += [post, "-geometry", f"+{bx0 + dx2}+{disc_end}", "-composite"]
    cmd += ["(", path, "-crop", f"{W}x{disc_end}+0+0", "+repage", ")", "-geometry", f"+{shift}+0", "-composite"]
    tmp = path + ".tmp.png"
    subprocess.run(cmd + ["-strip", "-define", "png:compression-level=9", tmp], check=True)
    os.replace(tmp, path); os.remove(post)
    tree.update(width=newW, height=newH, size=round(newH * unit, 2), anchorY=newH,
                discLeft=tree["discLeft"] + shift, discRight=tree["discRight"] + shift)

print("climb:", m.get("climb"), "tree:", {k: tree[k] for k in ("poleLeft", "poleRight", "surfaceY", "discLeft", "discRight")} if tree else None)

json.dump(m, open(os.path.join(dst, "sprites.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print(f"{len(m['sprites'])} 張圖匯入 {dst}")
