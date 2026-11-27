"""T08: mushroom-patch platform plant: Geometry Nodes layout (GN_Plant_Platform), bake-time patch mesh, variant baking, jump check.

In Blender (via MCP execute_blender_code):
    S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
    exec(open(S + 'pipeline_common.py').read())
    exec(open(S + 'plants_platform.py').read())
    build_all()            # node group (demo source only), 3 baked variants Plant_Platform_01..03 (`STYLES`), jump check, saves plants.blend

The plant grows along Blender +Z (= Unity +Y) as a fungus patch. The node group lays out N walkable caps (apex at the pad height) that spiral
outward and upward: pad k at height (k+1)/N * Rise, angle start + k*Twist (+ wobble), radius Reach * (0.25 + 0.75 k/(N-1)). The bake reads
their centre / top / radius (`pad_info`, also used for the COL_ boxes and the jump check) and rebuilds the visible mesh (`build_patch`,
2026-11-27, after real fungus clusters): every cap has its own slender stem rising from one mycelium mat at the planting spot (swollen
foot, a smooth Bezier routed round the other caps and stems by `plan_stem`, flared apex, a hanging ring under most caps); caps take one of
four shapes per variant (`CAPS`: convex, umbo, wavy, cushion) with an inrolled margin, radial gill ridges underneath and scattered warts on
top; five or six young mushrooms (buttons, bells, small open caps) stand round the foot (no collider). The sprout is two puffballs.
growth_t: R = 0.085 + 0.915 * z / Rise (the sprout owns R <= 0.075), G = part id: caps 0.897 (middle, the shader deepens the cap colour
below .92) to 0.945 (margin and gills, paler toward cream); stems, warts, mat and roots 1 (`_StemFibre` on M_BridgeGrow: cream with
fibres). B = sway weight 0 (nothing sways; caps only squash), A = 1 (no flowers).
The baked object keeps the pads as JSON (`pads`) for the jump check; FBX does not export it.
Reuses the node helpers and preview material of plants_bridge.py.
"""
import json
import math
import random
import bpy
import bmesh
import mathutils

_S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
_ns = {'__name__': 'plants_bridge_helpers'}
exec(open(_S + 'plants_bridge.py').read(), _ns)
_B = _ns['_B']
make_material = _ns['make_material']
_empty = _ns['_empty']
shade_by_angle = _ns['shade_by_angle']
MAT = _ns['MAT']

GROUP = 'GN_Plant_Platform'
SEGMENTS = 40
PAD_DEPTH = 0.18
DOME = 0.2                             # user request: some caps are convex instead of dished: apex at the pad height, rim DOME lower
DISH = 0.22                            # T48: how far the middle of a cap sits below its rim (task: 0.15-0.3 m)
MAX_RISE_STEP, MAX_HOP = 1.2, 3.2      # jump-delta limits (task file)


def _interface(tree):
    it = tree.interface
    it.new_socket('Geometry', in_out='OUTPUT', socket_type='NodeSocketGeometry')
    it.new_socket('Geometry', in_out='INPUT', socket_type='NodeSocketGeometry')
    spec = [
        ('Seed', 'NodeSocketInt', 1, 0, 9999),
        ('Pads', 'NodeSocketInt', 3, 2, 7),
        ('RiseTotal', 'NodeSocketFloat', 3.0, 2.0, 4.0),
        ('Reach', 'NodeSocketFloat', 4.0, 3.0, 6.0),
        ('PadSize', 'NodeSocketFloat', 1.8, 1.5, 2.6),
        ('Wobble', 'NodeSocketFloat', 0.3, 0.0, 0.6),
        ('StemThickness', 'NodeSocketFloat', 0.2, 0.1, 0.4),
        ('Twist', 'NodeSocketFloat', 0.3, 0.0, 0.5),        # radians between neighbouring pads (kept small so hops stay jumpable)
    ]
    for name, st, d, lo, hi in spec:
        s = it.new_socket(name, in_out='INPUT', socket_type=st)
        s.default_value = d
        s.min_value = lo
        s.max_value = hi


def build_group():
    old = bpy.data.node_groups.get(GROUP)
    if old:
        bpy.data.node_groups.remove(old)
    tree = bpy.data.node_groups.new(GROUP, 'GeometryNodeTree')
    _interface(tree)
    b = _B(tree)
    gi = b.node('NodeGroupInput')
    go = b.node('NodeGroupOutput')
    I = gi.outputs
    seed, pads, rise, reach, psize, wob, stemt, twist = (I[n] for n in (
        'Seed', 'Pads', 'RiseTotal', 'Reach', 'PadSize', 'Wobble', 'StemThickness', 'Twist'))

    def store(geo, name, value, domain):
        return b.make('GeometryNodeStoreNamedAttribute', {'Geometry': geo, 'Name': name, 'Value': value},
                      data_type='FLOAT', domain=domain)

    def xform(geo, trans):
        return b.make('GeometryNodeTransform', {'Geometry': geo, 'Translation': trans})

    def rnd(lo, hi, sd):
        return b.en(b.make('FunctionNodeRandomValue', {'Min': lo, 'Max': hi, 'Seed': b.m('ADD', seed, sd)}, data_type='FLOAT'))

    # ---- per-pad fields (evaluated on the pad points, index = pad number)
    idx = b.make('GeometryNodeInputIndex').outputs[0]
    z = b.m('MULTIPLY', b.m('DIVIDE', b.m('ADD', idx, 1.0), pads), rise)
    frac = b.m('DIVIDE', idx, b.m('SUBTRACT', pads, 1.0))
    start = b.m('MULTIPLY', seed, 2.399)
    theta = b.m('SUBTRACT', b.m('ADD', b.m('ADD', start, b.m('MULTIPLY', idx, twist)), b.m('MULTIPLY', b.m('MULTIPLY', rnd(-1.0, 1.0, 5), 0.12), wob)), b.m('MULTIPLY', b.m('LESS_THAN', idx, 0.5), 0.4))   # user request: the first cap sits a bit to the right (clockwise seen from above)
    r = b.m('ADD', b.m('MULTIPLY', reach, b.m('ADD', 0.25, b.m('MULTIPLY', frac, 0.75))),
            b.m('MULTIPLY', b.m('MULTIPLY', rnd(-1.0, 1.0, 7), 0.3), wob))
    size = b.m('MULTIPLY', psize, rnd(1.0, 1.25, 9))
    padpos = b.xyz(b.m('MULTIPLY', r, b.m('COSINE', theta)), b.m('MULTIPLY', r, b.m('SINE', theta)), z)

    line = b.make('GeometryNodeMeshLine', {'Count': pads})
    pts = b.make('GeometryNodeMeshToPoints', {'Mesh': line}, mode='VERTICES')
    pad_pts = b.make('GeometryNodeSetPosition', {'Geometry': pts, 'Position': padpos})
    # mushroom stalk: starts on the main stem 0.9 m below the cap (never under the ground) and slopes up to the cap's underside
    zs = b.m('MAXIMUM', b.m('SUBTRACT', z, 0.9), 0.05)
    dz = b.m('SUBTRACT', b.m('SUBTRACT', z, 0.42), zs)
    slen = b.m('SQRT', b.m('ADD', b.m('MULTIPLY', r, r), b.m('MULTIPLY', dz, dz)))
    pitch = b.m('ARCTAN2', dz, r)
    axis_pts = b.make('GeometryNodeSetPosition', {'Geometry': pts, 'Position': b.xyz(0, 0, zs)})

    parts = []
    # ---- caps: a shallow dish (rim at the point's height, middle DISH lower) over an inverted cone, like a bracket mushroom
    cyl = b.make('GeometryNodeMeshCylinder', {'Vertices': 32, 'Radius': 0.5, 'Depth': PAD_DEPTH, 'Fill Segments': 6}, fill_type='TRIANGLE_FAN')
    flat = xform(cyl, b.xyz(0, 0, -PAD_DEPTH / 2))
    pxyz = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')})
    r2 = b.m('ADD', b.m('MULTIPLY', pxyz.outputs['X'], pxyz.outputs['X']), b.m('MULTIPLY', pxyz.outputs['Y'], pxyz.outputs['Y']))
    bend = b.m('SUBTRACT', b.m('MULTIPLY', r2, 4.0 * DISH), DISH)        # -DISH in the middle, 0 at the rim (r = 0.5)
    disc = b.make('GeometryNodeSetPosition', {'Geometry': flat, 'Offset': b.xyz(0, 0, bend)})
    under = xform(b.make('GeometryNodeMeshCone', {'Vertices': 32, 'Radius Top': 0.5, 'Radius Bottom': 0.08, 'Depth': 0.36, 'Side Segments': 3}),
                  b.xyz(0, 0, -PAD_DEPTH - 0.16 - DISH))
    cap_join = b.make('GeometryNodeJoinGeometry')
    # T67: rolled rim lip (torus) (gills come from the shader)
    lip = b.make('GeometryNodeCurveToMesh', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 32, 'Radius': 0.5}),
                                             'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 6, 'Radius': 0.045})})
    tree.links.new(xform(lip, b.xyz(0, 0, -0.04)).outputs[0], cap_join.inputs[0])
    tree.links.new(disc.outputs[0], cap_join.inputs[0])
    tree.links.new(under.outputs[0], cap_join.inputs[0])
    # convex variant: domed top, rim lower, a bit smaller (see `dome_sel`)
    flat2 = xform(b.make('GeometryNodeMeshCylinder', {'Vertices': 32, 'Radius': 0.5, 'Depth': PAD_DEPTH, 'Fill Segments': 6}, fill_type='TRIANGLE_FAN'), b.xyz(0, 0, -PAD_DEPTH / 2))
    bend2 = b.m('MULTIPLY', r2, -4.0 * DOME)
    disc2 = b.make('GeometryNodeSetPosition', {'Geometry': flat2, 'Offset': b.xyz(0, 0, bend2)})
    under2 = xform(b.make('GeometryNodeMeshCone', {'Vertices': 32, 'Radius Top': 0.5, 'Radius Bottom': 0.08, 'Depth': 0.36, 'Side Segments': 3}), b.xyz(0, 0, -0.54))
    cap_dome = b.make('GeometryNodeJoinGeometry')
    lip2 = xform(b.make('GeometryNodeCurveToMesh', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 32, 'Radius': 0.5}),
                                                    'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 6, 'Radius': 0.045})}), b.xyz(0, 0, -0.04 - DOME))
    for g_ in (lip2, disc2, under2):
        tree.links.new(g_.outputs[0], cap_dome.inputs[0])
    dome_sel = b.m('GREATER_THAN', b.m('ADD', idx, 1.0), 0.5)   # user request: every cap is the convex one (edge pointing down)
    pad_pts = store(store(pad_pts, 'padi', idx, 'POINT'), 'dome', dome_sel, 'POINT')   # per-pad attributes live on the points: instance-domain fields restart their index after a Selection
    dsize = b.m('MULTIPLY', size, 0.86)
    pi = b.make('GeometryNodeInstanceOnPoints', {'Points': pad_pts, 'Selection': b.m('SUBTRACT', 1.0, dome_sel), 'Instance': cap_join, 'Scale': b.xyz(size, size, 1.0)})
    pi = store(pi, 'part', 0.92, 'INSTANCE')
    parts.append(pi.outputs[0])
    pd_ = b.make('GeometryNodeInstanceOnPoints', {'Points': pad_pts, 'Selection': dome_sel, 'Instance': cap_dome, 'Scale': b.xyz(dsize, dsize, 1.0)})
    pd_ = store(pd_, 'part', 0.92, 'INSTANCE')
    parts.append(pd_.outputs[0])

    # ---- user request: a mushroom patch. Every cap has its own stalk rising straight from the ground under it (no central stem), so the
    # caps end up at different heights. Stalk = tapered cone with a swollen foot and a collar ring.
    px_ = b.m('MULTIPLY', r, b.m('COSINE', theta))
    py_ = b.m('MULTIPLY', r, b.m('SINE', theta))
    slen2 = b.m('MAXIMUM', b.m('SUBTRACT', z, 0.45), 0.3)                                  # stalk top sits inside the cap's underside
    cone = xform(b.make('GeometryNodeMeshCone', {'Vertices': 16, 'Radius Top': 0.45, 'Radius Bottom': 0.8, 'Depth': 1.0, 'Side Segments': 6}), b.xyz(0, 0, 0.0))   # the GN cone's base sits at z = 0
    # small decorative mushrooms at the foot of the patch, so there are always three (variants with two walkable caps get one extra); no collider, padi = -1
    bth = b.m('ADD', theta, 2.4)
    br = b.m('ADD', r, 1.7)
    baby_sel = b.m('LESS_THAN', idx, b.m('SUBTRACT', 3.0, pads))
    baby_pts = b.make('GeometryNodeSetPosition', {'Geometry': pts, 'Position': b.xyz(b.m('MULTIPLY', br, b.m('COSINE', bth)), b.m('MULTIPLY', br, b.m('SINE', bth)), 0.85)})
    baby_foot = b.make('GeometryNodeSetPosition', {'Geometry': pts, 'Position': b.xyz(b.m('MULTIPLY', br, b.m('COSINE', bth)), b.m('MULTIPLY', br, b.m('SINE', bth)), 0)})
    bcap = b.make('GeometryNodeInstanceOnPoints', {'Points': baby_pts, 'Selection': baby_sel, 'Instance': cap_join, 'Scale': b.xyz(0.7, 0.7, 0.8)})
    bcap = store(store(bcap, 'part', 0.92, 'INSTANCE'), 'padi', -1.0, 'INSTANCE')
    parts.append(bcap.outputs[0])
    bst = b.make('GeometryNodeInstanceOnPoints', {'Points': baby_foot, 'Selection': baby_sel, 'Instance': cone, 'Scale': b.xyz(0.3, 0.3, 0.62)})
    parts.append(store(bst, 'part', 1.0, 'INSTANCE').outputs[0])

    # ---- white spots on top of each cap: two small rings (5 + 3), built once in unit-cap space and scaled with the cap (dished and domed variants)
    spot = xform(b.make('GeometryNodeMeshCylinder', {'Vertices': 8, 'Radius': 0.07, 'Depth': 0.04}), b.xyz(0, 0, 0.02))
    for domed in (False, True):
        spot_join = b.make('GeometryNodeJoinGeometry')
        for res_, rad_ in ((5, 0.3), (3, 0.13)):
            rp = b.make('GeometryNodeCurveToPoints', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': res_, 'Radius': rad_}),
                                                      'Count': res_}, mode='COUNT')
            lift = -4.0 * DOME * rad_ * rad_ if domed else 4.0 * DISH * rad_ * rad_ - DISH      # follow the surface
            rp_low = b.make('GeometryNodeSetPosition', {'Geometry': rp.outputs['Points'], 'Offset': b.xyz(0, 0, lift)})
            ri = b.make('GeometryNodeInstanceOnPoints', {'Points': rp_low, 'Instance': spot})
            tree.links.new(ri.outputs[0], spot_join.inputs[0])
        spots = b.make('GeometryNodeRealizeInstances', {'Geometry': spot_join})
        sel_ = dome_sel if domed else b.m('SUBTRACT', 1.0, dome_sel)
        sz_ = dsize if domed else size
        si = b.make('GeometryNodeInstanceOnPoints', {'Points': pad_pts, 'Selection': sel_, 'Instance': spots, 'Scale': b.xyz(sz_, sz_, 1.0)})
        parts.append(store(si, 'part', 1.0, 'INSTANCE').outputs[0])

    join = b.make('GeometryNodeJoinGeometry')
    for p in parts:
        tree.links.new(p, join.inputs[0])
    real = b.make('GeometryNodeRealizeInstances', {'Geometry': join})
    pz = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Z']
    tt = b.m('ADD', 0.085, b.m('MULTIPLY', b.m('DIVIDE', pz, rise, clamp=True), 0.915))   # T67: the sprout (two small puffballs, baked in bake_variant) owns growth_t R <= 0.075
    part = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'part'}).outputs['Attribute']
    col = b.make('FunctionNodeCombineColor', {'Red': tt, 'Green': part, 'Blue': 0.0, 'Alpha': 1.0}, mode='RGB')   # B = sway weight: nothing sways
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': real, 'Name': 'growth_t', 'Value': col},
                data_type='FLOAT_COLOR', domain='POINT')
    mat = b.make('GeometryNodeSetMaterial', {'Geometry': st, 'Material': make_material()})
    tree.links.new(mat.outputs[0], go.inputs[0])
    return tree


# ---------------------------------------------------------------- variants
VARIANTS = [
    # Pads, RiseTotal, Reach, PadSize, Wobble, Stem  (few, big steps: 2-3 pads)
    (2, 2.4, 3.4, 2.1, 0.25, 0.18),
    (2, 2.4, 3.8, 2.0, 0.30, 0.22),
    (3, 3.6, 5.0, 1.9, 0.35, 0.26),
    (3, 3.6, 5.8, 1.8, 0.30, 0.20),
    (2, 2.4, 4.0, 2.3, 0.40, 0.30),
    (3, 3.3, 3.8, 2.0, 0.20, 0.16),
]


def variant_params(n):
    pads, rise, reach, size, wob, stem = VARIANTS[(n - 1) % len(VARIANTS)]
    return dict(Seed=n * 11 + 7, Pads=pads, RiseTotal=rise, Reach=reach, PadSize=size, Wobble=wob, StemThickness=stem,
                Twist=min(0.5, 1.4 / reach))


def _modifier_obj(name, params):
    me = bpy.data.meshes.new(name + '_src')
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    for k, v in params.items():
        bpy.data.node_groups[GROUP].interface.items_tree[k].default_value = v
    md = ob.modifiers.new(GROUP, 'NODES')
    md.node_group = bpy.data.node_groups[GROUP]
    return ob


def _clear(name):
    coll = bpy.data.collections.get(name)
    if coll:
        for o in list(coll.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.collections.remove(coll)


def pad_info(me):
    """Per pad (ordered base -> tip): dict(centre=(x,y), top=z, radius=r) measured from the baked mesh."""
    ca = me.color_attributes['growth_t']
    padi = me.attributes['padi'].data
    domea = me.attributes['dome'].data if 'dome' in me.attributes else None
    groups, domes = {}, {}
    for i, v in enumerate(me.vertices):
        if 0.88 < ca.data[i].color[1] < 0.96 and padi[i].value > -0.5:   # walkable caps only (decorative baby caps have padi -1)
            groups.setdefault(int(round(padi[i].value)), []).append(v.co)
            if domea is not None:
                domes[int(round(padi[i].value))] = domea[i].value > 0.5
    out = []
    for k in sorted(groups):
        cs = groups[k]
        cx = sum(c.x for c in cs) / len(cs)
        cy = sum(c.y for c in cs) / len(cs)
        out.append(dict(dome=domes.get(k, False), centre=(cx, cy), top=max(c.z for c in cs),
                        radius=max(math.hypot(c.x - cx, c.y - cy) for c in cs)))
    return out


def jump_check(pads):
    """Returns (ok, report). Pad 0 is measured from the ground (z = 0, stem axis), pad k from pad k-1."""
    errs, worst_rise, worst_hop = [], 0.0, 0.0
    prev_c, prev_z = (0.0, 0.0), 0.0
    for k, p in enumerate(pads):
        rise = p['top'] - prev_z
        hop = math.hypot(p['centre'][0] - prev_c[0], p['centre'][1] - prev_c[1]) if k else 0.0
        worst_rise, worst_hop = max(worst_rise, rise), max(worst_hop, hop)
        if rise > MAX_RISE_STEP + 1e-6 or rise < 0.2:
            errs.append('pad %d rise %.2f' % (k, rise))
        if hop > MAX_HOP + 1e-6:
            errs.append('pad %d hop %.2f' % (k, hop))
        if 2 * p['radius'] < 1.5:
            errs.append('pad %d diameter %.2f < 1.5' % (k, 2 * p['radius']))
        prev_c, prev_z = p['centre'], p['top']
    last = pads[-1]
    reach = math.hypot(*last['centre'])
    if not 2.0 <= last['top'] <= 4.05:
        errs.append('total rise %.2f outside 2-4 m' % last['top'])
    if not 3.0 <= reach <= 6.2:
        errs.append('reach %.2f outside 3-6 m' % reach)
    return not errs, dict(pads=len(pads), total_rise=round(last['top'], 2), reach=round(reach, 2),
                          worst_rise=round(worst_rise, 2), worst_hop=round(worst_hop, 2), errors=errs)


# ---------------------------------------------------------------- the patch (bake time)
# The node group only lays out the walkable caps (centre, top, radius); the visible patch is rebuilt here, after real fungus clusters:
# separate slender stems that rise from one mycelium mat (swollen foot, gentle lean, flared apex, a hanging ring under the cap), caps of
# different shapes (convex, umbonate, wavy-plane, cushion) with an inrolled margin, radial gills underneath and scattered warts on top,
# and a crowd of young mushrooms round the foot (buttons, bells, small open caps).
# Cap part ids run 0.897 at the centre to 0.945 at the margin (the shader deepens the cap colour below .92 and pales it above), underside .92.
V3 = mathutils.Vector
# Three patches that differ in build (2026-11-27, user request: 3 clearly different mushrooms instead of 6 near-copies). All three end on the
# same last cap as the old Plant_Platform_03 (5.03 m out, 3.6 m up: LevelLayout reads the tip of the variant it plans with), so any of them
# fits any platform gap; the steps before it differ.
# 'toadstool' three slender toadstools from one mat (convex / umbo / wavy caps, hanging rings, warts): the old Plant_Platform_03
# 'funnel'    four funnel caps (chanterelles) on thick stems fused at the foot, lower steps (0.9 m), no rings or warts
# 'chain'     one stem from the ground; each next stem branches out of the one before, just under its cap (the toadstools' jumps),
#             flat cushion caps, no rings or warts: a single branching fungus hanging out over the gap from one foot
STYLES = {1: 'toadstool', 2: 'funnel', 3: 'chain'}
CAPS = {1: ('convex', 'umbo', 'wavy'), 2: ('funnel',), 3: ('cushion',)}
TIP_REACH, TIP_TOP = 5.031, 3.6           # the last cap of every variant (Plant_Platform_03 as the levels were planned with)
PADS = {
    1: [dict(dome=True, centre=(0.2929, 1.3055), top=1.2, radius=1.0649), dict(dome=True, centre=(-1.2283, 2.8019), top=2.4, radius=1.0023),
        dict(dome=True, centre=(-3.2184, 3.8669), top=3.6, radius=1.0446)],
    2: [dict(dome=False, centre=(1.2, 0.0), top=0.9, radius=0.9), dict(dome=False, centre=(2.4, 1.75), top=1.8, radius=0.85),
        dict(dome=False, centre=(4.3, 2.4), top=2.7, radius=0.9), dict(dome=False, centre=(TIP_REACH * math.cos(0.088), TIP_REACH * math.sin(0.088)), top=TIP_TOP, radius=0.92)],
    3: None,                                # the toadstool layout (PADS[1])
}
INROLLED = ('convex', 'umbo', 'cushion', 'bell', 'button')
def _smooth(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def cap_profile(shape, u, R):
    """Top surface height (m, <= 0 except the umbo knob) below the cap's top at u = r / R. Walkable caps keep the middle within 0.2 m of
    the collider top (cap top - 0.14)."""
    s = R / 1.1
    if shape == 'convex':
        return -0.30 * s * u ** 2.2
    if shape == 'umbo':                                               # flat cap with a low knob in the middle
        return -0.10 * s + 0.10 * s * max(0.0, 1 - u / 0.32) ** 2 - 0.20 * s * u ** 3
    if shape == 'wavy':                                               # plane, the margin lifts (and waves: see cap())
        return -0.14 * s + 0.03 * s * u * u + 0.08 * s * _smooth(0.65, 1.0, u)
    if shape == 'cushion':                                            # flat top, rounded steep shoulder
        return -0.04 * s - 0.05 * s * u * u - 0.30 * s * _smooth(0.55, 1.0, u) ** 1.4
    if shape == 'funnel':                                             # chanterelle: a dip in the middle, the margin flaring up, then rolling down
        return -0.17 * s * (1 - u) ** 1.6 - 0.06 * s * _smooth(0.86, 1.0, u)
    if shape == 'bell':
        return -0.85 * R * u ** 2.4
    if shape == 'button':
        return -1.05 * R * u ** 2.0
    raise ValueError(shape)


class _Patch:
    def __init__(self, bm, rise):
        self.bm, self.rise = bm, rise
        self.col = bm.verts.layers.float_color.new('growth_t')

    def vert(self, co, part, r=None):
        v = self.bm.verts.new(co)
        v[self.col] = (0.085 + 0.915 * max(0.0, min(1.0, co[2] / self.rise)) if r is None else r, part, 0.0, 1.0)
        return v

    def face(self, vs, want):
        f = self.bm.faces.new(vs)
        f.normal_update()
        if f.normal.dot(want) < 0:
            f.normal_flip()
        f.smooth = True
        return f


def _rot_to(t):
    """Rotation taking local +Z onto direction t."""
    return V3((0, 0, 1)).rotation_difference(t.normalized()).to_matrix()


def tube(P, pts, radii, around, part, ellip=1.0, spin=0.0):
    n = len(pts)
    tans = [(pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]).normalized() for i in range(n)]
    ref = V3((1, 0, 0)) if abs(tans[0].x) < 0.9 else V3((0, 1, 0))
    side = tans[0].cross(ref).normalized()
    rings = []
    for i in range(n):
        side = (side - tans[i] * side.dot(tans[i])).normalized()        # parallel transport: no twist
        up = tans[i].cross(side)
        rings.append([P.vert(pts[i] + (side * math.cos(a * math.tau / around + spin) * ellip + up * math.sin(a * math.tau / around + spin)) * radii[i], part)
                      for a in range(around)])
    for i in range(n - 1):
        mid = (pts[i] + pts[i + 1]) * 0.5
        for a in range(around):
            b_ = (a + 1) % around
            q = (rings[i][a], rings[i][b_], rings[i + 1][b_], rings[i + 1][a])
            P.face(q, sum((v.co for v in q), V3()) / 4 - mid)
    return rings


def cap(P, base, M, R, shape, NA, rng, us, shift=0.0, warts=0, top_us=None, under_n=5):
    """A cap whose top centre is `base`; local +Z (M) is the stem axis. Rings: centre, top_us, margin roll, gill underside down to u = us
    (left open: the stem's flared apex fills it)."""
    s = R / 1.1
    ph = [rng.uniform(0, math.tau) for _ in range(4)]
    k = rng.choice((5, 6, 7))
    wavy = shape == 'wavy'

    def rad(a):
        return R * (1 + 0.035 * math.sin(2 * a + ph[0]) + 0.025 * math.sin(3 * a + ph[1])
                    + (0.03 * math.sin(k * a + ph[2]) if wavy else 0.012 * math.sin(5 * a + ph[2])))

    def h(u, a):
        z = cap_profile(shape, u, R)
        if wavy:
            z += 0.07 * s * u ** 3 * math.sin(k * a + ph[2])
        return z

    def pt(u, a, z):
        return base + M @ V3((math.cos(a) * u * rad(a), math.sin(a) * u * rad(a), z))

    def cpart(u):
        return max(0.893, min(0.945, 0.897 + 0.043 * u ** 1.3 + shift))

    up, down = M @ V3((0, 0, 1)), M @ V3((0, 0, -1))
    angs = [i * math.tau / NA for i in range(NA)]
    top_us = top_us or [0.06, 0.15, 0.27, 0.4, 0.53, 0.66, 0.78, 0.89, 1.0]
    thick = lambda u: s * (0.05 + 0.24 * (1 - u) ** 1.1) if shape not in ('bell', 'button') else R * (0.08 + 0.1 * (1 - u))
    rings, kinds = [], []
    for u in top_us:
        rings.append([P.vert(pt(u, a, h(u, a)), cpart(u)) for a in angs])
        kinds.append('top')
    if wavy:
        roll = ((1.008, -0.025 * s), (0.985, -0.05 * s))
    else:
        roll = ((1.012, -0.04 * s), (0.965, -0.085 * s))
    for u, dz in roll:
        rings.append([P.vert(pt(u, a, h(1.0, a) + dz), 0.945) for a in angs])
        kinds.append('rim')
    u0 = roll[-1][0] - 0.035
    for j in range(under_n):
        u = u0 + (us - u0) * j / (under_n - 1)
        gill = 0.075 * s * math.sin(math.pi * j / (under_n - 1))
        rings.append([P.vert(pt(u, a, h(u, a) - thick(u) - (gill if i % 2 else 0.0)), 0.945) for i, a in enumerate(angs)])   # gills: pale cream
        kinds.append('under')
    centre = P.vert(pt(0, 0, h(0, 0)), cpart(0))
    for i in range(NA):
        P.face((centre, rings[0][i], rings[0][(i + 1) % NA]), up)
    for r in range(len(rings) - 1):
        kind = kinds[r + 1] if kinds[r] == kinds[r + 1] else 'rim'
        for i in range(NA):
            j = (i + 1) % NA
            am = (angs[i] + (angs[j] if j else math.tau)) * 0.5
            want = up if kind == 'top' else down if kind == 'under' else M @ V3((math.cos(am), math.sin(am), 0))
            P.face((rings[r][i], rings[r][j], rings[r + 1][j], rings[r + 1][i]), want)
    # warts: low irregular white patches, scattered (more toward the middle), following the surface
    placed = []
    for _ in range(warts * 12):
        if len(placed) >= warts:
            break
        u = 0.82 * rng.random() ** 0.75
        a = rng.uniform(0, math.tau)
        w = R * rng.uniform(0.045, 0.095) * (1.25 - 0.5 * u)
        q = (u * math.cos(a), u * math.sin(a))
        if any(math.hypot(q[0] - o[0], q[1] - o[1]) * R < (w + ow) * 1.3 for o, ow in placed):
            continue
        placed.append((q, w))
        c = pt(u, a, h(u, a))
        outer, inner = [], []
        for i in range(6):
            b_ = i * math.tau / 6 + rng.uniform(-0.25, 0.25)
            for ring, f_, lift in ((outer, 1.0, -0.012), (inner, 0.55, 0.22)):
                rr = w * f_ * rng.uniform(0.8, 1.15)
                lx, ly = q[0] * R + rr * math.cos(b_), q[1] * R + rr * math.sin(b_)
                uu = math.hypot(lx, ly) / R
                aa = math.atan2(ly, lx)
                ring.append(P.vert(pt(uu, aa, h(min(uu, 1.0), aa) + lift * w), 1.0))
        apex = P.vert(c + up * (0.3 * w), 1.0)
        below = c - up * 0.5
        for i in range(6):
            j = (i + 1) % 6
            P.face((outer[i], outer[j], inner[j], inner[i]), (outer[i].co + inner[j].co) * 0.5 - below)
            P.face((inner[i], inner[j], apex), (inner[i].co + apex.co) * 0.5 - below)
    return h, thick


def bezier(p0, p1, p2, p3, n):
    out = []
    for i in range(n + 1):
        t = i / n
        out.append(p0 * (1 - t) ** 3 + p1 * 3 * (1 - t) ** 2 * t + p2 * 3 * (1 - t) * t * t + p3 * t ** 3)
    return out


def _bend(pts):
    e = 0.0
    for a, b_, c in zip(pts, pts[1:], pts[2:]):
        d1, d2 = (b_ - a), (c - b_)
        if d1.length > 1e-6 and d2.length > 1e-6:
            e += d1.angle(d2) ** 2
    return e


def plan_stem(foot_opts, E, H, rs, caps, own, others, rng):
    """Pick the smoothest Bezier from a foot near the planting spot to E (vertical arrival) that misses every other cap and stem."""
    best = None
    for foot in foot_opts:
        d = V3((E.x - foot.x, E.y - foot.y, 0))
        L = d.length
        dirv = d.normalized() if L > 0.05 else V3((1, 0, 0))
        lat = V3((-dirv.y, dirv.x, 0))
        for a_ in (0.1, 0.25, 0.4, 0.55):
            for h1 in (0.2, 0.35, 0.55, 0.75):
                for l_ in (-0.35, 0.0, 0.35):
                    for h2 in (0.3, 0.55):
                        p1 = foot + dirv * (a_ * L) + lat * (l_ * max(L, 0.6)) + V3((0, 0, h1 * H))
                        p2 = V3((E.x, E.y, E.z - h2 * H))
                        pts = bezier(foot, p1, p2, E, 20)
                        hits, soft = 0, 0.0
                        for i, p in enumerate(pts):
                            if i and p.z < pts[i - 1].z - 1e-3:
                                hits += 1
                            for ci, c in enumerate(caps):
                                if ci == own and (E - p).length < 0.9:
                                    continue
                                dd = math.hypot(p.x - c['centre'][0], p.y - c['centre'][1])
                                if dd < c['R'] + rs + 0.06 and c['zlo'] - rs - 0.06 < p.z < c['top'] + 0.12:
                                    hits += 1
                                elif dd < c['R'] and c['top'] < p.z < c['top'] + 1.9:
                                    soft += 0.25                       # over a lower cap, in the jumper's head room
                            if p.z > 0.45 and i % 2 == 0:
                                for q, rq in others:
                                    if (p - q).length < rs + rq + 0.04:
                                        hits += 1
                        horiz = math.hypot(p1.x - foot.x, p1.y - foot.y)
                        steep = 3.0 * max(0.0, horiz / (p1.z - foot.z) - 0.7)     # stems leave the mat steeply, like real ones
                        cost = hits * 100 + _bend(pts) + soft + steep + 0.3 * abs(l_) + rng.random() * 0.05
                        if best is None or cost < best[0]:
                            best = (cost, foot, p1, p2, hits)
    return best


def build_patch(pads, rise, n):
    """The visible mesh of variant n: stems, caps, warts, mycelium mat, young mushrooms and the sprout. Returns a new Mesh."""
    rng = random.Random(n * 977 + 13)
    bm = bmesh.new()
    P = _Patch(bm, rise)
    style = STYLES[n]
    shapes = CAPS[n]
    caps = []
    for k, pd in enumerate(pads):
        R = pd['radius']
        caps.append(dict(centre=pd['centre'], top=pd['top'], R=R, shape=shapes[k % len(shapes)], zlo=pd['top'] - 0.48 * R / 1.1))
    stems = []                                          # (coarse sample points with radii) of stems already placed
    feet = []
    for k, c in enumerate(caps):
        R = c['R']
        rb = (0.09 + 0.09 * R) * (1.2 if style == 'funnel' else 1.15 if style == 'chain' and k == 0 else 0.9 if style == 'chain' else 1.0)   # chanterelles: thick, fleshy stems; chain: a stout trunk, thinner branches
        us = min(0.42, rb * 1.8 / R)
        zc = cap_profile(c['shape'], us, R) - R / 1.1 * (0.05 + 0.24 * (1 - us) ** 1.1)
        E = V3((c['centre'][0], c['centre'][1], c['top'] + zc + 0.06))
        opts = []
        base_ang = math.atan2(c['centre'][1], c['centre'][0])
        for fd in (0.1, 0.22, 0.34):
            for da in (0.0, 0.7, -0.7, 1.4, -1.4, math.pi):
                f = V3((fd * math.cos(base_ang + da), fd * math.sin(base_ang + da), -0.3))
                if all((f - g).length > (rb + gr) * (0.55 if style == 'funnel' else 1.0) + 0.02 for g, gr in feet):   # funnel: the feet overlap (fused)
                    opts.append(f)
        H_, others = E.z, [q for s_ in stems for q in s_]
        if style == 'chain' and k > 0:
            # branch out of the previous stem, well under its cap (0.6-1.6 m below it), so it clears the cap's rim
            par = stems[k - 1]
            opts = [q for q, _ in par if caps[k - 1]['top'] - 1.6 < q.z < caps[k - 1]['top'] - 0.6]
            H_ = max(0.6, E.z - sum(q.z for q in opts) / max(1, len(opts)))
            others = [q for s_ in stems[:k - 1] for q in s_]
        best = plan_stem(opts, E, H_, rb * 1.15, caps, k, others, rng)
        _, foot, p1, p2, hits = best
        c['hits'] = hits
        feet.append((foot, rb))
        pts = bezier(foot, p1, p2, E, 26)
        tot = len(pts) - 1
        acc = [0.0]
        for a_, b_ in zip(pts, pts[1:]):
            acc.append(acc[-1] + (b_ - a_).length)
        radii = []
        for i, p in enumerate(pts):
            t = i / tot
            r = rb * (1.25 - 0.45 * t)
            r *= 1 + 0.3 * math.exp(-(max(0.0, acc[i] - 0.3) / 0.25) ** 2)       # swollen foot, just out of the mat
            r += rb * 0.95 * _smooth(0.5, 0.0, acc[-1] - acc[i]) ** 2             # the last half metre flares into the gills
            r *= 1 + 0.035 * math.sin(acc[i] * 5.3 + k)
            radii.append(r)
        tube(P, pts, radii, 12, 1.0, ellip=rng.uniform(0.88, 1.0), spin=rng.uniform(0, 1))
        stems.append([(pts[i], radii[i]) for i in range(0, len(pts), 2)])
        # hanging ring (annulus) a little under the cap, on most stems: two-sided skirt with a wavy hem
        if style == 'toadstool' and (k != len(caps) - 1 or len(caps) == 2):   # (chain and funnel: no rings)
            zr = E.z - 0.32 - 0.1 * R
            i = min(range(len(pts)), key=lambda i: abs(pts[i].z - zr))
            ctr, rr = pts[i], radii[i]
            t_ = (pts[min(i + 1, tot)] - pts[max(i - 1, 0)]).normalized()
            Mr = _rot_to(t_)
            NA = 20
            ph = rng.uniform(0, math.tau)
            for thick_dz, outward in ((0.0, True), (-0.014, False)):
                rings = []
                for (rad, drop) in ((rr * 0.98, 0.0), (rr + 0.09, 0.03), (rr + 0.15, 0.1), (rr + 0.18, 0.2)):
                    rings.append([P.vert(ctr + Mr @ V3((math.cos(a * math.tau / NA) * rad, math.sin(a * math.tau / NA) * rad,
                                                        -drop - 0.12 * drop * math.sin(a * math.tau / NA * 5 + ph) + thick_dz)), 1.0)
                                  for a in range(NA)])
                for r in range(3):
                    for a in range(NA):
                        b_ = (a + 1) % NA
                        q = (rings[r][a], rings[r][b_], rings[r + 1][b_], rings[r + 1][a])
                        cq = sum((v.co for v in q), V3()) / 4
                        out = (cq - ctr - t_ * (cq - ctr).dot(t_)).normalized() + t_ * 0.6
                        P.face(q, out if outward else -out)
        M = _rot_to(V3((0, 0, 1)))
        cap(P, V3((c['centre'][0], c['centre'][1], c['top'])), M, R, c['shape'], 36, rng, us,
            shift=rng.uniform(-0.004, 0.004), warts=rng.randint(10, 14) if style == 'toadstool' else 0)
    # mycelium mat: a low, lumpy white mound over the stem feet, and a few root strands along the ground
    mound = bmesh.ops.create_uvsphere(bm, u_segments=16, v_segments=8, radius=0.55)
    ph = [rng.uniform(0, math.tau) for _ in range(3)]
    for v in mound['verts']:
        a = math.atan2(v.co.y, v.co.x)
        f = 1 + 0.12 * math.sin(3 * a + ph[0]) + 0.08 * math.sin(5 * a + ph[1])
        v.co = V3((v.co.x * 1.25 * f, v.co.y * 1.15 * f, v.co.z * 0.5 - 0.03))
        v[P.col] = (0.085, 1.0, 0.0, 1.0)
    for f in {f for v in mound['verts'] for f in v.link_faces}:
        f.smooth = True
    for i in range(4):
        a = i * math.tau / 4 + rng.uniform(-0.5, 0.5)
        L = rng.uniform(0.9, 1.4)
        side = rng.uniform(-0.3, 0.3)
        pts = [V3((math.cos(a) * (0.35 + L * t) - math.sin(a) * side * math.sin(t * 3), math.sin(a) * (0.35 + L * t) + math.cos(a) * side * math.sin(t * 3),
                   0.03 - 0.06 * t)) for t in (j / 7 for j in range(8))]
        tube(P, pts, [0.06 - 0.04 * j / 7 for j in range(8)], 6, 1.0)
    # young mushrooms round the foot: buttons, bells and small open caps, each leaning a little; never inside a stem or under a cap's rim
    kinds = [('button', 0.11, 0.16, 0.10, 0.18), ('button', 0.13, 0.18, 0.14, 0.24), ('bell', 0.16, 0.22, 0.32, 0.5),
             ('bell', 0.14, 0.2, 0.25, 0.4), ('convex', 0.24, 0.34, 0.45, 0.75), ('umbo', 0.2, 0.28, 0.4, 0.6), ('wavy', 0.26, 0.36, 0.5, 0.8)]
    rng.shuffle(kinds)
    count = 6 if len(caps) == 2 else 5 if style != 'funnel' else 4
    low = [q for s_ in stems for q in s_ if q[0].z < 1.2]
    spots = [V3((-0.45, -0.1, 0)), V3((0.35, 0.15, 0))]
    made = 0
    for kind, r0, r1, h0, h1 in kinds * 3:
        if made >= count:
            break
        for _try in range(40):
            ang = rng.uniform(0, math.tau)
            dist = rng.uniform(0.55, 1.6)
            base = V3((dist * math.cos(ang), dist * math.sin(ang), 0))
            R = rng.uniform(r0, r1)
            ht = rng.uniform(h0, h1)
            if any(math.hypot(base.x - q.x, base.y - q.y) < rq + R + 0.08 for q, rq in low):
                continue
            if any((base - sp).length < R + 0.3 for sp in spots):
                continue
            under = [c for c in caps if math.hypot(base.x - c['centre'][0], base.y - c['centre'][1]) < c['R'] + R]
            if any(c['zlo'] - 0.15 < ht + 0.1 for c in under):
                continue
            break
        else:
            continue
        spots.append(base)
        made += 1
        lean = V3((rng.uniform(-0.12, 0.12), rng.uniform(-0.12, 0.12), 1.0)).normalized()
        rb = 0.012 + 0.17 * R if kind != 'button' else 0.42 * R
        us = min(0.75, rb * 1.4 / R) if kind != 'button' else 0.62
        top = base + lean * ht
        M = _rot_to(lean)
        tip = top + M @ V3((0, 0, cap_profile(kind, us, R) - R * 0.05))
        pts = bezier(base - V3((0, 0, 0.06)), base + V3((0, 0, ht * 0.35)), tip - lean * ht * 0.3, tip, 6)
        radii = [rb * (1.25 - 0.35 * (i / 6)) * (1 + 0.5 * math.exp(-((i / 6) / 0.12) ** 2)) + (rb * 0.6 * _smooth(0.7, 1.0, i / 6) if kind != 'button' else 0.0) for i in range(7)]
        tube(P, pts, radii, 8, 1.0)
        cap(P, top, M, R, kind, 14, rng, us, shift=rng.uniform(-0.012, 0.01), warts=rng.choice((0, 3, 4)) if kind in ('button', 'bell') else 0,
            top_us=[0.2, 0.45, 0.7, 0.88, 1.0], under_n=3)
    # the sprout: two small puffball mushrooms at the planting spot (one white and round, one taller, oval and cap-coloured). Visible at growth 0.08
    def blob(centre, radii, part):
        res = bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=1.0)
        bmesh.ops.scale(bm, vec=radii, verts=res['verts'])
        bmesh.ops.translate(bm, vec=centre, verts=res['verts'])
        for v in res['verts']:
            v[P.col] = (min(0.075, max(0.0, v.co.z / 1.1 * 0.075)), part, 0.0, 1.0)
        for f in {f for v in res['verts'] for f in v.link_faces}:
            f.smooth = True

    def post(centre, radius, height, part):
        res = bmesh.ops.create_cone(bm, cap_ends=True, segments=10, radius1=radius * 1.3, radius2=radius, depth=height)
        bmesh.ops.translate(bm, vec=(centre[0], centre[1], height * 0.5), verts=res['verts'])
        for v in res['verts']:
            v[P.col] = (min(0.075, max(0.0, v.co.z / 1.1 * 0.075)), part, 0.0, 1.0)
    post((-0.45, -0.1), 0.07, 0.28, 1.0)                          # user request: the white sprout mushroom is smaller
    blob((-0.45, -0.1, 0.34), (0.2, 0.2, 0.18), 1.0)             # round white puffball
    blob((-0.45, -0.1, 0.23), (0.18, 0.18, 0.04), 1.0)
    post((0.35, 0.15), 0.1, 0.55, 1.0)
    blob((0.35, 0.15, 0.85), (0.27, 0.27, 0.42), 0.92)            # taller oval one in the cap colour
    blob((0.35, 0.15, 0.58), (0.3, 0.3, 0.05), 1.0)
    me = bpy.data.meshes.new('patch_tmp')
    bm.to_mesh(me)
    bm.free()
    return me, [c.get('hits', 0) for c in caps]


def _box(name, centre, size, main, coll):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co.x *= size[0]
        v.co.y *= size[1]
        v.co.z *= size[2]
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    coll.objects.link(o)
    o.parent = main
    o.matrix_parent_inverse = main.matrix_world.inverted()
    o.matrix_world = main.matrix_world @ mathutils.Matrix.Translation(centre)
    o.display_type = 'WIRE'
    o.hide_render = True
    return o


def bake_variant(n, offset_x=0.0):
    name = 'Plant_Platform_%02d' % n
    nn = '%02d' % n
    _clear(name)
    p = variant_params(n)
    pads = [dict(d) for d in (PADS[n] or PADS[1])]               # fixed layouts (the node group laid out the old six; the last cap is shared now)
    me, hits = build_patch(pads, TIP_TOP, n)
    me.name = name
    coll = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(coll)
    main = bpy.data.objects.new(name, me)
    coll.objects.link(main)
    main.location = (offset_x, 0, 0)
    me.materials.append(bpy.data.materials[MAT])
    shade_by_angle(me)
    mk = lambda nm, loc: _empty(nm, loc, main, coll)
    last = pads[-1]
    tip = mathutils.Vector((last['centre'][0], last['centre'][1], last['top']))
    out = mathutils.Vector((tip.x, tip.y, 0)).normalized() * 0.4
    mk('Anchor_%s@P' % nn, mathutils.Vector((0, 0, 0)))
    mk('Tip_%s@P' % nn, tip)
    mk('Land_%s@P' % nn, tip + mathutils.Vector((out.x, out.y, 0)))
    for k, pd in enumerate(pads):                       # flat-top collider per pad, ordered base -> tip
        d = 2 * pd['radius'] * 0.92
        _box('COL_%s_%d@P' % (nn, k), (pd['centre'][0], pd['centre'][1], pd['top'] - (0.14 if pd['dome'] else DISH * 0.55 + 0.1)), (d, d, 0.2), main, coll)   # dish: top halfway down the dish; dome: just under the apex
    main['kind'] = 'Platform'
    main['pads'] = json.dumps([{k: v for k, v in d.items() if k in ('dome', 'centre', 'top', 'radius')} for d in pads])
    main['stem_hits'] = str(hits)
    main['params'] = str({k: round(v, 3) for k, v in p.items()})
    return main


def build_all(count=3, save=True):
    for n in range(count + 1, 7):
        _clear('Plant_Platform_%02d' % n)   # 2026-11-27: six variants became three
    build_group()
    mains = [bake_variant(i + 1, offset_x=i * 14.0) for i in range(count)]
    reports = {}
    for m in mains:
        ok, rep = jump_check(json.loads(m['pads']))
        reports[m.name] = dict(ok=ok, tris=sum(len(f.vertices) - 2 for f in m.data.polygons), stem_hits=m['stem_hits'], **rep)
    old = bpy.data.objects.get('GN_Platform_Source')
    if old:
        bpy.data.objects.remove(old, do_unlink=True)
    src = _modifier_obj('GN_Platform_Source', variant_params(1))
    src.location = (-12, 0, 0)
    if save:
        bpy.ops.wm.save_as_mainfile(filepath='/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/plants.blend')
    return reports
