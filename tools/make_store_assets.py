"""從飯糰的圖示產生 MSIX 套件需要的各種尺寸圖示。
用法：python3 tools/make_store_assets.py <icon.png> store/Assets"""
import sys
from PIL import Image

src = Image.open(sys.argv[1]).convert("RGBA")
src = src.crop(src.getbbox())
out = sys.argv[2]

def fit(w, h, pad):
    """把圖示等比例縮放後置中放在透明畫布上；pad 是四周留白的比例。"""
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    box = int(min(w, h) * (1 - 2 * pad))
    scale = min(box / src.width, box / src.height)
    im = src.resize((max(1, round(src.width * scale)), max(1, round(src.height * scale))), Image.LANCZOS)
    canvas.alpha_composite(im, ((w - im.width) // 2, (h - im.height) // 2))
    return canvas

for scale in (100, 125, 150, 200, 400):
    k = scale / 100
    fit(round(44 * k), round(44 * k), 0.04).save(f"{out}/Square44x44Logo.scale-{scale}.png")
    fit(round(150 * k), round(150 * k), 0.16).save(f"{out}/Square150x150Logo.scale-{scale}.png")
    fit(round(310 * k), round(150 * k), 0.10).save(f"{out}/Wide310x150Logo.scale-{scale}.png")
    fit(round(50 * k), round(50 * k), 0.04).save(f"{out}/StoreLogo.scale-{scale}.png")
for size in (16, 24, 32, 48, 256):
    im = fit(size, size, 0.0)
    im.save(f"{out}/Square44x44Logo.targetsize-{size}.png")
    im.save(f"{out}/Square44x44Logo.targetsize-{size}_altform-unplated.png")
    im.save(f"{out}/Square44x44Logo.targetsize-{size}_altform-lightunplated.png")
# 商店頁面用的 300x300 標誌（上傳到 Partner Center，不放進套件）
fit(300, 300, 0.06).save(f"{out}/../listing/store-logo-300.png") if False else None
