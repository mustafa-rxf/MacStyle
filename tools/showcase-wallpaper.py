"""Original abstract wallpaper for README screenshots: deep indigo base, soft glowing colour fields and
flowing translucent ribbons (so Liquid Glass refraction has something to bend). Pure PIL."""
import sys, math
from PIL import Image, ImageDraw, ImageFilter, ImageChops

out, W, H = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
sw, sh = W // 8, H // 8  # colour fields are smooth: paint small, upscale

# base: indigo -> deep plum
grad = Image.new("RGB", (1, sh))
for y in range(sh):
    t = y / (sh - 1)
    grad.putpixel((0, y), tuple(int(a + (b - a) * t) for a, b in zip((16, 14, 46), (30, 12, 44))))
base = grad.resize((sw, sh))

def glow(cx, cy, rx, ry, color, strength):
    layer = Image.new("RGB", (sw, sh), (0, 0, 0))
    d = ImageDraw.Draw(layer)
    c = tuple(int(ch * strength) for ch in color)
    d.ellipse(((cx - rx) * sw, (cy - ry) * sh, (cx + rx) * sw, (cy + ry) * sh), fill=c)
    return layer.filter(ImageFilter.GaussianBlur(min(rx * sw, ry * sh) * 0.7))

for g in [(0.16, 0.20, 0.30, 0.38, (120, 80, 255), 0.62),   # violet
          (0.82, 0.26, 0.30, 0.34, (40, 110, 255), 0.55),   # blue
          (0.90, 0.94, 0.32, 0.30, (255, 70, 140), 0.66),   # pink
          (0.08, 0.98, 0.24, 0.22, (20, 200, 210), 0.42),   # teal
          (0.56, 0.64, 0.15, 0.13, (255, 150, 70), 0.34)]:  # warm core
    base = ImageChops.add(base, glow(*g))
base = base.resize((W, H), Image.BICUBIC).convert("RGBA")

def ribbon(phase, amp, y0, thick, color, alpha, blur):
    # transparent pixels carry the ribbon colour too, so blurring never darkens the edges
    layer = Image.new("RGBA", (W, H), color + (0,))
    rim = Image.new("RGBA", (W, H), (255, 255, 255, 0))
    d = ImageDraw.Draw(layer)
    top, bot = [], []
    for x in range(0, W + 40, 16):
        t = x / W
        y = H * (y0 + amp * math.sin(2 * math.pi * (t * 1.1 + phase)) + 0.05 * math.sin(2 * math.pi * (t * 2.7 + phase * 2)))
        top.append((x, y))
        bot.append((x, y + thick * H * (0.75 + 0.25 * math.sin(2 * math.pi * (t * 1.7 + phase)))))
    d.polygon(top + bot[::-1], fill=color + (alpha,))
    ImageDraw.Draw(rim).line(top, fill=(255, 255, 255, 120), width=max(2, W // 900))  # bright rim
    layer = layer.filter(ImageFilter.GaussianBlur(blur))
    return Image.alpha_composite(layer, rim.filter(ImageFilter.GaussianBlur(max(1, blur * 0.25))))

k = W / 2880
for (ph, amp, y0, th, col, a, bl) in [
    (0.05, 0.10, 0.36, 0.20, (150, 110, 255), 58, 14),
    (0.30, 0.12, 0.52, 0.18, (70, 150, 255), 52, 10),
    (0.55, 0.09, 0.66, 0.16, (255, 110, 170), 58, 9),
    (0.80, 0.07, 0.78, 0.14, (255, 175, 110), 44, 7),
]:
    base = Image.alpha_composite(base, ribbon(ph, amp, y0, th, col, a, bl * k))
img = base.convert("RGB")

# vignette
vig = Image.new("L", (sw, sh), 0)
ImageDraw.Draw(vig).ellipse((-sw * 0.25, -sh * 0.3, sw * 1.25, sh * 1.3), fill=255)
vig = vig.filter(ImageFilter.GaussianBlur(sw * 0.18)).resize((W, H), Image.BICUBIC)
vig = vig.point(lambda p: int(180 + p * 75 / 255))  # edges ~70% brightness
img = ImageChops.multiply(img, Image.merge("RGB", (vig, vig, vig)))

# fine grain so gradients don't band
noise = Image.effect_noise((W, H), 3).convert("RGB")
img = ImageChops.add(img, noise, scale=1.0, offset=-128)
img.save(out)
print("ok", out)
