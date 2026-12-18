"""Procedural facade / street textures for Zone 1 (greybox-plus). Metric tiles so UVs stay in metres:

  Office / Brick / Curtain / Apartment  : 512 x 512 px  = 4 m wide x 4 m tall  (one floor bay, loop-free in X and Y)
  Storefront_Stone / Storefront_Brick   : 512 x 768 px  = 4 m wide x 6 m tall  (the ground-floor band)
  Roof, Asphalt, Sidewalk               : 512 x 512 px  = 4 m x 4 m

Each set writes _Diffuse, _Normal, _MetSmoothAO (R metallic, G AO, A smoothness) like TestArena's generate_textures.py
into Assets/Levels/Zone1/Textures/.   Run: python3 ArtSource/Blender/generate_zone1_textures.py
"""
import os
import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "Levels", "Zone1", "Textures"))
os.makedirs(OUT, exist_ok=True)
PPM = 128  # pixels per metre


def noise(h, w, cells, seed):
    """Periodic value noise (seamless) with `cells` lattice cells across the tile."""
    rng = np.random.default_rng(seed)
    g = rng.random((cells, cells)).astype(np.float32)
    y = np.linspace(0, cells, h, endpoint=False, dtype=np.float32)
    x = np.linspace(0, cells, w, endpoint=False, dtype=np.float32)
    y0 = np.floor(y).astype(int) % cells; x0 = np.floor(x).astype(int) % cells
    y1 = (y0 + 1) % cells; x1 = (x0 + 1) % cells
    fy = (y - np.floor(y))[:, None]; fx = (x - np.floor(x))[None, :]
    fy = fy * fy * (3 - 2 * fy); fx = fx * fx * (3 - 2 * fx)
    a = g[y0][:, x0]; b = g[y0][:, x1]; c = g[y1][:, x0]; d = g[y1][:, x1]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(h, w, seed, base=4, octaves=4):
    out = np.zeros((h, w), np.float32); amp = 1.0; tot = 0.0
    for o in range(octaves):
        out += amp * noise(h, w, base * (2 ** o), seed + o * 17); tot += amp; amp *= 0.5
    return out / tot


class Tex:
    """Three parallel layers painted together: albedo (RGB), height (L float), smoothness (L float)."""
    def __init__(self, w_m, h_m, base_rgb, base_smooth, seed, grain=0.06):
        self.w = int(w_m * PPM); self.h = int(h_m * PPM); self.hm = h_m; self.seed = seed
        n = fbm(self.h, self.w, seed, 4, 4)
        n2 = fbm(self.h, self.w, seed + 99, 32, 2)
        base = np.array(base_rgb, np.float32)[None, None, :]
        self.alb = np.clip(base * (1 + (n[..., None] - 0.5) * grain * 4 + (n2[..., None] - 0.5) * grain * 2), 0, 1)
        self.height = n * 0.01
        self.smooth = np.full((self.h, self.w), base_smooth, np.float32) + (n - 0.5) * 0.1
        self.metal = np.zeros((self.h, self.w), np.float32)

    def _box(self, x0, y0, x1, y1):
        # metres from tile bottom-left -> pixel slices (image rows run top->bottom)
        px0 = int(round(x0 * PPM)); px1 = int(round(x1 * PPM))
        py0 = self.h - int(round(y1 * PPM)); py1 = self.h - int(round(y0 * PPM))
        return slice(max(py0, 0), min(py1, self.h)), slice(max(px0, 0), min(px1, self.w))

    def rect(self, x0, y0, x1, y1, rgb=None, height=None, smooth=None, metal=None, grad=None):
        sy, sx = self._box(x0, y0, x1, y1)
        if rgb is not None:
            c = np.array(rgb, np.float32)
            if grad is not None:   # vertical gradient: (top_mult, bottom_mult)
                hh = sy.stop - sy.start
                m = np.linspace(grad[0], grad[1], hh, dtype=np.float32)[:, None, None]
                self.alb[sy, sx] = np.clip(c[None, None, :] * m, 0, 1)
            else:
                self.alb[sy, sx] = c
        if height is not None: self.height[sy, sx] = height
        if smooth is not None: self.smooth[sy, sx] = smooth
        if metal is not None: self.metal[sy, sx] = metal

    def frame(self, x0, y0, x1, y1, t, rgb, height, smooth=0.3, metal=0.0):
        self.rect(x0, y0, x1, y0 + t, rgb, height, smooth, metal)
        self.rect(x0, y1 - t, x1, y1, rgb, height, smooth, metal)
        self.rect(x0, y0, x0 + t, y1, rgb, height, smooth, metal)
        self.rect(x1 - t, y0, x1, y1, rgb, height, smooth, metal)

    def save(self, name):
        alb = (np.clip(self.alb, 0, 1) * 255).astype(np.uint8)
        Image.fromarray(alb, "RGB").save(os.path.join(OUT, name + "_Diffuse.png"))
        hgt = self.height
        # periodic gradients -> tangent-space normal (V up => flip dy)
        dx = (np.roll(hgt, -1, 1) - np.roll(hgt, 1, 1)) * 0.5 * PPM
        dy = (np.roll(hgt, 1, 0) - np.roll(hgt, -1, 0)) * 0.5 * PPM
        nx, ny, nz = -dx * 2.0, -dy * 2.0, np.ones_like(hgt)
        l = np.sqrt(nx * nx + ny * ny + nz * nz)
        nrm = np.stack([nx / l, ny / l, nz / l], -1) * 0.5 + 0.5
        Image.fromarray((nrm * 255).astype(np.uint8), "RGB").save(os.path.join(OUT, name + "_Normal.png"))
        ao = np.clip(1.0 - np.abs(hgt - hgt.mean()) * 6.0, 0.55, 1.0)
        ms = np.stack([self.metal, ao, np.zeros_like(ao), np.clip(self.smooth, 0.02, 0.98)], -1)
        Image.fromarray((ms * 255).astype(np.uint8), "RGBA").save(os.path.join(OUT, name + "_MetSmoothAO.png"))


def glass(t, x0, y0, x1, y1, base=(0.10, 0.20, 0.30), seed=0):
    """Reflective window glass with a diagonal sky reflection streak."""
    t.rect(x0, y0, x1, y1, base, -0.03, 0.92, 0.0, grad=(1.5, 0.7))
    sy, sx = t._box(x0, y0, x1, y1)
    hh = sy.stop - sy.start; ww = sx.stop - sx.start
    yy, xx = np.mgrid[0:hh, 0:ww].astype(np.float32)
    streak = np.clip(1.0 - np.abs((xx + yy * 0.6) % (ww * 0.9) - ww * 0.35) / (ww * 0.12), 0, 1) * 0.12
    t.alb[sy, sx] = np.clip(t.alb[sy, sx] + streak[..., None], 0, 1)


def office(tint, name, seed):
    t = Tex(4, 4, tint, 0.12, seed)
    t.rect(0, 0, 4, 0.30, tuple(np.array(tint) * 0.82), 0.015, 0.1)           # slab edge / spandrel
    for x0 in (0.30, 2.15):
        glass(t, x0 + 0.08, 0.85, x0 + 1.55 - 0.08, 3.30 - 0.08)
        t.frame(x0, 0.85, x0 + 1.55, 3.30, 0.08, (0.12, 0.12, 0.13), 0.03, 0.35, 0.5)
        t.rect(x0 + 0.76, 0.93, x0 + 0.79, 3.22, (0.12, 0.12, 0.13), 0.03, 0.35, 0.5)   # mullion
        t.rect(x0 - 0.05, 0.78, x0 + 1.60, 0.85, tuple(np.array(tint) * 1.12), 0.04, 0.1)  # sill
    t.save(name)


def brick(tint, name, seed):
    t = Tex(4, 4, tint, 0.06, seed, grain=0.10)
    rng = np.random.default_rng(seed)
    bh, bw = 0.075, 0.25
    mortar = (0.55, 0.54, 0.50)
    t.rect(0, 0, 4, 4, mortar, -0.012, 0.05)
    rows = int(4 / bh)
    for r in range(rows):
        off = (r % 2) * bw * 0.5
        y = r * bh
        for k in range(-1, int(4 / bw) + 2):
            x = k * bw + off
            v = 0.85 + rng.random() * 0.3
            c = tuple(np.clip(np.array(tint) * v, 0, 1))
            t.rect(max(x + 0.008, 0), y + 0.008, min(x + bw - 0.008, 4), y + bh - 0.008, c, 0.0, 0.07)
    # punched windows with stone lintel + sill, muntins
    for x0 in (1.15,):
        glass(t, x0, 0.95, x0 + 1.7, 3.05, base=(0.07, 0.10, 0.14))
        t.rect(x0 - 0.12, 3.05, x0 + 1.82, 3.30, (0.72, 0.70, 0.64), 0.02, 0.08)       # lintel
        t.rect(x0 - 0.12, 0.78, x0 + 1.82, 0.95, (0.72, 0.70, 0.64), 0.03, 0.08)       # sill
        t.rect(x0 + 0.82, 0.95, x0 + 0.88, 3.05, (0.82, 0.80, 0.74), 0.025, 0.25)      # vertical muntin
        for yy in (1.65, 2.35):
            t.rect(x0, yy, x0 + 1.7, yy + 0.05, (0.82, 0.80, 0.74), 0.025, 0.25)
    t.save(name)


def curtain(tint, name, seed):
    t = Tex(4, 4, tint, 0.8, seed, grain=0.02)
    rng = np.random.default_rng(seed)
    t.rect(0, 0, 4, 0.95, tuple(np.array(tint) * 0.55), 0.01, 0.35, 0.6)               # opaque spandrel panel
    for i in range(2):
        for j in range(1):
            x0 = i * 2.0; v = 0.8 + rng.random() * 0.45
            glass(t, x0 + 0.05, 0.95, x0 + 1.95, 3.95, base=tuple(np.clip(np.array(tint) * v, 0, 1)))
    for x in (0.0, 2.0):
        t.rect(x - 0.04, 0, x + 0.04, 4, (0.35, 0.37, 0.40), 0.03, 0.5, 0.8)           # mullions
    t.rect(0, 0.93, 4, 1.0, (0.35, 0.37, 0.40), 0.03, 0.5, 0.8)                         # transom
    t.rect(0, 3.96, 4, 4.0, (0.35, 0.37, 0.40), 0.03, 0.5, 0.8)
    t.save(name)


def apartment(tint, name, seed):
    t = Tex(4, 4, tint, 0.05, seed, grain=0.09)
    t.rect(0, 0, 4, 0.22, tuple(np.array(tint) * 0.88), 0.04, 0.05)                    # balcony slab / belt course
    for x0 in (0.40, 2.45):
        glass(t, x0, 1.00, x0 + 1.15, 2.75, base=(0.12, 0.16, 0.20))
        t.frame(x0 - 0.06, 0.94, x0 + 1.21, 2.81, 0.06, (0.90, 0.88, 0.82), 0.03, 0.2)
        t.rect(x0 - 0.12, 2.81, x0 + 1.27, 2.95, tuple(np.array(tint) * 0.8), 0.02, 0.05)     # hood
        t.rect(x0 - 0.10, 0.84, x0 + 1.25, 0.94, (0.85, 0.83, 0.78), 0.03, 0.1)               # sill
        t.rect(x0 - 0.35, 1.00, x0 - 0.12, 2.75, tuple(np.array(tint) * 0.65), 0.03, 0.08)    # shutters
        t.rect(x0 + 1.27, 1.00, x0 + 1.50, 2.75, tuple(np.array(tint) * 0.65), 0.03, 0.08)
    for k in range(14):                                                                  # balcony rail bars
        x = 2.20 + k * 0.1
        t.rect(x, 0.22, x + 0.02, 0.80, (0.12, 0.12, 0.13), 0.03, 0.4, 0.6)
    t.rect(2.20, 0.80, 3.60, 0.84, (0.12, 0.12, 0.13), 0.03, 0.4, 0.6)
    t.save(name)


def storefront(base, plinth, name, seed, brick_wall=False, awning=None):
    t = Tex(4, 6, base, 0.10, seed, grain=0.08)
    if brick_wall:
        rng = np.random.default_rng(seed)
        t.rect(0, 0, 4, 6, (0.50, 0.49, 0.46), -0.012, 0.05)
        for r in range(int(6 / 0.075)):
            off = (r % 2) * 0.125
            for k in range(-1, 18):
                x = k * 0.25 + off
                c = tuple(np.clip(np.array(base) * (0.85 + rng.random() * 0.3), 0, 1))
                t.rect(max(x + 0.008, 0), r * 0.075 + 0.008, min(x + 0.242, 4), r * 0.075 + 0.067, c, 0.0, 0.07)
    t.rect(0, 0, 4, 0.85, plinth, 0.025, 0.25)                                           # plinth / kick plate
    glass(t, 0.30, 1.00, 3.70, 4.00, base=(0.05, 0.07, 0.09))
    t.rect(0.35, 1.05, 3.65, 3.95, (0.05, 0.06, 0.07), -0.05, 0.9, 0.0, grad=(1.4, 0.6))
    glass(t, 0.35, 1.05, 3.65, 3.95, base=(0.07, 0.10, 0.13))
    t.frame(0.30, 1.00, 3.70, 4.00, 0.07, (0.62, 0.64, 0.67), 0.04, 0.55, 0.9)           # aluminium frame
    t.rect(1.97, 1.00, 2.03, 4.00, (0.62, 0.64, 0.67), 0.04, 0.55, 0.9)                   # centre mullion
    t.rect(0.30, 3.20, 3.70, 3.26, (0.62, 0.64, 0.67), 0.04, 0.55, 0.9)                   # transom
    t.rect(0.15, 4.10, 3.85, 5.30, tuple(np.array(base) * 0.55), 0.03, 0.2)              # sign band
    t.rect(0.25, 4.25, 3.75, 5.15, tuple(np.array(base) * 0.75), 0.04, 0.3)
    if awning:
        for i in range(16):
            c = awning if i % 2 == 0 else (0.92, 0.90, 0.86)
            t.rect(i * 0.25, 4.00, (i + 1) * 0.25, 4.12, c, 0.05, 0.15)
    t.rect(0, 5.70, 4, 6.0, tuple(np.array(base) * 0.85), 0.03, 0.1)                     # cornice
    t.save(name)


def roof(name, seed):
    t = Tex(4, 4, (0.30, 0.31, 0.32), 0.10, seed, grain=0.12)
    fine = fbm(t.h, t.w, seed + 5, 64, 2)
    t.alb = np.clip(t.alb * (0.85 + fine[..., None] * 0.3), 0, 1)
    t.height += fine * 0.02
    for k in range(5):
        t.rect(k * 1.0 - 0.01, 0, k * 1.0 + 0.01, 4, (0.18, 0.18, 0.19), -0.02, 0.05)     # seams
    t.save(name)


def asphalt(name, seed):
    t = Tex(4, 4, (0.17, 0.17, 0.18), 0.12, seed, grain=0.14)
    fine = fbm(t.h, t.w, seed + 3, 128, 1)
    t.alb = np.clip(t.alb * (0.85 + fine[..., None] * 0.35), 0, 1)
    t.height += fine * 0.015
    rng = np.random.default_rng(seed)
    img = Image.new("L", (t.w, t.h), 0); d = ImageDraw.Draw(img)
    for _ in range(6):                                                                   # hairline cracks (wrap-safe: stay inside)
        x, y = rng.integers(40, t.w - 40), rng.integers(40, t.h - 40)
        for _ in range(30):
            nx, ny = x + rng.integers(-14, 15), y + rng.integers(-14, 15)
            d.line([(x, y), (nx, ny)], fill=255, width=2); x, y = int(np.clip(nx, 8, t.w - 8)), int(np.clip(ny, 8, t.h - 8))
    cr = np.asarray(img, np.float32) / 255.0
    t.alb *= (1 - 0.5 * cr[..., None]); t.height -= cr * 0.02
    t.save(name)


def sidewalk(name, seed):
    t = Tex(4, 4, (0.55, 0.55, 0.53), 0.08, seed, grain=0.10)
    for k in range(5):
        t.rect(k * 1.0 - 0.012, 0, k * 1.0 + 0.012, 4, (0.28, 0.28, 0.27), -0.02, 0.04)
        t.rect(0, k * 1.0 - 0.012, 4, k * 1.0 + 0.012, (0.28, 0.28, 0.27), -0.02, 0.04)
    rng = np.random.default_rng(seed)
    for i in range(4):
        for j in range(4):
            v = 0.9 + rng.random() * 0.2
            sy, sx = t._box(i + 0.02, j + 0.02, i + 0.98, j + 0.98)
            t.alb[sy, sx] = np.clip(t.alb[sy, sx] * v, 0, 1)
    t.save(name)


if __name__ == "__main__":
    office((0.62, 0.62, 0.60), "Office_A", 11)
    office((0.46, 0.52, 0.60), "Office_B", 12)
    brick((0.58, 0.28, 0.20), "Brick_A", 21)
    brick((0.42, 0.30, 0.24), "Brick_B", 22)
    curtain((0.12, 0.30, 0.36), "Curtain_A", 31)
    curtain((0.16, 0.24, 0.40), "Curtain_B", 32)
    apartment((0.80, 0.72, 0.58), "Apartment_A", 41)
    apartment((0.74, 0.50, 0.42), "Apartment_B", 42)
    storefront((0.55, 0.54, 0.52), (0.22, 0.22, 0.24), "Storefront_Stone", 51)
    storefront((0.58, 0.30, 0.22), (0.20, 0.18, 0.17), "Storefront_Brick", 52, brick_wall=True, awning=(0.70, 0.14, 0.12))
    roof("Roof", 61)
    asphalt("Asphalt", 71)
    sidewalk("Sidewalk", 81)
    print("Zone1 textures ->", OUT, len(os.listdir(OUT)), "files")
