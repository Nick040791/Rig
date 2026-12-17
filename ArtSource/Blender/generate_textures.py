"""Generate seamless, VRAM-friendly procedural PBR texture sets for TestArena (512x512 PNG).

Run: python3 generate_textures.py
Writes beside this script in Textures/:
  {Concrete,Asphalt,Wood,Metal,Masonry,Canvas,Drywall}_{Diffuse,Roughness,Normal,MetSmoothAO}.png
And copies the Unity-ready 3-map sets (Diffuse, Normal, MetSmoothAO) to
Assets/Levels/TestArena/Textures/ (21 textures total, ~6 MB compressed VRAM).

Packing convention for Unity URP Lit (`MetSmoothAO`, RGBA Non-Color):
  R = Metallic
  G = Ambient Occlusion (bound to _OcclusionMap)
  B = 0
  A = Smoothness (1 - Roughness, read by _MetallicGlossMap)
"""
import os
import shutil

import numpy as np
from PIL import Image

S = 512
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "Textures")
UNITY_TEX_OUT = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "Levels", "TestArena", "Textures"))
os.makedirs(OUT, exist_ok=True)
os.makedirs(UNITY_TEX_OUT, exist_ok=True)


def seamless_layer(gx, gy, seed):
    """Periodic value noise tiled seamlessly across [0, S) x [0, S)."""
    rng = np.random.default_rng(seed)
    grid = rng.random((gy, gx)).astype(np.float32)
    y = np.linspace(0, gy, S, endpoint=False, dtype=np.float32)
    x = np.linspace(0, gx, S, endpoint=False, dtype=np.float32)
    y0 = np.floor(y).astype(int) % gy
    x0 = np.floor(x).astype(int) % gx
    y1 = (y0 + 1) % gy
    x1 = (x0 + 1) % gx
    fy = (y - np.floor(y))
    fx = (x - np.floor(x))
    # Smoothstep for clean C1 gradients
    fy = (fy * fy * (3.0 - 2.0 * fy))[:, None]
    fx = (fx * fx * (3.0 - 2.0 * fx))[None, :]

    c00 = grid[y0[:, None], x0[None, :]]
    c10 = grid[y0[:, None], x1[None, :]]
    c01 = grid[y1[:, None], x0[None, :]]
    c11 = grid[y1[:, None], x1[None, :]]
    top = c00 * (1.0 - fx) + c10 * fx
    bot = c01 * (1.0 - fx) + c11 * fx
    return top * (1.0 - fy) + bot * fy


def fbm(base_gx, base_gy, octaves, seed):
    tot = np.zeros((S, S), np.float32)
    amp, norm = 1.0, 0.0
    for o in range(octaves):
        tot += amp * seamless_layer(min(S, base_gx * (2 ** o)), min(S, base_gy * (2 ** o)), seed + o * 131)
        norm += amp
        amp *= 0.5
    return tot / norm


def speckle(seed):
    return np.random.default_rng(seed).random((S, S)).astype(np.float32)


def gray_rgb(gray, tint=(1.0, 1.0, 1.0)):
    return np.stack([gray * tint[0], gray * tint[1], gray * tint[2]], axis=-1)


def save_gray(arr, name):
    Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), mode="L").save(os.path.join(OUT, name))


def save_rgb(arr, name):
    Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), mode="RGB").save(os.path.join(OUT, name))


def save_rgba(arr, name):
    Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), mode="RGBA").save(os.path.join(OUT, name))


def save_normal(height, strength, name):
    """OpenGL (+Y) periodic tangent-space normal map from height field."""
    gx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * 0.5
    gy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * 0.5
    nx = -gx * strength
    ny = gy * strength
    nz = np.ones_like(height)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    rgb = np.stack([nx / ln * 0.5 + 0.5, ny / ln * 0.5 + 0.5, nz / ln * 0.5 + 0.5], axis=-1)
    save_rgb(rgb, name)


def save_set(prefix, diff_rgb, rough, height, normal_strength, metallic=None, ao=None):
    if metallic is None:
        metallic = np.zeros((S, S), np.float32)
    elif np.isscalar(metallic):
        metallic = np.full((S, S), float(metallic), np.float32)
    if ao is None:
        ao = np.clip(0.82 + height * 0.18, 0.45, 1.0)
    smoothness = np.clip(1.0 - rough, 0.02, 0.98)
    packed = np.stack([
        np.clip(metallic, 0.0, 1.0),
        np.clip(ao, 0.0, 1.0),
        np.zeros((S, S), np.float32),
        smoothness,
    ], axis=-1)

    save_rgb(diff_rgb, f"{prefix}_Diffuse.png")
    save_gray(rough, f"{prefix}_Roughness.png")
    save_normal(height, normal_strength, f"{prefix}_Normal.png")
    save_rgba(packed, f"{prefix}_MetSmoothAO.png")


yy, xx = np.mgrid[0:S, 0:S]

# ---- 1. Concrete (poured architectural slabs + formwork joints + aggregate) ----
c_base = fbm(4, 4, 5, 11)
c_fine = fbm(32, 32, 3, 12)
c_sp = speckle(13)
# Subtle horizontal formwork seam & tie-hole accents
seam_y = ((yy % 256) < 3).astype(np.float32)
seam_x = ((xx % 256) < 2).astype(np.float32)
form_seam = np.maximum(seam_y * 0.85, seam_x * 0.55)
c_height = c_base * 0.65 + c_fine * 0.25 + c_sp * 0.10 - form_seam * 0.22
c_diff = 0.84 + (fbm(4, 4, 4, 14) - 0.5) * 0.22 + (fbm(16, 16, 3, 15) - 0.5) * 0.12 + (c_sp - 0.5) * 0.09
c_diff *= (0.90 + 0.18 * fbm(3, 3, 3, 16))
c_diff *= (1.0 - form_seam * 0.22)
c_rough = np.clip(0.78 + (fbm(8, 8, 3, 17) - 0.5) * 0.24 + form_seam * 0.12, 0.55, 0.96)
c_ao = np.clip(0.88 + c_base * 0.12 - form_seam * 0.35, 0.45, 1.0)
save_set("Concrete", gray_rgb(c_diff, (1.0, 0.99, 0.97)), c_rough, c_height, 2.2, metallic=0.0, ao=c_ao)

# ---- 2. Asphalt (dark coarse aggregate apron) ----
a_sp = speckle(22)
a_stones = (np.random.default_rng(24).random((S, S)) > 0.982).astype(np.float32)
a_macro = fbm(6, 6, 4, 23)
a_diff = 0.42 + (a_macro - 0.5) * 0.16 + (a_sp - 0.5) * 0.20 + a_stones * 0.24
a_rough = np.clip(0.88 + (a_sp - 0.5) * 0.12 - a_stones * 0.10, 0.70, 0.98)
a_height = a_sp * 0.55 + fbm(16, 16, 3, 25) * 0.35 + a_stones * 0.18
save_set("Asphalt", gray_rgb(a_diff, (0.98, 0.99, 1.02)), a_rough, a_height, 1.8, metallic=0.0)

# ---- 3. Wood (4 horizontal slatted crate planks with grain + nail dimples) ----
w_grain = fbm(4, 64, 4, 32)
w_fine = fbm(16, 32, 3, 33)
bands = (yy // (S // 4)) % 4
w_tone = np.array([0.84, 0.96, 0.89, 1.00], np.float32)[bands]
w_gap = ((yy % (S // 4)) < 4).astype(np.float32)
# Subtle vertical board end seam staggered per plank
end_x = ((xx + bands * 192) % 256) < 2
w_seam = np.maximum(w_gap, end_x.astype(np.float32) * 0.65)
w_diff = w_tone * (0.68 + w_grain * 0.38 + (w_fine - 0.5) * 0.12)
w_diff *= (1.0 - w_seam * 0.48)
w_rough = np.clip(0.72 + (w_fine - 0.5) * 0.22 + w_seam * 0.20, 0.52, 0.96)
w_height = w_grain * 0.55 + w_fine * 0.25 - w_seam * 0.35
w_ao = np.clip(0.92 + w_grain * 0.08 - w_seam * 0.48, 0.38, 1.0)
save_set("Wood", gray_rgb(w_diff, (1.0, 0.93, 0.81)), w_rough, w_height, 2.2, metallic=0.0, ao=w_ao)

# ---- 4. Metal (brushed steel + worn rust patches + metallic mask) ----
m_streak = fbm(4, 128, 3, 42)
m_blotch = fbm(4, 4, 4, 43)
m_rust_mask = np.clip((m_blotch - 0.60) * 3.2, 0.0, 1.0)
m_scratches = np.clip((fbm(32, 8, 2, 45) - 0.68) * 3.0, 0.0, 1.0)
m_base = 0.76 + (m_streak - 0.5) * 0.18 + m_scratches * 0.14
m_rust_col = np.array([0.82, 0.46, 0.26], np.float32)
m_diff = gray_rgb(m_base, (0.98, 0.99, 1.02)) * (1.0 - m_rust_mask[..., None]) + m_rust_col * m_rust_mask[..., None]
m_rough = np.clip(0.36 + m_streak * 0.16 + m_rust_mask * 0.48 - m_scratches * 0.12, 0.20, 0.94)
m_metal = np.clip(0.82 * (1.0 - m_rust_mask * 0.82) + m_scratches * 0.15, 0.08, 0.95)
m_height = m_streak * 0.45 + m_blotch * 0.35 - m_rust_mask * 0.15 + m_scratches * 0.15
m_ao = np.clip(0.90 - m_rust_mask * 0.18, 0.65, 1.0)
save_set("Metal", m_diff, m_rough, m_height, 1.4, metallic=m_metal, ao=m_ao)

# ---- 5. Masonry (staggered CMU cinderblocks with mortar courses) ----
course_h = 64  # 8 courses per tile
block_w = 128  # 4 blocks per tile
course_idx = yy // course_h
stagger_x = (xx + (course_idx % 2) * (block_w // 2)) % block_w
in_y = yy % course_h
mortar = ((in_y < 5) | (stagger_x < 5)).astype(np.float32)
# Per-block slight luminance variation
block_id = course_idx * 7 + ((xx + (course_idx % 2) * (block_w // 2)) // block_w)
block_var = 0.92 + 0.14 * (((block_id * 37) % 11) / 10.0)
cm_noise = fbm(16, 16, 4, 61)
cm_sp = speckle(62)
cm_block = block_var * (0.76 + (cm_noise - 0.5) * 0.20 + (cm_sp - 0.5) * 0.14)
cm_diff = cm_block * (1.0 - mortar) + 0.56 * mortar
cm_rough = np.clip(0.84 + (cm_sp - 0.5) * 0.14 + mortar * 0.08, 0.68, 0.97)
cm_height = (cm_noise * 0.45 + cm_sp * 0.20) * (1.0 - mortar) - mortar * 0.45
cm_ao = np.clip(0.94 - mortar * 0.42, 0.42, 1.0)
save_set("Masonry", gray_rgb(cm_diff, (0.99, 0.99, 0.98)), cm_rough, cm_height, 2.8, metallic=0.0, ao=cm_ao)

# ---- 6. Canvas (woven burlap/sandbag fabric + dirt weathering) ----
wv = (np.sin(xx * (2.0 * np.pi / 6.0)) * np.sin(yy * (2.0 * np.pi / 6.0))) * 0.5 + 0.5
cv_macro = fbm(6, 6, 4, 52)
cv_fine = fbm(24, 24, 3, 54)
cv_diff = 0.78 + (cv_macro - 0.5) * 0.22 + (wv - 0.5) * 0.10 + (cv_fine - 0.5) * 0.08
cv_rough = np.clip(0.92 + (cv_fine - 0.5) * 0.10, 0.80, 0.99)
cv_height = wv * 0.45 + cv_fine * 0.35 + cv_macro * 0.20
cv_ao = np.clip(0.86 + wv * 0.14, 0.68, 1.0)
save_set("Canvas", gray_rgb(cv_diff, (1.0, 0.98, 0.93)), cv_rough, cv_height, 2.4, metallic=0.0, ao=cv_ao)

# ---- 7. Drywall (taped gypsum cover panels + subtle paint stipple & scuffs) ----
dw_stipple = fbm(32, 32, 3, 71)
dw_scuff = fbm(5, 5, 4, 72)
dw_seam = ((xx % 256) < 3).astype(np.float32)
dw_tape = ((xx % 256) < 16).astype(np.float32) * (1.0 - dw_seam)
dw_diff = 0.86 + (dw_scuff - 0.5) * 0.14 + (dw_stipple - 0.5) * 0.06 - dw_seam * 0.18 - dw_tape * 0.03
dw_rough = np.clip(0.82 + (dw_stipple - 0.5) * 0.16 + dw_scuff * 0.08, 0.65, 0.96)
dw_height = dw_stipple * 0.35 + dw_tape * 0.06 - dw_seam * 0.28
dw_ao = np.clip(0.96 - dw_seam * 0.30, 0.55, 1.0)
save_set("Drywall", gray_rgb(dw_diff, (0.99, 0.98, 0.95)), dw_rough, dw_height, 1.5, metallic=0.0, ao=dw_ao)

# Copy Unity-ready 3-map sets (Diffuse, Normal, MetSmoothAO) to Assets/Levels/TestArena/Textures/
# Remove any stale files in UNITY_TEX_OUT first (leaving .meta files intact for matching names)
expected_unity = set()
for prefix in ("Concrete", "Asphalt", "Wood", "Metal", "Masonry", "Canvas", "Drywall"):
    for suffix in ("Diffuse", "Normal", "MetSmoothAO"):
        fname = f"{prefix}_{suffix}.png"
        expected_unity.add(fname)
        shutil.copy2(os.path.join(OUT, fname), os.path.join(UNITY_TEX_OUT, fname))

for f in os.listdir(UNITY_TEX_OUT):
    if f.endswith(".png") and f not in expected_unity:
        os.remove(os.path.join(UNITY_TEX_OUT, f))

print(f"Generated {len(os.listdir(OUT))} source maps in {OUT}")
print(f"Synced {len(expected_unity)} Unity PBR maps to {UNITY_TEX_OUT}:")
total_kb = 0
for f in sorted(expected_unity):
    kb = os.path.getsize(os.path.join(UNITY_TEX_OUT, f)) // 1024
    total_kb += kb
    print(f"  {f:28s} {kb:4d} KB")
print(f"Total PNG disk size (Unity textures): {total_kb} KB")
