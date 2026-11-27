"""T28: procedural Water Collector plant (agave / tank bromeliad) + 2 baked variants Plant_Collector_01..02 (agave, century plant).

In Blender (via MCP execute_blender_code):
    S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
    exec(open(S + 'pipeline_common.py').read())
    exec(open(S + 'plants_collector.py').read())
    build_all()            # 2 variants, validation-ready, saves plants.blend; then export_collections([...Plant_Collector_NN...])

Deviation from the task text: built with bmesh from per-seed parameters instead of a Geometry Nodes group (faster to iterate; the
variants are still fully procedural and deterministic per seed). Each variant (2026-11-25, user request: leaves all the way from the
bottom, like an agave): a short heart, a low double-walled basin, four tiers of thick pointed succulent leaves growing from the ground
(outer tiers long and arching out, inner tiers upright round the rim) and cyan dew dots on the rim. The basin sits at 0.4-1.4 m, so
the water shows at the player's eye height.
growth_t (point colour): R = z / height (base -> leaf tips), G = part id for the shader palette (.67 heart and the two outer leaf tiers,
.92 basin and the two inner tiers (collector teal), .8 dew dots), B = sway weight (the outer leaves' tips move a little), A = 1 (no flowers).
Each leaf carries its root in two UV maps (`UVMap` = Blender x, z; `UVPivotY` = Blender y, 1 + the growth_t at which it unrolls: outer
tiers first, the teal inner tiers last), so the shader unrolls the rosette from a closed bud (both 0 on the heart, basin and dew dots). Reservoir is a separate mesh (a cone frustum from WaterMin up to WaterMax, pivot at its base: 0.45 R
wide at the bottom, 0.9 R at the top) that Unity scales with the fill level: taller, and wider as well (`WaterCollector.ApplyFill`), because the
basin is narrow at the bottom. At every fill the water stays inside the basin's outer wall and its edge is hidden in the wall. INTERACT_NN is a trigger box around the bowl. Pivot at Anchor (the soil).
"""
import math
import random
import bpy
import bmesh
import mathutils

_S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
_ns = {'__name__': 'plants_bridge_helpers'}
exec(open(_S + 'plants_bridge.py').read(), _ns)
make_material = _ns['make_material']
_empty = _ns['_empty']
MAT = _ns['MAT']

# Height, BowlRadius, PetalCount, Curl, Leaves, StemRadius, Style. Two collectors, both teal agaves (art bible), that differ in build
# (2026-11-27, user request: 2 instead of 6 near-copies): 'agave' the low basin in four tiers of thick pointed leaves, green outside and
# teal inside; 'century' an all-teal century plant: a dense ball of long narrow sword leaves round the basin and a tall flowering mast
# beside it with glowing flower clusters on short side branches.
VARIANTS = [
    (2.0, 0.80, 6, 0.50, 5, 0.13, 'agave'),
    (2.3, 0.72, 7, 0.50, 6, 0.13, 'century'),
]
SEG = 24
UNROLL_AT = (0.03, 0.10, 0.18, 0.26)   # growth_t at which each leaf tier (outer to inner) starts to unroll (M_CollectorGrow: _UnfurlWindow 0.4)
RES_BOTTOM, RES_TOP = 0.45, 0.9     # Reservoir radius at WaterMin / WaterMax, as a fraction of the bowl radius (inside the outer wall: 0.63 R / 0.97 R)


def variant_params(n):
    h, br, pc, curl, leaves, sr, style = VARIANTS[(n - 1) % len(VARIANTS)]
    return dict(Seed=n * 13 + 5, Height=h, BowlRadius=br, PetalCount=pc, Curl=curl, Leaves=leaves, StemRadius=sr, Style=style)


class _Mesh:
    def __init__(self):
        self.v, self.f, self.part, self.sw = [], [], [], []
        self.piv, self.lroot = [], []   # per vertex: the leaf's root and 1 + the growth_t at which it unrolls (0, 0 off the leaves)
        self.leaf_faces = []   # faces of the closed agave leaves: bake_variant winds them outward and smooths them

    def add(self, co, part, sw=0.0, piv=(0.0, 0.0, 0.0), lroot=0.0):
        self.v.append(tuple(co)); self.part.append(part); self.sw.append(sw); self.piv.append(tuple(piv)); self.lroot.append(lroot)
        return len(self.v) - 1

    def ring(self, centre, r, z, part, seg=SEG, ox=0.0, oy=0.0, rib=0.0):
        # rib: T67 vertical ridges (8 round the ring), fraction of the radius
        return [self.add((centre[0] + ox + math.cos(a * math.tau / seg) * r * (1 + rib * math.cos(a * 8 * math.tau / seg)),
                          centre[1] + oy + math.sin(a * math.tau / seg) * r * (1 + rib * math.cos(a * 8 * math.tau / seg)), z), part) for a in range(seg)]

    def bridge(self, a, b, seg=SEG, flip=False):
        for i in range(seg):
            j = (i + 1) % seg
            q = (a[i], a[j], b[j], b[i])
            self.f.append(q[::-1] if flip else q)

    def cap(self, ring, flip=False):
        self.f.append(tuple(ring[::-1] if flip else ring))


def _build(p):
    rnd = random.Random(p['Seed'])
    H, R, PC, CURL, NL, SR = p['Height'], p['BowlRadius'], p['PetalCount'], p['Curl'], p['Leaves'], p['StemRadius']
    m = _Mesh()
    bowl_h = 0.62 * R + 0.4
    zb = 0.32 + 0.05 * H                          # bowl base height: a short heart, so the basin sits low among the leaves
    lean = (rnd.uniform(-0.2, 0.2), rnd.uniform(-0.2, 0.2))
    # ---- stem: curved tube from the soil to the bowl base
    rings = []
    for i in range(13):
        t = i / 12
        r = SR * (1.5 - 0.6 * t) * (1.0 + 0.16 * math.sin(t * 30.0 + p['Seed']) ** 2 + 0.5 * max(0.0, 1.0 - t * 8.0) ** 2)   # T67: nodes + flared root
        rings.append(m.ring((0, 0), r, zb * t, 0.67, ox=lean[0] * t * t, oy=lean[1] * t * t, rib=0.05))
    for a, b in zip(rings, rings[1:]):
        m.bridge(a, b)
    m.cap(rings[0], flip=True)
    cx, cy = lean[0], lean[1]
    # ---- bowl: outer wall up to the rim, a rolled lip, then the inner wall down to the floor
    outer = [(0.14, 0.00), (0.34, 0.04), (0.56, 0.11), (0.76, 0.20), (0.92, 0.33), (1.00, 0.46), (1.00, 0.62), (0.97, 0.80), (0.95, 0.93), (1.0, 1.0)]   # T67: a plain round basin; the rosette leaves hide most of it
    inner = [(0.90, 1.0), (0.86, 0.86), (0.82, 0.62), (0.70, 0.38), (0.48, 0.20), (0.24, 0.14), (0.0, 0.12)]
    prof = [(R * rr, zb + bowl_h * hh) for rr, hh in outer] + [(R * rr, zb + bowl_h * hh) for rr, hh in inner]
    bowl_rings = []
    for k, (r, z) in enumerate(prof):
        bowl_rings.append(m.ring((cx, cy), max(r, 0.001), z, 0.92, rib=0.03 if 2 <= k < len(outer) else 0.0))
    for a, b in zip(bowl_rings, bowl_rings[1:]):
        m.bridge(a, b)
    rim_z = zb + bowl_h
    # ---- the rosette: an agave / tank bromeliad. Four tiers of thick, fleshy, pointed leaves grow from the ground round the low basin,
    # the outer ones long and arching out toward the ground, the inner ones shorter and upright round the rim, so the plant is leaves
    # from the soil up and the water sits in its heart. Outer tiers are leaf green (.67), the two inner tiers the collector teal (.92).
    # Each leaf is a closed lens (channelled top, keeled underside) wound outward, smooth-shaded.
    leaf_faces = m.leaf_faces

    def agave_leaf(ang, r0, z0, length, width, tilt0, tilt1, thick, part, sway, unroll):
        rows = 10
        c, sn = math.cos(ang), math.sin(ang)
        piv, lr = (cx + c * r0, cy + sn * r0, z0), 1.0 + unroll
        side_v = (-sn, c)
        rad, z = r0, z0
        rows_v = []
        for i in range(rows + 1):
            t = i / rows
            th = math.radians(tilt0 + (tilt1 - tilt0) * t ** 1.4)          # leans further out toward the tip (the weight of the leaf)
            if i > 0:
                rad += length / rows * math.sin(th); z += length / rows * math.cos(th)
            w = width * min(1.0, 0.75 + 1.4 * t) * (1.0 - t) ** 0.6 + 0.03 * (1.0 - t) + 0.025   # broad and fleshy, widest near a fifth, blunt rounded point (no thin spikes)
            nr, nz = -math.cos(th), math.sin(th)                              # the leaf's upper side (faces the heart and the sky)
            keel, chan = thick * w, 0.18 * w
            def at(o_r, o_z, off):
                return (cx + c * (rad + o_r) + side_v[0] * off, cy + sn * (rad + o_r) + side_v[1] * off, z + o_z)
            sw = sway * t
            # cross-section: the two margins, the channelled top a little below them, the keel well below (a V-shaped succulent leaf)
            ring = [m.add(at(0, 0, w), part, sw, piv, lr), m.add(at(-nr * chan * 0.4, -nz * chan * 0.4, 0), part, sw, piv, lr),
                    m.add(at(0, 0, -w), part, sw, piv, lr), m.add(at(-nr * keel, -nz * keel, 0), part, sw, piv, lr)]
            rows_v.append((ring, mathutils.Vector(at(-nr * keel * 0.5, -nz * keel * 0.5, 0))))   # with the cross-section's middle
        V = lambda i: mathutils.Vector(m.v[i])
        for i in range(rows):
            (a, ca), (b, cb) = rows_v[i], rows_v[i + 1]
            mid = (ca + cb) / 2
            for k in range(4):
                q = (a[k], a[(k + 1) % 4], b[(k + 1) % 4], b[k])
                n = (V(q[1]) - V(q[0])).cross(V(q[3]) - V(q[0]))
                cen = (V(q[0]) + V(q[1]) + V(q[2]) + V(q[3])) / 4
                if n.dot(cen - mid) < 0:   # wind it outward: the grow shader culls back faces
                    q = q[::-1]
                leaf_faces.append(len(m.f)); m.f.append(q)
    tiers = (   # count, start radius, start height, length, width, tilt at the base / at the tip (degrees from vertical), part, sway
        (NL + 4, 0.25 * R, 0.05, 0.62 * H + 0.25, 0.40 * H / 2.2, 56.0, 82.0, 0.67, 0.35),
        (PC + 1, 0.35 * R, 0.16, 0.6 * H + 0.2, 0.38 * H / 2.2, 40.0, 64.0, 0.67, 0.25),
        (PC + 2, 0.75 * R, zb + 0.15 * bowl_h, 0.5 * H + 0.15, 0.36 * H / 2.2, 26.0, 50.0, 0.92, 0.12),   # these two tiers overlap round the basin and hide its wall,
        (PC, 0.95 * R, zb + 0.45 * bowl_h, 0.42 * H, 0.30 * H / 2.2, 18.0, 38.0, 0.92, 0.0),              # like the tank of a bromeliad, and open like a vase so the water shows from above
    )   # every leaf starts outside the water volume (Reservoir: 0.45 R at WaterMin, 0.9 R at WaterMax) and leans outward from there
    century = p.get('Style') == 'century'
    if century:   # long, narrow, straight sword leaves, all teal, radiating into a ball round the basin
        tiers = (
            (NL + 9, 0.25 * R, 0.05, 0.62 * H, 0.17 * H / 2.2, 62.0, 74.0, 0.92, 0.25),
            (PC + 5, 0.4 * R, 0.18, 0.62 * H, 0.16 * H / 2.2, 38.0, 50.0, 0.92, 0.15),
            (PC + 3, 0.8 * R, zb + 0.2 * bowl_h, 0.5 * H, 0.15 * H / 2.2, 20.0, 30.0, 0.92, 0.05),
            (PC, 0.97 * R, zb + 0.5 * bowl_h, 0.38 * H, 0.13 * H / 2.2, 10.0, 18.0, 0.92, 0.0),
        )
    unroll_rnd = random.Random(p['Seed'] + 101)   # its own stream, so the leaf shapes stay as they were
    for ti, (n_, r0, z0, L, W_, a0, a1, part, sway) in enumerate(tiers):
        for k in range(n_):
            ang = (k + 0.5 * (ti % 2)) / n_ * math.tau + rnd.uniform(-0.1, 0.1)
            unroll = UNROLL_AT[ti] + unroll_rnd.uniform(0.0, 0.05)   # outer tiers unroll first, the teal heart last
            agave_leaf(ang, r0, z0, L * rnd.uniform(0.9, 1.08), W_ * rnd.uniform(0.9, 1.1), a0 + rnd.uniform(-5, 5), a1 + rnd.uniform(-5, 6), 0.42, part, sway, unroll)
    if century:
        # the flowering mast: rises from the rim's edge, leaning a little out, 2.6 m above the basin; short side branches near the top end in
        # clusters of glowing buds (dew-dot colour)
        ma = rnd.uniform(0, math.tau)
        mc, ms = math.cos(ma), math.sin(ma)
        base = (cx + mc * R * 0.92, cy + ms * R * 0.92, zb + 0.3 * bowl_h)
        mast = lambda t: (base[0] + mc * 0.35 * t * t, base[1] + ms * 0.35 * t * t, base[2] + 2.9 * t)
        rs = []
        for i in range(10):
            t = i / 9
            x, y, z = mast(t)
            rs.append(m.ring((x, y), 0.075 - 0.045 * t, z, 0.67, seg=6))
        for a_, b_ in zip(rs, rs[1:]):
            m.bridge(a_, b_, seg=6)
        m.cap(rs[-1])
        for j in range(5):
            t = 0.6 + 0.08 * j
            x, y, z = mast(t)
            ba = ma + j * 2.4
            bx, by, bz = x + math.cos(ba) * 0.35, y + math.sin(ba) * 0.35, z + 0.18
            r0, r1 = m.ring((x, y), 0.025, z, 0.67, seg=4), m.ring((bx, by), 0.015, bz, 0.67, seg=4)
            m.bridge(r0, r1, seg=4)
            for q in range(4):
                d = 0.07
                px, py, pz = bx + rnd.uniform(-0.08, 0.08), by + rnd.uniform(-0.08, 0.08), bz + rnd.uniform(0.0, 0.12)
                v = [m.add((px + d, py, pz), 0.8), m.add((px - d, py, pz), 0.8), m.add((px, py + d, pz), 0.8),
                     m.add((px, py - d, pz), 0.8), m.add((px, py, pz + d), 0.8), m.add((px, py, pz - d), 0.8)]
                for a, b, c_ in ((0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5)):
                    m.f.append((v[a], v[b], v[c_]))
    top = max(v[2] for v in m.v)
    # ---- dew dots on the rim: little octahedra, cyan accent
    for k in range(8):
        ang = k / 8 * math.tau + 0.2
        d = 0.045
        px, py, pz = cx + math.cos(ang) * R * 0.99, cy + math.sin(ang) * R * 0.99, rim_z + 0.03
        v = [m.add((px + d, py, pz), 0.8), m.add((px - d, py, pz), 0.8), m.add((px, py + d, pz), 0.8),
             m.add((px, py - d, pz), 0.8), m.add((px, py, pz + d), 0.8), m.add((px, py, pz - d), 0.8)]
        for a, b, c_ in ((0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5)):
            m.f.append((v[a], v[b], v[c_]))
    info = dict(rim_z=rim_z, top=top, zb=zb, bowl_h=bowl_h, cx=cx, cy=cy, R=R)
    return m, info


def _clear(name):
    coll = bpy.data.collections.get(name)
    if coll:
        for o in list(coll.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.collections.remove(coll)


def _box(name, centre, size, main, coll):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co.x *= size[0]; v.co.y *= size[1]; v.co.z *= size[2]
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me); bm.free()
    o = bpy.data.objects.new(name, me)
    coll.objects.link(o)
    o.parent = main
    o.matrix_parent_inverse = main.matrix_world.inverted()
    o.matrix_world = main.matrix_world @ mathutils.Matrix.Translation(centre)
    o.display_type = 'WIRE'; o.hide_render = True
    return o


def bake_variant(n, offset_x=0.0):
    name = 'Plant_Collector_%02d' % n
    nn = '%02d' % n
    _clear(name)
    p = variant_params(n)
    m, info = _build(p)
    top = max(z for _, _, z in m.v)
    me = bpy.data.meshes.new(name)
    me.from_pydata(m.v, [], m.f)
    me.update()
    ca = me.color_attributes.new('growth_t', 'FLOAT_COLOR', 'POINT')
    for i, (co, part, sw) in enumerate(zip(m.v, m.part, m.sw)):
        ca.data[i].color = (max(0.0, min(1.0, co[2] / top)), part, sw, 1.0)
    # leaf roots as two UV maps (FBX carries UVs, not custom attributes): Unity object space = Blender (x, z, y), UVPivotY.y = 1 + unroll growth_t
    uv_a, uv_b = me.uv_layers.new(name='UVMap'), me.uv_layers.new(name='UVPivotY')
    for li, loop in enumerate(me.loops):
        piv = m.piv[loop.vertex_index]
        uv_a.data[li].uv = (piv[0], piv[2])
        uv_b.data[li].uv = (piv[1], m.lroot[loop.vertex_index])
    me.materials.append(make_material())
    nstem = 13 * SEG
    leafset = set(m.leaf_faces)
    for fi, poly in enumerate(me.polygons):   # smooth the heart, the basin and the closed agave leaves
        vs = poly.vertices
        poly.use_smooth = fi in leafset or all(v < nstem for v in vs) or (all(m.part[v] == 0.92 for v in vs) and fi < min(leafset, default=len(me.polygons)))
    coll = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(coll)
    main = bpy.data.objects.new(name, me)
    coll.objects.link(main)
    main.location = (offset_x, 0, 0)
    bm = bmesh.new(); bm.from_mesh(me)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(me); bm.free()
    mk = lambda nm, loc: _empty(nm, loc, main, coll)
    cx, cy, R = info['cx'], info['cy'], info['R']
    zmin = info['zb'] + info['bowl_h'] * 0.14
    zmax = info['zb'] + info['bowl_h'] * 0.80
    mk('Anchor_%s@C' % nn, mathutils.Vector((0, 0, 0)))
    mk('Tip_%s@C' % nn, mathutils.Vector((cx, cy, info['rim_z'])))
    mk('WaterMin_%s@C' % nn, mathutils.Vector((cx, cy, zmin)))
    mk('WaterMax_%s@C' % nn, mathutils.Vector((cx, cy, zmax)))
    # Reservoir: cone frustum, pivot at its base (WaterMin); Unity scales its height 0..1 and its width with it. The old one was 0.78 R wide
    # at the bottom, wider than the basin there (0.63 R), so a blue ring stuck out under the bowl.
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=24, radius1=R * RES_BOTTOM, radius2=R * RES_TOP, depth=(zmax - zmin))
    for v in bm.verts:
        v.co.z += (zmax - zmin) / 2
    res_me = bpy.data.meshes.new('Reservoir_' + nn)
    bm.to_mesh(res_me); bm.free()
    rca = res_me.color_attributes.new('growth_t', 'FLOAT_COLOR', 'POINT')
    for i in range(len(res_me.vertices)):
        rca.data[i].color = (0.5, 0.8, 0.5, 1.0)
    res = bpy.data.objects.new('Reservoir_' + nn, res_me)
    coll.objects.link(res)
    res.parent = main
    res.location = (cx, cy, zmin)
    # trigger box around the bowl and petals + a small body collider
    _box('INTERACT_' + nn, (cx, cy, info['zb'] + info['bowl_h'] * 0.6), (R * 3.2, R * 3.2, info['bowl_h'] * 1.8), main, coll)
    _box('COL_%s_0@C' % nn, (cx, cy, info['rim_z'] * 0.5), (R * 1.7, R * 1.7, info['rim_z']), main, coll)   # the low basin: the player stands on it instead of in the water
    main['kind'] = 'Collector'
    main['params'] = str({k: round(v, 3) if isinstance(v, float) else v for k, v in p.items()})
    return main


def build_all(count=2, save=True):
    for n in range(count + 1, 7):
        _clear('Plant_Collector_%02d' % n)   # 2026-11-27: six variants became two
    mains = [bake_variant(i + 1, offset_x=i * 6.0 - 14.0) for i in range(count)]
    reports = {}
    for mn in mains:
        reports[mn.name] = dict(tris=sum(len(p.vertices) - 2 for p in mn.data.polygons), height=round(max(v.co.z for v in mn.data.vertices), 2),
                                params=mn['params'])
    if save:
        bpy.ops.wm.save_as_mainfile(filepath='/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/plants.blend')
    return reports
