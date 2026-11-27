"""T07: Geometry Nodes beanstalk ladder (GN_Plant_Ladder) + variant baking.

In Blender (via MCP execute_blender_code):
    S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
    exec(open(S + 'plants_ladder.py').read())
    build_all()            # node group, 3 baked variants Plant_Ladder_01..03 (`STYLES`), saves plants.blend

The ladder grows along Blender +Z (= Unity +Y). The player climbs on the Blender -Y side (Unity -Z: the start-island side, contract v2.6),
so the steps are there; leaves, pods and tendrils grow out to the two flanks and keep that column clear. Blender +Y faces the target island. T51: no top platform; the stalk ends at z = Height right beside the target island's rim and `Land` is 1.9 m in front of the stalk top.
growth_t: R = z / (Height + VINE_EXT) (0..1; the stalk tapers into a thin vine above Height), G = part id (0 stalk: fluted, RIDGES fibres winding up, .34 vines + bean pods, .67 leaf-pad steps / leaves, ~.8 beans (yellow in the shader)),
B = sway weight (leaves bend from the stalk, pods swing from their stem; stalk, steps and tendrils stay still), A = 1 (no flowers).
Leaves carry the point of the stalk they grow from in two UV maps (`UVMap` = Blender x, z; `UVPivotY` = Blender y, 1 + its growth_t),
so the shader unrolls each leaf from there once the growth front has reached it (both 0 on everything else; contract 5.3).
Reuses the node helpers and preview material of plants_bridge.py.
"""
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
two_sided = _ns['two_sided']
shade_by_angle = _ns['shade_by_angle']
store_sway = _ns['store_sway']
MAT = _ns['MAT']

GROUP = 'GN_Plant_Ladder'
SEGMENTS = 64
STALK_RINGS = 48       # rings of the stalk mesh over its height (fewer than SEGMENTS: the ridged profile has more sides)
RIDGES = 7             # vertical fibres round the stalk (the profile alternates in and out, 2 x RIDGES sides)
FIBRE_TWIST = 0.15     # radians per metre: the fibres wind slowly round the stalk
FIBRE_SHARP = 30.0     # degrees: stalk edges sharper than this shade hard (the flute grooves)
VINE_EXT = 0.5         # the stalk keeps going this far above the top as a thin vine
TAPER_LEN = 5.0        # the trunk starts narrowing this far below the top
VINE_R = 0.035         # vine radius at the very tip
LAND_Y = 1.9           # Land: where the climber steps off, in front of the stalk top (on the target island)
leaf_shape = _ns['leaf_shape']

# Three beanstalks that differ in build (2026-11-27, user request: 3 clearly different ones instead of 6 near-copies). All are 11 m tall
# (LevelLayout.LadderHeight), so any of them fits any ladder gap.
# stalk 'fluted' one fluted, knobbly stalk with two guide vines round it   step 'pad'  leaf pads unrolling from the stalk
#       'braid'  three stems twisted round each other (no guide vines)          'stub' branch pegs with a knob
#       'cane'   a straight segmented cane with swollen nodes
# leaf  'blade' / 'heart' / 'grass' (long arching blades)                  hang 'pods' bean pods, 'bells' blue bell flowers, 'tassels' seed tassels
STYLES = {
    1: dict(stalk='fluted', step='pad', leaf='blade', hang='pods'),
    2: dict(stalk='braid', step='stub', leaf='heart', hang='bells'),
    3: dict(stalk='cane', step='pad', leaf='grass', hang='tassels'),
}


def _interface(tree):
    it = tree.interface
    it.new_socket('Geometry', in_out='OUTPUT', socket_type='NodeSocketGeometry')
    it.new_socket('Geometry', in_out='INPUT', socket_type='NodeSocketGeometry')
    spec = [
        ('Seed', 'NodeSocketInt', 1, 0, 9999),
        ('Height', 'NodeSocketFloat', 6.0, 4.0, 9.0),
        ('Twist', 'NodeSocketFloat', 0.7, 0.0, 1.5),
        ('StalkRadius', 'NodeSocketFloat', 0.18, 0.08, 0.3),
        ('RungSpacing', 'NodeSocketFloat', 0.5, 0.4, 0.7),
        ('LeafSize', 'NodeSocketFloat', 1.0, 0.4, 1.8),
        ('Sway', 'NodeSocketFloat', 0.25, 0.0, 0.5),
    ]
    for name, st, d, lo, hi in spec:
        s = it.new_socket(name, in_out='INPUT', socket_type=st)
        s.default_value = d
        s.min_value = lo
        s.max_value = hi


def build_group(style=None):
    style = style or STYLES[1]
    old = bpy.data.node_groups.get(GROUP)
    if old:
        bpy.data.node_groups.remove(old)
    tree = bpy.data.node_groups.new(GROUP, 'GeometryNodeTree')
    _interface(tree)
    b = _B(tree)
    gi = b.node('NodeGroupInput')
    go = b.node('NodeGroupOutput')
    I = gi.outputs
    seed, height, twist, rad, spacing, leafs, sway = (I[n] for n in (
        'Seed', 'Height', 'Twist', 'StalkRadius', 'RungSpacing', 'LeafSize', 'Sway'))

    def store_part(geo, value, domain='POINT'):
        return b.make('GeometryNodeStoreNamedAttribute', {'Geometry': geo, 'Name': 'part', 'Value': value},
                      data_type='FLOAT', domain=domain)

    def xform(geo, trans):
        return b.make('GeometryNodeTransform', {'Geometry': geo, 'Translation': trans})

    def flank_rot(tilt_lo, tilt_hi, lo, hi, sd):
        """Rotation for a part modelled on the climber's side (-Y): a tilt about X, then a yaw of `lo`..`hi` radians to the left or the right,
        so the part ends up on one of the two flanks and never in the climb column."""
        tilt = b.en(b.make('FunctionNodeRandomValue', {'Min': tilt_lo, 'Max': tilt_hi, 'Seed': b.m('ADD', seed, sd)}, data_type='FLOAT'))
        u = b.en(b.make('FunctionNodeRandomValue', {'Min': -1.0, 'Max': 1.0, 'Seed': b.m('ADD', seed, sd + 1)}, data_type='FLOAT'))
        yaw = b.m('MULTIPLY', b.m('SIGN', u), b.m('ADD', lo, b.m('MULTIPLY', b.m('ABSOLUTE', u), hi - lo)))
        return b.xyz(tilt, 0, yaw)

    # ---- stalk path: vertical, lateral sway fading to 0 at both ends (top stays above the anchor)
    def sway_curve(top, count):
        ln = b.make('GeometryNodeCurvePrimitiveLine', {'End': b.xyz(0, 0, top)})
        rs = b.make('GeometryNodeResampleCurve', {'Curve': ln, 'Count': count}, mode='COUNT')
        tt_ = b.make('GeometryNodeSplineParameter').outputs['Factor']
        zc = b.m('MULTIPLY', tt_, top)
        sn = b.m('SINE', b.m('MULTIPLY', b.m('MINIMUM', b.m('DIVIDE', zc, height), 1.0), math.pi))
        ps = b.make('GeometryNodeInputPosition').outputs[0]
        nx = b.make('ShaderNodeTexNoise', {'Vector': ps, 'W': b.m('MULTIPLY', seed, 3.7), 'Scale': 0.25}, noise_dimensions='4D')
        ny = b.make('ShaderNodeTexNoise', {'Vector': ps, 'W': b.m('MULTIPLY', seed, 5.3), 'Scale': 0.25}, noise_dimensions='4D')
        ox = b.m('MULTIPLY', b.m('MULTIPLY', b.m('SUBTRACT', nx.outputs['Fac'], 0.5), 2.0), b.m('MULTIPLY', sway, sn))
        oy = b.m('MULTIPLY', b.m('MULTIPLY', b.m('SUBTRACT', ny.outputs['Fac'], 0.5), 2.0), b.m('MULTIPLY', sway, sn))
        return b.make('GeometryNodeSetPosition', {'Geometry': rs, 'Offset': b.xyz(ox, oy, 0)}), zc

    base, _ = sway_curve(height, SEGMENTS)
    # the stalk itself runs VINE_EXT above the top and tapers to a thin vine (climbing, rungs and pods use `base`)
    top2 = b.m('ADD', height, VINE_EXT)
    stalk_path, zz_ = sway_curve(top2, b.m('ROUND', b.m('MULTIPLY', b.m('DIVIDE', top2, height), STALK_RINGS)))
    knots = b.m('ADD', 1.0, b.m('MULTIPLY', 0.22, b.m('MAXIMUM', b.m('SINE', b.m('ADD', b.m('MULTIPLY', zz_, 4.2), b.m('MULTIPLY', seed, 0.7))), 0.0)))   # T67: knobbly nodes
    zf = b.m('DIVIDE', zz_, height)
    flare = b.m('ADD', 1.0, b.m('MULTIPLY', 0.7, b.m('POWER', b.m('MAXIMUM', b.m('SUBTRACT', 1.0, b.m('MULTIPLY', zf, 9.0)), 0.0), 2.0)))   # swollen root
    body = b.m('MULTIPLY', b.m('MULTIPLY', rad, b.m('SUBTRACT', 1.15, b.m('MULTIPLY', zf, 0.35))), b.m('MULTIPLY', knots, flare))
    # smoothstep from the trunk into the vine: starts TAPER_LEN below the top, thin vine at the very tip
    u = b.m('DIVIDE', b.m('SUBTRACT', zz_, b.m('SUBTRACT', height, TAPER_LEN)), TAPER_LEN + VINE_EXT, clamp=True)
    sm = b.m('MULTIPLY', b.m('MULTIPLY', u, u), b.m('SUBTRACT', 3.0, b.m('MULTIPLY', u, 2.0)))
    taper = b.m('ADD', b.m('MULTIPLY', body, b.m('SUBTRACT', 1.0, sm)), b.m('MULTIPLY', VINE_R, sm))

    parts = []
    # ---- stalk: a fluted profile (RIDGES vertical fibres, the sides alternate 12 % in and out; bake_variant makes the grooves sharp) that winds slowly up the stalk (curve tilt)
    prof = b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 2 * RIDGES, 'Radius': 1.0})
    pidx_ = b.make('GeometryNodeInputIndex').outputs[0]
    flute = b.m('ADD', 1.0, b.m('MULTIPLY', b.m('COSINE', b.m('MULTIPLY', pidx_, math.pi)), 0.12))
    prof = b.make('GeometryNodeSetPosition', {'Geometry': prof, 'Position': b.vm('SCALE', b.make('GeometryNodeInputPosition').outputs[0], flute)})
    fib = b.make('GeometryNodeSetCurveTilt', {'Curve': stalk_path, 'Tilt': b.m('MULTIPLY', zz_, FIBRE_TWIST)})
    if style['stalk'] == 'fluted':
        stalk = b.make('GeometryNodeCurveToMesh', {'Curve': fib, 'Profile Curve': prof, 'Scale': taper, 'Fill Caps': True})
        parts.append(store_part(stalk, 0.0).outputs[0])
    elif style['stalk'] == 'braid':
        # three stems wound round each other (one turn every 2.6 m), each a little over half the trunk's radius, meeting in the vine at the top
        for i in range(3):
            ha = b.m('ADD', b.m('MULTIPLY', zz_, math.tau / 2.6), i * math.tau / 3 + 0.4)
            hr_ = b.m('MULTIPLY', taper, 0.62)
            hp = b.make('GeometryNodeSetPosition', {'Geometry': stalk_path, 'Offset': b.xyz(b.m('MULTIPLY', b.m('COSINE', ha), hr_), b.m('MULTIPLY', b.m('SINE', ha), hr_), 0)})
            hp = b.make('GeometryNodeResampleCurve', {'Curve': hp, 'Count': 90}, mode='COUNT')
            sm = b.make('GeometryNodeCurveToMesh', {'Curve': hp, 'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 7, 'Radius': 1.0}),
                                                    'Scale': b.m('MULTIPLY', taper, 0.58), 'Fill Caps': True})
            parts.append(store_part(sm, 0.0).outputs[0])
    else:   # 'cane': smooth round cane, a swollen ring every 0.95 m, straight (the sway is halved in variant_params)
        node = b.m('ADD', 1.0, b.m('MULTIPLY', 0.22, b.m('POWER', b.m('MAXIMUM', b.m('COSINE', b.m('MULTIPLY', zz_, math.tau / 0.95)), 0.0), 10.0)))
        cs = b.m('MULTIPLY', b.m('DIVIDE', taper, b.m('MAXIMUM', knots, 1.0)), node)
        cane = b.make('GeometryNodeResampleCurve', {'Curve': stalk_path, 'Count': 150}, mode='COUNT')   # fine enough for the narrow node rings
        stalk = b.make('GeometryNodeCurveToMesh', {'Curve': cane, 'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 9, 'Radius': 1.0}),
                                                   'Scale': cs, 'Fill Caps': True})
        parts.append(store_part(stalk, 0.0).outputs[0])

    # ---- two guide vines spiralling round the stalk
    hres = b.make('GeometryNodeResampleCurve', {'Curve': base, 'Count': 64}, mode='COUNT')
    ht = b.make('GeometryNodeSplineParameter').outputs['Factor']
    hz = b.m('MULTIPLY', ht, height)
    circ = b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 5, 'Radius': 0.04})   # five sides shade as a round vine (four read as a square wire)
    for k in ((0.0, math.pi) if style['stalk'] == 'fluted' else ()):
        ang = b.m('ADD', b.m('MULTIPLY', hz, twist), k)
        ro = b.m('ADD', rad, 0.09)
        off = b.xyz(b.m('MULTIPLY', b.m('COSINE', ang), ro), b.m('MULTIPLY', b.m('SINE', ang), ro), 0)
        vine = b.make('GeometryNodeSetPosition', {'Geometry': hres, 'Offset': off})
        m = b.make('GeometryNodeCurveToMesh', {'Curve': vine, 'Profile Curve': circ, 'Fill Caps': True})
        parts.append(store_part(m, 0.34).outputs[0])

    # ---- rungs on the climber's side (-Y), between z = 0.3 and Height - 0.45
    rcount = b.m('MAXIMUM', b.m('ROUND', b.m('DIVIDE', height, b.m('MULTIPLY', spacing, 2.0))), 2.0)   # user request: half the steps (every other one of RungSpacing)
    rpts = b.make('GeometryNodeCurveToPoints', {'Curve': base, 'Count': rcount}, mode='COUNT')
    pz = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Z']
    sel = b.m('MULTIPLY', b.m('GREATER_THAN', pz, 0.3), b.m('LESS_THAN', pz, b.m('SUBTRACT', height, 0.45)))
    # leafy step: a thick oval leaf pad growing out of the stalk (narrow at the stalk, 0.94 m wide at its outer half, 0.5 m deep), its sides
    # cupped up and its outer edge dipping a little; 6 cm thick (a pad joined to a flipped copy and extruded), 64 triangles (the rounded slab had 48)
    pad = b.make('GeometryNodeFillCurve', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 8, 'Radius': 1.0})}, mode='N-gons')
    pad = b.make('GeometryNodeSubdivideMesh', {'Mesh': pad, 'Level': 1})
    pq = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')})
    qx, qy = pq.outputs['X'], pq.outputs['Y']   # unit disc: y = +1 at the stalk, -1 at the outer edge
    pw = b.m('MULTIPLY', qx, b.m('SUBTRACT', 0.36, b.m('MULTIPLY', qy, 0.12)))
    pdy = b.m('MULTIPLY', b.m('SUBTRACT', qy, 1.0), 0.25)
    out_ = b.m('MULTIPLY', b.m('SUBTRACT', 1.0, qy), 0.5)
    pz_ = b.m('SUBTRACT', b.m('MULTIPLY', b.m('MULTIPLY', qx, qx), 0.07), b.m('MULTIPLY', b.m('MULTIPLY', out_, out_), 0.05))
    pad = b.make('GeometryNodeSetPosition', {'Geometry': pad, 'Position': b.xyz(pw, pdy, pz_)})
    padb = b.make('GeometryNodeFlipFaces', {'Mesh': pad})
    padt = b.make('GeometryNodeExtrudeMesh', {'Mesh': pad, 'Offset': b.xyz(0, 0, 0.06), 'Individual': False}, mode='FACES')   # a linked vector: a constant here is ignored (the socket's implicit field is the normal)
    pj_ = b.make('GeometryNodeJoinGeometry')
    tree.links.new(padb.outputs[0], pj_.inputs[0])
    tree.links.new(padt.outputs['Mesh'], pj_.inputs[0])
    pad = b.make('GeometryNodeMergeByDistance', {'Geometry': pj_, 'Distance': 0.001})
    rung = xform(pad, b.xyz(0, b.m('MULTIPLY', b.m('SUBTRACT', rad, 0.06), -1.0), -0.05))
    if style['step'] == 'stub':
        # a branch peg out of the stalk toward the climber, rising a little, with a round knob at its end
        peg = b.make('GeometryNodeMeshCone', {'Vertices': 7, 'Radius Top': 0.05, 'Radius Bottom': 0.085, 'Depth': 0.62})
        peg = b.make('GeometryNodeTransform', {'Geometry': peg.outputs['Mesh'], 'Rotation': b.xyz(math.pi / 2 - 0.15, 0, 0), 'Translation': b.xyz(0, -0.31, 0.05)})
        knob = b.make('GeometryNodeTransform', {'Geometry': b.make('GeometryNodeMeshUVSphere', {'Segments': 8, 'Rings': 5, 'Radius': 0.09}), 'Translation': b.xyz(0, -0.62, 0.1)})
        kj = b.make('GeometryNodeJoinGeometry')
        tree.links.new(peg.outputs[0], kj.inputs[0])
        tree.links.new(knob.outputs[0], kj.inputs[0])
        rung = xform(kj, b.xyz(0, b.m('MULTIPLY', b.m('SUBTRACT', rad, 0.08), -1.0), 0.0))
    rrot = b.make('FunctionNodeRandomValue', {'Min': (0, 0, -0.2), 'Max': (0, 0, 0.2), 'Seed': b.m('ADD', seed, 7)},
                  data_type='FLOAT_VECTOR')
    ri = b.make('GeometryNodeInstanceOnPoints', {'Points': rpts.outputs['Points'], 'Selection': sel, 'Instance': rung,
                                                 'Rotation': b.en(rrot)})
    ri = store_part(ri, 0.67 if style['step'] == 'pad' else 0.34, 'INSTANCE')
    ri = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ri, 'Name': 'lf', 'Value': 1.0 if style['step'] == 'pad' else 0.0}, data_type='FLOAT', domain='INSTANCE')   # each leaf-pad step unrolls from the stalk like a leaf
    ri = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ri, 'Name': 'lpiv', 'Value': b.make('GeometryNodeInputPosition').outputs[0]},
                data_type='FLOAT_VECTOR', domain='INSTANCE')
    parts.append(ri.outputs[0])

    # ---- leaves on the two flanks (the blade is modelled pointing along -Y, `flank_rot` turns it sideways)
    lcount = b.m('MAXIMUM', b.m('ROUND', b.m('MULTIPLY', height, {'blade': 1.12, 'heart': 0.8, 'grass': 1.5}[style['leaf']])), 1.0)   # user request: 30% fewer leaves (was 1.6 per metre)
    lf = b.make('GeometryNodeFillCurve', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 12, 'Radius': 0.3})}, mode='N-gons')
    lf = b.make('GeometryNodeSubdivideMesh', {'Mesh': lf, 'Level': 1})
    lf = b.make('GeometryNodeTransform', {'Geometry': lf, 'Scale': b.xyz(0.75, 1.9, 1.0), 'Translation': b.xyz(0, -0.55, 0)})   # T67: long pointed blade, base at the stalk
    ly = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Y']
    lx = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['X']
    droop = b.m('ADD', b.m('MULTIPLY', b.m('MULTIPLY', ly, ly), -0.35), b.m('MULTIPLY', b.m('MULTIPLY', lx, lx), 1.6))   # drooping tip, cupped sides
    lf = b.make('GeometryNodeSetPosition', {'Geometry': lf, 'Offset': b.xyz(0, 0, droop)})
    lf = two_sided(b, tree, store_sway(b, lf, 1.12))   # the climber looks at the leaves from below; the tip sways, the root stays on the stalk
    if style['leaf'] != 'blade':
        # bridge leaf shapes point along +Y: turn them to -Y (the flank_rot convention) and size them up for an 11 m stalk
        lf = b.make('GeometryNodeTransform', {'Geometry': leaf_shape(b, tree, 'broad' if style['leaf'] == 'heart' else 'willow'),
                                              'Rotation': b.xyz(0, 0, math.pi), 'Scale': (1.6, 1.6, 1.6) if style['leaf'] == 'heart' else (1.9, 1.25, 1.0)})
        if style['leaf'] == 'grass':
            lf = b.make('GeometryNodeTransform', {'Geometry': lf, 'Rotation': b.xyz(-0.5, 0, 0)})   # the long blades arch up first
    leaf_geo = xform(lf, b.xyz(0, b.m('MULTIPLY', rad, -1.6 if style['stalk'] == 'fluted' else -1.2), 0))
    for cnt, geo, pid, smin, smax, sd in ((lcount, leaf_geo, 0.67, 0.7, 1.3, 11),):
        pts = b.make('GeometryNodeCurveToPoints', {'Curve': base, 'Count': cnt}, mode='COUNT')
        rs = b.make('FunctionNodeRandomValue', {'Min': smin, 'Max': smax, 'Seed': b.m('ADD', seed, sd + 5)}, data_type='FLOAT')
        sc = b.m('MULTIPLY', b.en(rs), leafs)
        ip = b.make('GeometryNodeInstanceOnPoints', {'Points': pts.outputs['Points'], 'Instance': geo,
                                                     'Rotation': flank_rot(-0.4, 0.4, 1.1, 2.0, sd), 'Scale': b.xyz(sc, sc, sc)})   # 2.0 rad at most: a long leaf near the top stays short of the target island's rim
        ip = store_part(ip, pid, 'INSTANCE')
        ip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ip, 'Name': 'lf', 'Value': 1.0}, data_type='FLOAT', domain='INSTANCE')   # unrolls from the stalk
        ip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ip, 'Name': 'lpiv', 'Value': b.make('GeometryNodeInputPosition').outputs[0]},
                    data_type='FLOAT_VECTOR', domain='INSTANCE')
        parts.append(ip.outputs[0])

    # ---- curling tendrils (T67)
    sp = b.make('GeometryNodeCurveSpiral', {'Resolution': 6, 'Rotations': 2.2, 'Start Radius': 0.12, 'End Radius': 0.01, 'Height': 0.1})
    sp = b.make('GeometryNodeTransform', {'Geometry': sp, 'Rotation': b.xyz(math.pi / 2, 0, 0)})
    tm = b.make('GeometryNodeCurveToMesh', {'Curve': sp, 'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 3, 'Radius': 0.014})})
    tcount = b.m('MAXIMUM', b.m('ROUND', b.m('MULTIPLY', height, 1.4)), 3.0)
    tpts = b.make('GeometryNodeCurveToPoints', {'Curve': base, 'Count': tcount}, mode='COUNT')
    tmesh = xform(tm, b.xyz(0, b.m('MULTIPLY', rad, -0.9), 0))
    tins = b.make('GeometryNodeInstanceOnPoints', {'Points': tpts.outputs['Points'], 'Instance': tmesh, 'Rotation': flank_rot(-0.5, 0.5, 1.0, 2.6, 71),
                                                   'Scale': b.xyz(1.6, 1.6, 1.6)})
    parts.append(store_part(tins, 0.34, 'INSTANCE').outputs[0])

    # ---- bean pods hanging on the two flanks: slim closed green pods (a seam ridge, a curled tip) and two open pods (one low, one near the top) showing three yellow beans
    pcount = b.m('MAXIMUM', b.m('ROUND', b.m('MULTIPLY', height, 1.05)), 3.0)   # user request: 30% fewer pods (was 1.5 per metre)

    def pod_shape(open_pod):
        body = b.make('GeometryNodeMeshUVSphere', {'Segments': 8, 'Rings': 7, 'Radius': 0.5})
        body = xform(b.make('GeometryNodeTransform', {'Geometry': body, 'Scale': b.xyz(0.2, 0.17, 0.5)}), b.xyz(0, 0, -0.3))
        body = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': body, 'Name': 'part', 'Value': 0.34}, data_type='FLOAT', domain='POINT')
        pj = b.make('GeometryNodeJoinGeometry')
        tree.links.new(body.outputs[0], pj.inputs[0])
        ridge = b.make('GeometryNodeMeshUVSphere', {'Segments': 5, 'Rings': 5, 'Radius': 0.5})                    # seam along the front of the pod (kept light: it pays for the two-sided leaves)
        ridge = xform(b.make('GeometryNodeTransform', {'Geometry': ridge, 'Scale': b.xyz(0.04, 0.05, 0.46)}), b.xyz(0, 0.075, -0.3))
        ridge = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ridge, 'Name': 'part', 'Value': 0.67}, data_type='FLOAT', domain='POINT')
        tree.links.new(ridge.outputs[0], pj.inputs[0])
        tip = b.make('GeometryNodeMeshUVSphere', {'Segments': 6, 'Rings': 4, 'Radius': 0.5})                       # little curled stem end
        tip = xform(b.make('GeometryNodeTransform', {'Geometry': tip, 'Scale': b.xyz(0.05, 0.05, 0.14)}), b.xyz(0, 0, -0.02))
        tip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': tip, 'Name': 'part', 'Value': 0.67}, data_type='FLOAT', domain='POINT')
        tree.links.new(tip.outputs[0], pj.inputs[0])
        if open_pod:
            for zz in (-0.14, -0.3, -0.46):
                bean = b.make('GeometryNodeMeshUVSphere', {'Segments': 8, 'Rings': 5, 'Radius': 0.085})
                bean = xform(bean, b.xyz(0, 0.085, zz))
                bean = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': bean, 'Name': 'part', 'Value': 0.8}, data_type='FLOAT', domain='POINT')
                tree.links.new(bean.outputs[0], pj.inputs[0])
        return xform(store_sway(b, b.make('GeometryNodeRealizeInstances', {'Geometry': pj}), 0.6), b.xyz(0, b.m('MULTIPLY', rad, -1.2), 0))   # swings from its stem

    if style['hang'] == 'bells':
        # hanging bell flowers: a curved stem and a mist-blue bell (white rim), swinging from the stem
        def pod_shape(open_pod):
            pj = b.make('GeometryNodeJoinGeometry')
            st_ = b.make('GeometryNodeMeshCylinder', {'Vertices': 5, 'Radius': 0.018, 'Depth': 0.3, 'Side Segments': 1})
            st_ = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': xform(st_.outputs['Mesh'], b.xyz(0, 0, -0.15)), 'Name': 'part', 'Value': 0.34}, data_type='FLOAT', domain='POINT')
            tree.links.new(st_.outputs[0], pj.inputs[0])
            bell = b.make('GeometryNodeMeshCone', {'Vertices': 10, 'Radius Top': 0.05, 'Radius Bottom': 0.15 if open_pod else 0.12, 'Depth': 0.24, 'Side Segments': 2}, fill_type='NONE')
            bpos = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Z']
            flare = b.m('ADD', 1.0, b.m('MULTIPLY', b.m('MAXIMUM', b.m('MULTIPLY', bpos, -1.0), 0.0), 2.2))
            bell = b.make('GeometryNodeSetPosition', {'Geometry': bell.outputs['Mesh'], 'Position': b.vm('MULTIPLY', b.make('GeometryNodeInputPosition').outputs[0], b.xyz(flare, flare, 1.0))})
            bell = two_sided(b, tree, xform(bell, b.xyz(0, 0, -0.4)))
            bell = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': bell, 'Name': 'part', 'Value': 0.975}, data_type='FLOAT', domain='POINT')
            tree.links.new(bell.outputs[0], pj.inputs[0])
            return xform(store_sway(b, b.make('GeometryNodeRealizeInstances', {'Geometry': pj}), 0.5), b.xyz(0, b.m('MULTIPLY', rad, -1.2), 0))
    elif style['hang'] == 'tassels':
        # seed tassels: a drooping thread with a loose cluster of yellow seeds
        def pod_shape(open_pod):
            pj = b.make('GeometryNodeJoinGeometry')
            st_ = b.make('GeometryNodeMeshCylinder', {'Vertices': 4, 'Radius': 0.015, 'Depth': 0.5, 'Side Segments': 1})
            st_ = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': xform(st_.outputs['Mesh'], b.xyz(0, 0, -0.25)), 'Name': 'part', 'Value': 0.67}, data_type='FLOAT', domain='POINT')
            tree.links.new(st_.outputs[0], pj.inputs[0])
            for k, (dx, dy, dz) in enumerate(((0, 0, -0.5), (0.06, 0.03, -0.42), (-0.05, 0.05, -0.38), (0.02, -0.06, -0.33), (-0.04, -0.03, -0.56), (0.05, -0.02, -0.6))[:6 if open_pod else 4]):
                sd_ = b.make('GeometryNodeMeshUVSphere', {'Segments': 6, 'Rings': 4, 'Radius': 0.06})
                sd_ = b.make('GeometryNodeTransform', {'Geometry': sd_, 'Scale': (0.8, 0.8, 1.3), 'Translation': (dx, dy, dz)})
                sd_ = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': sd_, 'Name': 'part', 'Value': 0.8}, data_type='FLOAT', domain='POINT')
                tree.links.new(sd_.outputs[0], pj.inputs[0])
            return xform(store_sway(b, b.make('GeometryNodeRealizeInstances', {'Geometry': pj}), 0.6), b.xyz(0, b.m('MULTIPLY', rad, -1.2), 0))
    ppts = b.make('GeometryNodeCurveToPoints', {'Curve': base, 'Count': pcount}, mode='COUNT')
    psz = b.en(b.make('FunctionNodeRandomValue', {'Min': 1.3, 'Max': 1.9, 'Seed': b.m('ADD', seed, 59)}, data_type='FLOAT'))
    pidx = b.make('GeometryNodeInputIndex').outputs[0]
    is_open = b.m('MULTIPLY', b.m('GREATER_THAN', pidx, 2.5), b.m('LESS_THAN', pidx, 3.5))
    top_open = b.m('MULTIPLY', b.m('GREATER_THAN', pidx, b.m('SUBTRACT', pcount, 3.5)), b.m('LESS_THAN', pidx, b.m('SUBTRACT', pcount, 2.5)))   # user request: a second open pod near the top (second from last)
    is_open = b.m('MAXIMUM', is_open, top_open)
    prot = flank_rot(-0.55, -0.15, 1.4, 2.2, 53)   # 1.4 rad at least: a pod hangs clear of the ends of the steps
    for open_pod, sel_ in ((False, b.m('SUBTRACT', 1.0, is_open)), (True, is_open)):
        pins = b.make('GeometryNodeInstanceOnPoints', {'Points': ppts.outputs['Points'], 'Selection': sel_, 'Instance': pod_shape(open_pod),
                                                       'Rotation': prot, 'Scale': b.xyz(psz, psz, psz)})
        parts.append(pins.outputs[0])

    # (T51: no platform at the top any more: the climber steps straight onto the target island at `Land`)

    join = b.make('GeometryNodeJoinGeometry')
    for p in parts:
        tree.links.new(p, join.inputs[0])
    real = b.make('GeometryNodeRealizeInstances', {'Geometry': join})
    pz2 = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Z']
    tt = b.m('DIVIDE', pz2, b.m('ADD', height, VINE_EXT), clamp=True)
    part = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'part'}).outputs['Attribute']
    swayw = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'swayw'}).outputs['Attribute']
    col = b.make('FunctionNodeCombineColor', {'Red': tt, 'Green': part, 'Blue': swayw, 'Alpha': 1.0}, mode='RGB')
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': real, 'Name': 'growth_t', 'Value': col},
                data_type='FLOAT_COLOR', domain='POINT')
    # leaf roots as two UV maps (FBX carries UVs, not custom attributes): Unity object space = Blender (x, z, y); UVPivotY.y = 1 + root growth_t
    lf = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'lf'}).outputs['Attribute']
    lsep = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT_VECTOR', inputs={'Name': 'lpiv'}).outputs['Attribute']})
    lroot = b.m('DIVIDE', lsep.outputs['Z'], b.m('ADD', height, VINE_EXT), clamp=True)
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': st, 'Name': 'UVMap', 'Value': b.xyz(lsep.outputs['X'], lsep.outputs['Z'], 0)},
                data_type='FLOAT2', domain='CORNER')
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': st, 'Name': 'UVPivotY', 'Value': b.xyz(lsep.outputs['Y'], b.m('MULTIPLY', lf, b.m('ADD', 1.0, lroot)), 0)},
                data_type='FLOAT2', domain='CORNER')
    mat = b.make('GeometryNodeSetMaterial', {'Geometry': st, 'Material': make_material()})
    tree.links.new(mat.outputs[0], go.inputs[0])
    return tree


# ---------------------------------------------------------------- variants
# Twist, StalkRadius, RungSpacing, LeafSize, Sway per variant; every one is 11 m tall (LevelLayout.LadderHeight)
VARIANTS = {
    1: (0.75, 0.2, 0.55, 1.1, 0.25),
    2: (0.75, 0.26, 0.55, 1.0, 0.3),
    3: (0.75, 0.17, 0.55, 1.0, 0.12),
}


def variant_params(n):
    tw, sr, rs, ls, sw = VARIANTS[n]
    return dict(Seed=n * 13 + 5, Height=11.0, Twist=tw, StalkRadius=sr, RungSpacing=rs, LeafSize=ls, Sway=sw)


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


def _box(name, centre, size, parent, coll, main):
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
    name = 'Plant_Ladder_%02d' % n
    nn = '%02d' % n
    _clear(name)
    p = variant_params(n)
    build_group(STYLES[n])   # the group is rebuilt per variant: the stalk, steps, leaves and hanging parts are baked into it
    tmp = _modifier_obj('tmp_' + name, p)
    ev = tmp.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = bpy.data.meshes.new_from_object(ev)
    me.name = name
    bpy.data.objects.remove(tmp, do_unlink=True)
    coll = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(coll)
    main = bpy.data.objects.new(name, me)
    coll.objects.link(main)
    main.location = (offset_x, 0, 0)
    bm = bmesh.new()
    bm.from_mesh(me)
    closed = [f for f in bm.faces if all(len(e.link_faces) == 2 for e in f.edges)]
    bmesh.ops.recalc_face_normals(bm, faces=closed)
    bm.to_mesh(me)
    bm.free()
    me.materials.clear()
    me.materials.append(bpy.data.materials[MAT])
    shade_by_angle(me)
    # vertical-fibre bark: the stalk's flute grooves shade sharp, so the fibres read as crisp strips winding up (smooth, they all but vanished)
    gcol = me.color_attributes['growth_t']
    bm = bmesh.new()
    bm.from_mesh(me)
    stalk = lambda v: gcol.data[v.index].color[1] < 0.01
    for e in bm.edges:
        if len(e.link_faces) == 2 and stalk(e.verts[0]) and stalk(e.verts[1]) and e.calc_face_angle(0.0) > math.radians(FIBRE_SHARP):
            e.smooth = False
    bm.to_mesh(me)
    bm.free()
    H = p['Height']
    mk = lambda nm, loc: _empty(nm, loc, main, coll)
    mk('Anchor_%s@L' % nn, mathutils.Vector((0, 0, 0)))
    mk('Tip_%s@L' % nn, mathutils.Vector((0, 0, H)))
    mk('Land_%s@L' % nn, mathutils.Vector((0, LAND_Y, H)))
    # one climb trigger, reaching 1.2 m above the top so W keeps climbing to the step-off (LadderPrefabBuilder resizes it to span both sides of the stalk)
    _box('CLIMB_%s_0@L' % nn, (0, 0.55, (H + 1.2) / 2), (1.1, 1.0, H + 1.2), main, coll, main)
    # a thin collider along the stalk (the pipeline wants one proxy; it stays clear of the climb line at 0.5 m)
    _box('COL_%s_0@L' % nn, (0, 0, H / 2), (0.12, 0.12, H), main, coll, main)
    main['kind'] = 'Ladder'
    main['params'] = str({k: round(v, 3) for k, v in p.items()})
    return main


def build_all(count=3, save=True):
    for n in range(count + 1, 7):
        _clear('Plant_Ladder_%02d' % n)   # 2026-11-27: six variants became three
    mains = [bake_variant(i + 1, offset_x=i * 4.0) for i in range(count)]
    old = bpy.data.objects.get('GN_Ladder_Source')
    if old:
        bpy.data.objects.remove(old, do_unlink=True)
    build_group(STYLES[1])
    src = _modifier_obj('GN_Ladder_Source', variant_params(1))
    src.location = (-5, 0, 0)
    if save:
        bpy.ops.wm.save_as_mainfile(filepath='/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/plants.blend')
    return [m.name for m in mains]
