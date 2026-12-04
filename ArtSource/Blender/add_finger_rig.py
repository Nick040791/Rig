"""Finger rig v5: digits from islands, parametric knuckle + measured tip, island-gated weights."""
import bpy, os, math
import numpy as np
from mathutils import Vector

SRC = "/home/mrnicholas/Downloads/imports/Nicholas_fbx/Nicholas_rigged.fbx"
OUTDIR = "/home/mrnicholas/.hermes/cache/scratch/out"
SEG = (0.45, 0.75)
MCP_A = 0.086

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SRC)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
mesh = next(o for o in bpy.data.objects if o.type == 'MESH')
MW, AW, AWinv = mesh.matrix_world, arm.matrix_world, arm.matrix_world.inverted()
me = mesh.data
n = len(me.vertices)
parent = list(range(n))
def find(x):
    while parent[x] != x:
        parent[x] = parent[parent[x]]; x = parent[x]
    return x
for e in me.edges:
    a, b = find(e.vertices[0]), find(e.vertices[1])
    if a != b: parent[a] = b
islands = {}
for i in range(n):
    islands.setdefault(find(i), []).append(i)
VW = [MW @ v.co for v in me.vertices]

digits_all = {}
for side in ("Left", "Right"):
    b = arm.data.bones[f"{side}Hand"]
    wrist = AW @ b.head_local
    H = ((AW @ b.tail_local) - wrist).normalized()
    P = np.array([list(p - wrist) for p in VW])
    A = P @ np.array(H)
    keep = (A > 0.05) & (A < 0.19) & (np.linalg.norm(P - np.outer(A, np.array(H)), axis=1) < 0.075)
    Q = P[keep]
    w, V = np.linalg.eigh(Q.T @ Q / len(Q))
    N = Vector(tuple(V[:, 0]))
    if N.z > 0: N = -N
    S = N.cross(H).normalized()
    if (side == "Left" and S.y > 0) or (side == "Right" and S.y < 0):
        S, N = -S, -N
    hN, hS = np.array(H), np.array(S)

    cands = []
    for root, vs in islands.items():
        if len(vs) < 12 or len(vs) > 260:      # fingers are small islands; skip palm-sized chunks
            continue
        pts = np.array([list(VW[i] - wrist) for i in vs])
        a_mean = float(np.mean(pts @ hN))
        perp = float(np.mean(np.linalg.norm(pts - np.outer(pts @ hN, hN), axis=1)))
        if a_mean < 0.055 or perp > 0.075:
            continue
        C = pts - pts.mean(axis=0)
        ev, _ = np.linalg.eigh(C.T @ C / len(pts))
        elong = math.sqrt(max(ev[2], 1e-9) / max(ev[0], 1e-9))
        amax = float(np.max(pts @ hN))
        if elong < 1.8 or amax < 0.10:
            continue
        cands.append(dict(root=root, ctr=pts.mean(axis=0), amax=amax,
                          s=float(pts.mean(axis=0) @ hS), a=a_mean))
    thumby = [c for c in cands if c["amax"] < 0.125]
    others = [c for c in cands if c["amax"] >= 0.125]
    groups, names = [], []
    if thumby:
        ref = max(thumby, key=lambda c: abs(c["s"]))["s"]
        thumby = [c for c in thumby if c["s"] * ref > 0]
        if thumby:
            groups.append(thumby); names.append("Thumb")
    X = np.array([c["s"] for c in others])
    cent = np.sort(np.percentile(X, [94, 65, 35, 6]))     # descending -> index first
    for _ in range(80):
        lab = np.abs(X[:, None] - cent[None, :]).argmin(axis=1)
        for k in range(4):
            if np.any(lab == k):
                cent[k] = X[lab == k].mean()
        order = np.argsort(-cent)
        cent = cent[order]
        remap = {old: new for new, old in enumerate(order)}
        lab = np.array([remap[l] for l in lab])
    fing = [[others[i] for i in range(len(others)) if lab[i] == k] for k in range(4)]
    fing = [g for g in fing if g]
    s_thumb = np.mean([c["s"] for c in groups[0]]) if groups else None
    if s_thumb is None:
        s_thumb = min(c["s"] for c in others)
    fing.sort(key=lambda g: abs(np.mean([c["s"] for c in g]) - s_thumb))
    for nm, g in zip(["Index", "Middle", "Ring", "Pinky"], fing):
        groups.append(g); names.append(nm)
    print(f"\n{side}: digits " + ", ".join(f"{nm}({len(g)} isl, s={np.mean([c['s'] for c in g]):+.3f})" for nm, g in zip(names, groups)))

    digits = []
    for nm, g in zip(names, groups):
        vs = [i for c in g for i in islands[c["root"]]]
        pts = np.array([list(VW[i] - wrist) for i in vs])
        s_mean = float(np.mean(pts @ hS))
        n_mean = float(np.mean([(VW[i] - wrist).dot(N) for i in vs]))
        a_lo = float(np.min(pts @ hN))
        if nm == "Thumb":
            knuckle = wrist + H * min(max(a_lo + 0.01, 0.03), 0.065) + S * s_mean + N * n_mean
        else:
            knuckle = wrist + H * MCP_A + S * s_mean + N * n_mean
        # tip = farthest vertex of the digit from the knuckle
        tip = max((VW[i] for i in vs), key=lambda p: (p - wrist).dot(H))
        digits.append(dict(name=nm, knuckle=knuckle, tip=tip, s=s_mean))
        print(f"   {nm:6s} knuckle_local=({(knuckle-wrist).dot(H):+.3f},{(knuckle-wrist).dot(S):+.3f}) "
              f"tip_local=({(tip-wrist).dot(H):+.3f},{(tip-wrist).dot(S):+.3f}) len={(tip-knuckle).length:.3f}")
    digits_all[side] = (digits, N)

# ---------- bones ----------
bpy.ops.object.mode_set(mode='EDIT')
eb = arm.data.edit_bones
for bb in list(eb):
    if any(bb.name.startswith(f"{s}Hand{x}") for s in ("Left", "Right")
           for x in ("Index", "Middle", "Ring", "Pinky", "Thumb")):
        eb.remove(bb)
for side, (digits, palmN) in digits_all.items():
    rollref = palmN.normalized()          # bone local Z = palm normal, so local X is the bend axis
    for d in digits:
        prev = eb[f"{side}Hand"]
        k, t = d["knuckle"], d["tip"]
        for i in range(3):
            f0 = 0.0 if i == 0 else SEG[i - 1]
            f1 = SEG[i] if i < 2 else 1.0
            bb = eb.new(f"{side}Hand{d['name']}{i+1}")
            bb.head = AWinv @ (k + (t - k) * f0)
            bb.tail = AWinv @ (k + (t - k) * f1)
            bb.parent = prev
            bb.use_connect = False
            bb.align_roll(rollref)
            prev = bb
bpy.ops.object.mode_set(mode='OBJECT')

# ---------- weights ----------
for side, (digits, _palmN) in digits_all.items():
    gi = mesh.vertex_groups[f"{side}Hand"].index
    for d in digits:
        for i in range(3):
            nm = f"{side}Hand{d['name']}{i+1}"
            if nm not in mesh.vertex_groups:
                mesh.vertex_groups.new(name=nm)
    segs = {}
    for d in digits:
        k, t = d["knuckle"], d["tip"]
        segs[d["name"]] = [(k + (t - k) * (0 if i == 0 else SEG[i - 1]), k + (t - k) * (SEG[i] if i < 2 else 1.0))
                           for i in range(3)]

    def sd(p, a, b):
        ab = b - a
        t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.dot(ab), 1e-12)))
        return (p - (a + ab * t)).length, t

    touched = {}
    wrist = AW @ arm.data.bones[f"{side}Hand"].head_local
    for root, vs in islands.items():
        ctr = sum((VW[i] for i in vs), Vector()) / len(vs)
        if (ctr - wrist).length > 0.30:
            continue
        best = None
        for nm, ss in segs.items():
            dmin = min(sd(ctr, a, b)[0] for a, b in ss)
            if best is None or dmin < best[0]:
                best = (dmin, nm)
        if best is None or best[0] > 0.017:
            continue
        nm = best[1]
        ss = segs[nm]
        for i in vs:
            p = VW[i]
            res = [sd(p, a, b) for a, b in ss]
            d = np.array([r[0] for r in res])
            t0 = res[0][1]
            wv = np.maximum(0.0, 1.0 - (d / 0.028) ** 2) ** 2
            if wv.sum() < 1e-9:
                wv = np.zeros(3); wv[int(np.argmin(d))] = 1.0
            wv /= wv.sum()
            fade = min(1.0, max(0.0, (t0 - 0.03) / 0.22))
            if fade < 0.999:
                mesh.vertex_groups[f"{side}Hand"].add([i], float(1.0 - fade), 'REPLACE')
            for j in range(3):
                wgt = float(wv[j] * fade)
                if wgt > 1e-4:
                    mesh.vertex_groups[f"{side}Hand{nm}{j+1}"].add([i], wgt, 'REPLACE')
                    touched[f"{nm}{j+1}"] = touched.get(f"{nm}{j+1}", 0) + 1
    print(f"{side} per-bone verts:", dict(sorted(touched.items())))

os.makedirs(OUTDIR, exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUTDIR, "rig10.blend"))
bpy.ops.export_scene.fbx(filepath=os.path.join(OUTDIR, "Nicholas_rigged_fingers.fbx"),
                         use_selection=False, add_leaf_bones=False, bake_anim=False)
print("bones:", len(arm.data.bones), "exported")
