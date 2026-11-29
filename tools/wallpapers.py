"""Original macOS-flavoured wallpapers (pure PIL). Usage: walls.py <outdir> [W H]"""
import sys, os, math, random
from PIL import Image, ImageDraw, ImageFilter, ImageChops

out = sys.argv[1]
W, H = (int(sys.argv[2]), int(sys.argv[3])) if len(sys.argv) > 3 else (2880, 1800)
os.makedirs(out, exist_ok=True)

def lerp(a, b, t): return tuple(int(round(x + (y - x) * t)) for x, y in zip(a, b))

def vgrad(w, h, stops):
    """vertical gradient through (pos, color) stops"""
    col = Image.new("RGB", (1, h))
    for y in range(h):
        t = y / max(1, h - 1)
        for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
            if p0 <= t <= p1:
                col.putpixel((0, y), lerp(c0, c1, (t - p0) / max(1e-6, p1 - p0))); break
    return col.resize((w, h))

def glow(img, cx, cy, rx, ry, color, strength):
    sw, sh = W // 8, H // 8
    layer = Image.new("RGB", (sw, sh))
    ImageDraw.Draw(layer).ellipse(((cx - rx) * sw, (cy - ry) * sh, (cx + rx) * sw, (cy + ry) * sh),
                                  fill=tuple(int(c * strength) for c in color))
    layer = layer.filter(ImageFilter.GaussianBlur(min(rx * sw, ry * sh) * 0.8)).resize((W, H), Image.BICUBIC)
    return ImageChops.add(img, layer)

def curve(y0, waves, x):
    return y0 + sum(a * math.sin(2 * math.pi * (f * x / W + p)) for a, f, p in waves)

def hill(img, y0, waves, top, bottom, blur=0, rim=None):
    """filled smooth hill with its own vertical gradient"""
    pts = [(x, H * curve(y0, waves, x)) for x in range(-20, W + 40, 12)]
    mask = Image.new("L", (W, H), 0)
    ImageDraw.Draw(mask).polygon(pts + [(W + 40, H + 10), (-20, H + 10)], fill=255)
    if blur: mask = mask.filter(ImageFilter.GaussianBlur(blur))
    ymin = int(min(p[1] for p in pts))
    fill = Image.new("RGB", (W, H), top)
    fill.paste(vgrad(W, max(1, H - ymin), [(0, top), (1, bottom)]), (0, max(0, ymin)))
    img.paste(fill, (0, 0), mask)
    if rim:  # soft light along the crest
        line = Image.new("L", (W, H), 0)
        ImageDraw.Draw(line).line(pts, fill=rim[1], width=max(2, W // 700))
        line = line.filter(ImageFilter.GaussianBlur(W / 900))
        img.paste(Image.new("RGB", (W, H), rim[0]), (0, 0), line)

def ribbon(img, y0, amp, freq, phase, thick, color, alpha, blur):
    layer = Image.new("RGBA", (W, H), color + (0,))
    top, bot = [], []
    for x in range(-40, W + 60, 12):
        t = x / W
        y = H * (y0 + amp * math.sin(2 * math.pi * (t * freq + phase)) + amp * 0.35 * math.sin(2 * math.pi * (t * freq * 2.3 + phase * 1.7)))
        top.append((x, y)); bot.append((x, y + H * thick * (0.6 + 0.4 * math.sin(2 * math.pi * (t * 1.3 + phase)))))
    ImageDraw.Draw(layer).polygon(top + bot[::-1], fill=color + (alpha,))
    layer = layer.filter(ImageFilter.GaussianBlur(blur))
    return Image.alpha_composite(img.convert("RGBA"), layer).convert("RGB")

def finish(img, name, vignette=0.22, grain=3):
    sw, sh = W // 8, H // 8
    if vignette:
        v = Image.new("L", (sw, sh), 0)
        ImageDraw.Draw(v).ellipse((-sw * 0.3, -sh * 0.35, sw * 1.3, sh * 1.35), fill=255)
        v = v.filter(ImageFilter.GaussianBlur(sw * 0.2)).resize((W, H), Image.BICUBIC)
        lo = int(255 * (1 - vignette))
        v = v.point(lambda p: lo + p * (255 - lo) // 255)
        img = ImageChops.multiply(img, Image.merge("RGB", (v, v, v)))
    noise = Image.effect_noise((W, H), grain).convert("RGB")
    img = ImageChops.add(img, noise, 1.0, -128)
    img.save(os.path.join(out, name), quality=95, subsampling=0, optimize=True)
    print("ok", name)

# 1 — Alacakaranlık Tepeleri: dusk sky over rolling hills (light falls off with distance)
img = vgrad(W, H, [(0, (34, 28, 92)), (0.35, (120, 70, 160)), (0.55, (246, 150, 130)), (0.7, (255, 196, 150)), (1, (255, 210, 170))])
img = glow(img, 0.62, 0.58, 0.22, 0.12, (255, 190, 120), 0.55)
hill(img, 0.60, [(0.035, 0.9, 0.1), (0.015, 2.3, 0.4)], (196, 120, 160), (150, 90, 150), blur=3, rim=((255, 220, 200), 90))
hill(img, 0.68, [(0.045, 0.7, 0.55), (0.02, 1.9, 0.2)], (130, 78, 150), (92, 56, 130), blur=2, rim=((255, 200, 200), 70))
hill(img, 0.77, [(0.05, 0.6, 0.85), (0.018, 2.1, 0.6)], (82, 48, 120), (52, 30, 92), blur=1.5, rim=((240, 170, 200), 60))
hill(img, 0.87, [(0.045, 0.8, 0.3), (0.02, 2.6, 0.1)], (42, 24, 74), (22, 12, 44), blur=1, rim=((220, 150, 200), 50))
finish(img, "01-alacakaranlik-tepeleri.jpg", vignette=0.18)

# 2 — Gece Tepeleri: the same landscape at night, cool blues
img = vgrad(W, H, [(0, (6, 10, 30)), (0.45, (18, 36, 86)), (0.7, (40, 70, 140)), (1, (60, 90, 160))])
img = glow(img, 0.3, 0.55, 0.25, 0.14, (90, 150, 255), 0.45)
rnd = random.Random(7); d = ImageDraw.Draw(img)
for _ in range(int(W * H / 9000)):  # faint stars in the upper sky
    x, y = rnd.random() * W, (rnd.random() ** 1.6) * H * 0.55
    b = rnd.randint(90, 230); r = rnd.choice([1, 1, 1, 2])
    d.ellipse((x, y, x + r, y + r), fill=(b, b, min(255, b + 20)))
hill(img, 0.62, [(0.03, 0.8, 0.3), (0.015, 2.2, 0.7)], (52, 80, 150), (36, 60, 120), blur=3, rim=((150, 190, 255), 80))
hill(img, 0.71, [(0.045, 0.65, 0.75), (0.02, 1.8, 0.1)], (30, 52, 112), (20, 36, 86), blur=2, rim=((130, 170, 255), 60))
hill(img, 0.80, [(0.05, 0.55, 0.05), (0.018, 2.4, 0.5)], (16, 30, 72), (10, 18, 50), blur=1.5, rim=((110, 150, 240), 50))
hill(img, 0.90, [(0.04, 0.9, 0.6), (0.02, 2.7, 0.3)], (8, 14, 40), (4, 8, 24), blur=1, rim=((90, 120, 220), 40))
finish(img, "02-gece-tepeleri.jpg", vignette=0.25)

# 3 — Sıvı Cam: soft liquid colour ribbons on deep violet
img = vgrad(W, H, [(0, (24, 14, 60)), (1, (40, 10, 50))])
for g in [(0.15, 0.25, 0.35, 0.4, (120, 70, 255), 0.6), (0.85, 0.3, 0.3, 0.35, (30, 120, 255), 0.55),
          (0.8, 0.9, 0.35, 0.3, (255, 60, 150), 0.6), (0.2, 0.95, 0.3, 0.25, (20, 210, 200), 0.4)]:
    img = glow(img, *g)
k = W / 2880
for y0, amp, fr, ph, th, col, a, bl in [(0.18, 0.08, 0.9, 0.05, 0.22, (160, 110, 255), 120, 40), (0.36, 0.1, 0.8, 0.35, 0.2, (80, 160, 255), 110, 36),
                                         (0.52, 0.09, 1.0, 0.6, 0.18, (255, 110, 190), 120, 34), (0.68, 0.07, 0.85, 0.85, 0.16, (255, 180, 120), 100, 30)]:
    img = ribbon(img, y0, amp, fr, ph, th, col, a, bl * k)
finish(img, "03-sivi-cam.jpg")

# 4 — Gün Doğumu Dalgaları: bright, warm version for light mode
img = vgrad(W, H, [(0, (255, 236, 220)), (0.5, (255, 200, 190)), (1, (240, 170, 210))])
img = glow(img, 0.25, 0.3, 0.3, 0.3, (255, 210, 140), 0.25)
for y0, amp, fr, ph, th, col, a, bl in [(0.30, 0.07, 0.8, 0.1, 0.2, (255, 150, 120), 150, 26), (0.45, 0.08, 0.9, 0.45, 0.2, (250, 110, 150), 140, 24),
                                         (0.60, 0.07, 0.75, 0.7, 0.2, (190, 110, 220), 150, 22), (0.75, 0.06, 0.95, 0.95, 0.25, (120, 120, 240), 160, 20)]:
    img = ribbon(img, y0, amp, fr, ph, th, col, a, bl * k)
finish(img, "04-gun-dogumu-dalgalari.jpg", vignette=0.08, grain=2)

# 5 — Okyanus Akışı: teal/blue flowing layers
img = vgrad(W, H, [(0, (4, 24, 48)), (0.6, (6, 60, 96)), (1, (10, 90, 120))])
img = glow(img, 0.75, 0.25, 0.3, 0.3, (40, 200, 230), 0.4)
img = glow(img, 0.2, 0.8, 0.3, 0.25, (40, 90, 255), 0.45)
for y0, amp, fr, ph, th, col, a, bl in [(0.25, 0.09, 0.7, 0.2, 0.22, (40, 200, 210), 100, 34), (0.42, 0.1, 0.85, 0.55, 0.2, (40, 130, 255), 110, 30),
                                         (0.6, 0.08, 0.75, 0.9, 0.2, (90, 230, 200), 90, 28), (0.76, 0.07, 0.9, 0.25, 0.22, (30, 80, 200), 130, 24)]:
    img = ribbon(img, y0, amp, fr, ph, th, col, a, bl * k)
finish(img, "05-okyanus-akisi.jpg")

# 6 — Gece Yarısı: minimal dark gradient with a single soft glow (calm, OLED friendly)
img = vgrad(W, H, [(0, (8, 8, 14)), (1, (14, 12, 26))])
img = glow(img, 0.5, 1.05, 0.55, 0.35, (110, 80, 255), 0.55)
img = glow(img, 0.5, 1.1, 0.25, 0.18, (255, 120, 180), 0.35)
finish(img, "06-gece-yarisi.jpg", vignette=0.1, grain=2)
