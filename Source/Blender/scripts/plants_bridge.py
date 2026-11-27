"""T06: Geometry Nodes vine bridge (GN_Plant_Bridge) + variant baking.

In Blender (via MCP execute_blender_code):
    S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
    exec(open(S + 'plants_bridge.py').read())
    build_all()            # node group, preview material, 3 baked variants Plant_Bridge_01..03, saves plants.blend

The bridge grows along Blender +Y (straight in Y, arc in Z, lateral wobble in X), starts at the origin (Anchor).
growth_t (vertex colour attribute): R = growth 0..1 (= y / Length, monotonic), G = part id (.1 deck strands, .12 slats: the light walking surface;
.34 vines, .67 leaves, 1 blossoms), B = sway weight (0 at a leaf's or flower's root -> 1 at its tip; 0 on everything that must not move),
A = flower opening (the growth_t of the flower's centre, < 1; 1 = not a flower). Flowers also carry their centre in two UV maps
(`UVMap` = Blender x, z; `UVPivotY` = Blender y, 0), so the shader can open each one round its own centre (Unity object space x, y, z).
The handrail leaves carry their root the same way, with 1 + the root's growth_t in `UVPivotY`.y, so the shader unrolls each one from its
root once the growth front has reached it (0 on everything else; the sprout's leaves are already out at planting).
Palette lookup by G happens in the shader (M_PlantGrow); the Blender preview material M_Bridge_Preview mirrors it.
Each variant has its own deck, rail, leaf and flower (`STYLES`), so the three bridges differ in build, not only in size.
"""
import math
import random
import bpy
import bmesh
import mathutils

SPROUT_LEN = 2.7        # user request: the sprout is about 3x the first version (0.9 m)
GROUP = 'GN_Plant_Bridge'
MAT = 'M_Bridge_Preview'
SEGMENTS = 24
FINE_STEP = 0.25        # the twisting vines (deck wraps, edge braids) sample their path every 0.25 m: at 24 points they showed as zig-zags
FLOWER_START_CLEAR = 3.0   # user request: no flowers on the first 3 m of the rails (the start, with the sprout vines, was crowded)
FLOWER_OPEN_MAX = 0.99   # vertex colour A of a flower never reaches 1 (1 = not a flower)

# Three bridges that differ in build, not only in size (2026-11-27, user request: 3 clearly different bridges instead of 6 near-copies):
# deck  'woven'    three braided strands, two zig-zag wraps and woven slats
#       'leafwalk' one thick twisted vine carrying overlapping round leaf pads (shingled like scales)
#       'rungs'    two twisted side vines with round branch rungs across, like a rope ladder laid flat
# rail  'hand'     handrail at 0.85 m with two twisting strands along the deck edge
#       'loops'    a garland: posts every 1.8 m, the rail sagging between them
#       'spirals'  no rail: a thick edge vine with tall curling tendrils; the leaves hang under the deck like a curtain
STYLES = {
    1: dict(leaf='blade', flower='classic', deck='woven', rail='hand'),
    2: dict(leaf='broad', flower='daisy', deck='leafwalk', rail='loops'),
    3: dict(leaf='willow', flower='star', deck='rungs', rail='spirals'),
}
GARLAND = 1.8           # 'loops' rail: post spacing (m)


# ---------------------------------------------------------------- node helpers
class _B:
    def __init__(self, tree):
        self.t = tree
        self.n = tree.nodes
        self.x = 0

    def node(self, idname, **props):
        nd = self.n.new(idname)
        for k, v in props.items():
            if hasattr(nd, k):
                setattr(nd, k, v)
            else:  # Blender 5: mode enums became menu input sockets
                nd.inputs[k.capitalize()].default_value = (v if '-' in v else v.replace('_', ' ').title()) if isinstance(v, str) else v
        nd.location = (self.x, 0)
        self.x += 190
        return nd

    def out(self, v, name=None):
        """v: socket, node (first enabled output / `name`) or constant."""
        if isinstance(v, bpy.types.NodeSocket):
            return v
        if isinstance(v, bpy.types.Node):
            if name:
                return v.outputs[name]
            for s in v.outputs:
                if s.enabled:
                    return s
        return None

    def en(self, nd):
        return next(x for x in nd.outputs if x.enabled)

    def set(self, nd, inp, v):
        sock = inp if not isinstance(inp, str) else next(
            (x for x in nd.inputs if x.name == inp and x.enabled), nd.inputs[inp])
        if isinstance(inp, int):
            sock = [x for x in nd.inputs if x.enabled][inp] if nd.bl_idname != 'ShaderNodeMath' else nd.inputs[inp]
        o = self.out(v)
        if o is not None:
            self.t.links.new(o, sock)
        else:
            sock.default_value = v

    def make(self, idname, inputs=None, **props):
        nd = self.node(idname, **props)
        for k, v in (inputs or {}).items():
            self.set(nd, k, v)
        return nd

    # math
    def m(self, op, a, b=None, c=None, clamp=False):
        nd = self.node('ShaderNodeMath', operation=op)
        nd.use_clamp = clamp
        for i, v in enumerate((a, b, c)):
            if v is not None:
                self.set(nd, i, v)
        return nd.outputs[0]

    def vm(self, op, a, b=None, c=None):
        nd = self.node('ShaderNodeVectorMath', operation=op)
        for i, v in enumerate((a, b, c)):
            if v is not None:
                self.set(nd, i, v)
        return nd.outputs['Vector'] if op not in ('DOT_PRODUCT', 'LENGTH', 'DISTANCE') else nd.outputs['Value']

    def xyz(self, x, y, z):
        nd = self.node('ShaderNodeCombineXYZ')
        for i, v in enumerate((x, y, z)):
            self.set(nd, i, v)
        return nd.outputs[0]


def two_sided(b, tree, geo):
    """A card (leaf blade) plus a flipped copy of itself. The grow shader culls back faces, so a single-sided card is invisible from behind:
    the leaves vanished for anyone looking up at a beanstalk or at a bridge from below."""
    flipped = b.make('GeometryNodeFlipFaces', {'Mesh': geo})
    both = b.make('GeometryNodeJoinGeometry')
    tree.links.new(b.out(geo), both.inputs[0])
    tree.links.new(flipped.outputs[0], both.inputs[0])
    return both


def store_sway(b, geo, reach):
    """Sway weight `swayw` on a part modelled with its root at the origin: 0 at the root, 1 at `reach` metres and beyond. The shader scales
    the breeze offset by it (vertex colour B), so a leaf bends from its stalk instead of drifting off it as a whole."""
    d = b.vm('LENGTH', b.make('GeometryNodeInputPosition').outputs[0])
    w = b.m('DIVIDE', d, reach, clamp=True)
    return b.make('GeometryNodeStoreNamedAttribute', {'Geometry': geo, 'Name': 'swayw', 'Value': w}, data_type='FLOAT', domain='POINT')


def leaf_shape(b, tree, shape):
    """A leaf card with its root at the origin, pointing along +Y, cupped across and drooping toward the tip, two-sided, with `swayw`.
    blade: the pointed T67 blade; broad: a round leaf; willow: long and narrow; clover: three round leaflets fanned from one root."""
    def blade(res, sx, sy, ty, droop, cup, rot=0.0):
        lf = b.make('GeometryNodeFillCurve', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': res, 'Radius': 0.3})}, mode='N-gons')
        lf = b.make('GeometryNodeSubdivideMesh', {'Mesh': lf, 'Level': 1})
        lf = b.make('GeometryNodeTransform', {'Geometry': lf, 'Scale': b.xyz(sx, sy, 1.0), 'Translation': b.xyz(0, ty, 0)})
        p = b.make('GeometryNodeInputPosition')
        ly = b.make('ShaderNodeSeparateXYZ', {'Vector': p}).outputs['Y']
        lx = b.make('ShaderNodeSeparateXYZ', {'Vector': p}).outputs['X']
        lf = b.make('GeometryNodeSetPosition', {'Geometry': lf, 'Offset': b.xyz(0, 0, b.m('ADD', b.m('MULTIPLY', b.m('MULTIPLY', ly, ly), -droop), b.m('MULTIPLY', b.m('MULTIPLY', lx, lx), cup)))})
        if rot:
            lf = b.make('GeometryNodeTransform', {'Geometry': lf, 'Rotation': b.xyz(0, 0, rot)})
        return lf
    if shape == 'clover':
        geo = b.make('GeometryNodeJoinGeometry')
        for rot in (-0.95, 0.0, 0.95):
            tree.links.new(b.out(blade(8, 0.72, 0.9, 0.29, 0.35, 1.3, rot)), geo.inputs[0])
        reach = 0.56
    elif shape == 'broad':
        geo, reach = blade(10, 1.3, 1.25, 0.38, 0.22, 1.0), 0.76
    elif shape == 'willow':
        geo, reach = blade(10, 0.36, 2.7, 0.8, 0.22, 2.5), 1.6
    else:   # 'blade'
        geo, reach = blade(10, 0.8, 1.7, 0.5, 0.3, 1.4), 1.0
    return two_sided(b, tree, store_sway(b, geo, reach))


def rounded_petal(b, tree, depth, rb):
    """A rounded petal (was a 3-sided cone, which read as a spike): a hexagon reshaped into an oval with a soft point, base at the origin,
    `depth` long along +Z, about 0.45 x `depth` wide along Y, widest from a third to four fifths of the way. The sides and the tip turn
    toward -X, which is the flower's inside once the ring tilts it (each petal is cupped), and it is two-sided: 8 triangles (the cone had 4)."""
    hexa = b.make('GeometryNodeFillCurve', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 6, 'Radius': 1.0})}, mode='N-gons')
    sp = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')})
    c, sv = b.m('MULTIPLY', sp.outputs['X'], -1.0), sp.outputs['Y']     # c = -1 at the base point, -0.5 / 0.5 at the two side pairs, 1 at the tip
    u = b.m('POWER', b.m('MULTIPLY', b.m('ADD', c, 1.0), 0.5), 0.8)      # 0 base, 0.33 and 0.79 the side pairs, 1 tip
    hw = 0.22 * depth + 0.3 * rb
    cup = b.m('ADD', b.m('MULTIPLY', b.m('MULTIPLY', sv, sv), 0.4 * hw), b.m('MULTIPLY', b.m('MULTIPLY', u, u), 0.15 * depth))
    hexa = b.make('GeometryNodeSetPosition', {'Geometry': hexa, 'Position': b.xyz(b.m('MULTIPLY', cup, -1.0), b.m('MULTIPLY', b.m('MULTIPLY', sv, hw), b.m('ADD', 0.6, b.m('MULTIPLY', u, 0.5))), b.m('MULTIPLY', u, depth))})   # narrower near the base: a teardrop
    return two_sided(b, tree, hexa)


# Flower rings: (count, radius, tilt, depth, base radius, phase) for the outer and the inner petals, and the centre bead (radius, depth).
FLOWERS = {
    'classic': ((7, 0.045, 0.55, 0.2, 0.05, 0.0), (5, 0.03, 0.95, 0.13, 0.04, math.pi / 5), (0.04, 0.07)),
    'daisy': ((10, 0.05, 0.3, 0.18, 0.05, 0.0), (6, 0.02, 1.2, 0.08, 0.035, math.pi / 6), (0.055, 0.06)),
    'cup': ((6, 0.035, 1.0, 0.2, 0.065, 0.0), (4, 0.02, 1.25, 0.15, 0.05, math.pi / 4), (0.035, 0.07)),
    'star': ((5, 0.05, 0.42, 0.27, 0.07, 0.0), (5, 0.025, 0.8, 0.1, 0.035, math.pi / 5), (0.045, 0.07)),
}


def shade_by_angle(me, deg=80.0):
    """Smooth shading, with a sharp edge wherever two faces meet at more than `deg`: tubes of five or more sides, pods, caps and leaf blades
    read as round, while slats, petals and cap rims stay crisp. Smooth normals also let the shader taper the growing tip without tearing
    the faces apart, and Unity shares the vertices (about half as many as with flat shading)."""
    me.polygons.foreach_set('use_smooth', [True] * len(me.polygons))
    me.set_sharp_from_angle(angle=math.radians(deg))
    me.update()


def _interface(tree):
    it = tree.interface
    it.new_socket('Geometry', in_out='OUTPUT', socket_type='NodeSocketGeometry')
    it.new_socket('Geometry', in_out='INPUT', socket_type='NodeSocketGeometry')  # unused host geometry
    spec = [
        ('Seed', 'NodeSocketInt', 1, 0, 9999),
        ('Length', 'NodeSocketFloat', 11.0, 8.0, 14.0),
        ('Arc', 'NodeSocketFloat', 1.2, 0.0, 2.5),
        ('Width', 'NodeSocketFloat', 1.5, 1.2, 2.5),
        ('Thickness', 'NodeSocketFloat', 0.14, 0.06, 0.3),
        ('Curl', 'NodeSocketFloat', 0.8, 0.0, 2.0),
        ('LeafDensity', 'NodeSocketFloat', 1.0, 0.0, 2.0),
        ('Droop', 'NodeSocketFloat', 0.3, 0.0, 1.0),
    ]
    for name, st, d, lo, hi in spec:
        s = it.new_socket(name, in_out='INPUT', socket_type=st)
        s.default_value = d
        s.min_value = lo
        s.max_value = hi


def make_material():
    m = bpy.data.materials.get(MAT) or bpy.data.materials.new(MAT)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    bsdf = nt.nodes.new('ShaderNodeBsdfPrincipled')
    bsdf.inputs['Roughness'].default_value = 0.7
    attr = nt.nodes.new('ShaderNodeVertexColor')
    attr.layer_name = 'growth_t'
    sep = nt.nodes.new('ShaderNodeSeparateColor')
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.interpolation = 'CONSTANT'
    cols = [(0.0, '#2F7D4F'), (0.05, '#A1D3AA'), (0.17, '#5DB46B'), (0.5, '#9BE0A8'), (0.72, '#F2C84B'), (0.88, '#D97670'), (0.97, '#F4F8F6')]   # 0.05-0.17 light walking surface (bridge deck), 0.72-0.88 yellow flowers, 0.88-0.97 pale red mushroom caps (platform)
    el = ramp.color_ramp.elements
    el[0].position, el[1].position = cols[0][0], cols[-1][0]
    for p, _ in cols[1:-1]:
        el.new(p)
    for e, (p, h) in zip(sorted(el, key=lambda e: e.position), cols):
        e.position = p
        r, g, b = (int(h[i:i + 2], 16) / 255 for i in (1, 3, 5))
        e.color = tuple(x ** 2.2 for x in (r, g, b)) + (1.0,)
    mul = nt.nodes.new('ShaderNodeMix')
    mul.data_type = 'RGBA'
    mul.blend_type = 'MULTIPLY'
    mul.inputs[0].default_value = 0.35
    tint = nt.nodes.new('ShaderNodeMath')
    tint.operation = 'ADD'
    tint.inputs[1].default_value = 0.75
    L = nt.links.new
    L(attr.outputs['Color'], sep.inputs['Color'])
    L(sep.outputs['Green'], ramp.inputs['Fac'])
    L(sep.outputs['Blue'], tint.inputs[0])
    L(ramp.outputs['Color'], mul.inputs[6])
    L(tint.outputs[0], mul.inputs[7])  # float -> colour (grey tint)
    L(mul.outputs[2], bsdf.inputs['Base Color'])
    L(bsdf.outputs['BSDF'], out.inputs['Surface'])
    return m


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
    seed, length, arc, width, thick, curl, leafd, droop = (I[n] for n in (
        'Seed', 'Length', 'Arc', 'Width', 'Thickness', 'Curl', 'LeafDensity', 'Droop'))

    # ---- path: straight in Y, arc (Z) + lateral wobble (X) fading to 0 at both ends
    line = b.make('GeometryNodeCurvePrimitiveLine', {'End': b.xyz(0, length, 0)})
    res = b.make('GeometryNodeResampleCurve', {'Curve': line, 'Count': SEGMENTS}, mode='COUNT')
    t = b.make('GeometryNodeSplineParameter').outputs['Factor']
    s = b.m('SINE', b.m('MULTIPLY', t, math.pi))
    pos = b.make('GeometryNodeInputPosition').outputs[0]
    sw = b.make('ShaderNodeTexNoise', {'Vector': pos, 'W': b.m('MULTIPLY', seed, 3.7), 'Scale': 0.22},
                noise_dimensions='4D')
    sw2 = b.make('ShaderNodeTexNoise', {'Vector': pos, 'W': b.m('MULTIPLY', seed, 5.1), 'Scale': 0.5},
                 noise_dimensions='4D')
    lat = b.m('MULTIPLY', b.m('MULTIPLY', b.m('SUBTRACT', sw.outputs['Fac'], 0.5), 2.0), b.m('MULTIPLY', curl, s))
    lift = b.m('ADD', b.m('SUBTRACT', b.m('MULTIPLY', arc, s), b.m('MULTIPLY', droop, b.m('MULTIPLY', t, t))),
               b.m('MULTIPLY', b.m('SUBTRACT', sw2.outputs['Fac'], 0.5), b.m('MULTIPLY', 0.3, s)))
    moved = b.make('GeometryNodeSetPosition', {'Geometry': res, 'Offset': b.xyz(lat, 0, lift)})
    base = b.make('GeometryNodeSetCurveNormal', {'Curve': moved}, mode='Z_UP')
    # the same path, sampled finely (the offsets are fields of the line's position and parameter, so both curves coincide)
    res_f = b.make('GeometryNodeResampleCurve', {'Curve': line, 'Count': b.m('MAXIMUM', b.m('ROUND', b.m('DIVIDE', length, FINE_STEP)), SEGMENTS)}, mode='COUNT')
    base_f = b.make('GeometryNodeSetCurveNormal', {'Curve': b.make('GeometryNodeSetPosition', {'Geometry': res_f, 'Offset': b.xyz(lat, 0, lift)})}, mode='Z_UP')

    tan = b.make('GeometryNodeInputTangent').outputs[0]
    nor = b.make('GeometryNodeInputNormal').outputs[0] if False else b.xyz(0, 0, 1)
    side = b.vm('NORMALIZE', b.vm('CROSS_PRODUCT', tan, nor))      # sideways (right-hand)
    up = b.vm('NORMALIZE', b.vm('CROSS_PRODUCT', side, tan))       # up, perpendicular to the path

    def store_part(geo, value, domain='POINT'):
        return b.make('GeometryNodeStoreNamedAttribute', {'Geometry': geo, 'Name': 'part', 'Value': value},
                      data_type='FLOAT', domain=domain)

    def tube(curve, radius, res=6):
        return b.make('GeometryNodeCurveToMesh', {'Curve': curve, 'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': res, 'Radius': radius}),
                                                  'Fill Caps': True})   # capped: an open end shows the inside as a hole

    def along(curve, offs):
        return b.make('GeometryNodeSetPosition', {'Geometry': curve, 'Offset': offs})

    def on_path(spacing, geo, rot_seed, yaw, part, mn=4.0):
        pts = b.make('GeometryNodeCurveToPoints', {'Curve': base, 'Count': b.m('MAXIMUM', b.m('ROUND', b.m('DIVIDE', length, spacing)), mn)}, mode='COUNT')
        rot = b.make('FunctionNodeRandomValue', {'Min': (0, 0, -yaw), 'Max': (0, 0, yaw), 'Seed': b.m('ADD', seed, rot_seed)}, data_type='FLOAT_VECTOR')
        ins = b.make('GeometryNodeInstanceOnPoints', {'Points': pts.outputs['Points'], 'Instance': geo, 'Rotation': b.en(rot)})
        return ins.outputs[0] if part is None else store_part(ins, part, 'INSTANCE').outputs[0]   # None: the instance stores its own parts

    # ---- deck (no solid slab; the collision proxies are added at bake time from the part .1 vines, whose centre sits 0.13 m under the path)
    parts = []
    if style['deck'] == 'woven':
        ph_d = b.m('MULTIPLY', t, b.m('MULTIPLY', length, 1.5))   # slow braid
        n_str = 3   # user request: one fewer main vine (was 4)
        for k in range(n_str):
            lat0 = (k / (n_str - 1) - 0.5) * 0.78                  # fraction of the width
            ang = b.m('ADD', ph_d, k * 1.9)
            offs = b.vm('ADD', b.vm('SCALE', side, b.m('ADD', b.m('MULTIPLY', width, lat0), b.m('MULTIPLY', b.m('SINE', ang), 0.1))),
                        b.vm('SCALE', up, b.m('ADD', -0.13, b.m('MULTIPLY', b.m('COSINE', ang), 0.045))))
            parts.append(store_part(tube(along(base, offs), 0.15), 0.1).outputs[0])   # walking surface: light (art bible: walkable light against the drop)
        # two thin vines that zig-zag across the whole width, weaving over and under the strands
        for k in (0.0, math.pi):
            ang = b.m('ADD', b.m('MULTIPLY', t, b.m('MULTIPLY', length, 2.2)), k)
            offs = b.vm('ADD', b.vm('SCALE', side, b.m('MULTIPLY', b.m('MULTIPLY', width, 0.5), b.m('SINE', ang))),
                        b.vm('SCALE', up, b.m('ADD', -0.06, b.m('MULTIPLY', b.m('COSINE', b.m('MULTIPLY', ang, 2.0)), 0.07))))
            parts.append(store_part(tube(along(base_f, offs), 0.09), 0.34).outputs[0])   # six sides: smooth-shaded it reads as a round vine
        # woven slats across the deck (vine bundles), every ~0.45 m, just above the path; walking surface too, but not the collider centreline
        parts.append(on_path(0.45, b.make('GeometryNodeMeshCube', {'Size': b.xyz(b.m('MULTIPLY', width, 0.98), 0.16, 0.05)}), 41, 0.18, 0.12))
    elif style['deck'] == 'leafwalk':
        # one thick spine vine under the middle, two thin vines winding round it
        parts.append(store_part(tube(along(base, b.vm('SCALE', up, -0.15)), 0.14, 7), 0.1).outputs[0])
        for k in (0.0, math.pi):
            ang = b.m('ADD', b.m('MULTIPLY', t, b.m('MULTIPLY', length, 3.0)), k)
            offs = b.vm('ADD', b.vm('SCALE', side, b.m('MULTIPLY', b.m('COSINE', ang), 0.17)), b.vm('SCALE', up, b.m('ADD', -0.15, b.m('MULTIPLY', b.m('SINE', ang), 0.17))))
            parts.append(store_part(tube(along(base_f, offs), 0.05, 5), 0.34).outputs[0])
        # the walkway: big round leaf pads laid across the spine, overlapping like scales (each tilted up a little at its far end), a midrib ridge
        pad = b.make('GeometryNodeFillCurve', {'Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 14, 'Radius': 1.0})}, mode='N-gons')
        pad = b.make('GeometryNodeSubdivideMesh', {'Mesh': pad, 'Level': 1})
        pq = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')})
        qx, qy = pq.outputs['X'], pq.outputs['Y']
        hw = b.m('MULTIPLY', width, 0.56)
        pz = b.m('ADD', b.m('MULTIPLY', b.m('MULTIPLY', qx, qx), 0.09), b.m('MULTIPLY', b.m('ADD', qy, 1.0), 0.035))   # cupped sides, far end lifted
        pz = b.m('SUBTRACT', pz, b.m('MULTIPLY', 0.03, b.m('MAXIMUM', b.m('SUBTRACT', 1.0, b.m('MULTIPLY', b.m('ABSOLUTE', qx), 9.0)), 0.0)))   # the midrib groove
        pad = b.make('GeometryNodeSetPosition', {'Geometry': pad, 'Position': b.xyz(b.m('MULTIPLY', qx, hw), b.m('MULTIPLY', qy, 0.5), b.m('SUBTRACT', pz, 0.02))})
        parts.append(on_path(0.62, two_sided(b, tree, pad), 43, 0.22, 0.12))
        # two vines run along the pad edges, threading over and under the pads, so the walkway reads as leaves tied onto vines
        for sgn in (-1.0, 1.0):
            yy = b.m('MULTIPLY', t, length)
            weave = b.m('MULTIPLY', b.m('SINE', b.m('ADD', b.m('MULTIPLY', yy, math.pi / 0.62), 0.0 if sgn < 0 else math.pi / 2)), 0.05)
            offs = b.vm('ADD', b.vm('SCALE', side, b.m('MULTIPLY', width, 0.47 * sgn)), b.vm('SCALE', up, b.m('ADD', 0.0, weave)))
            parts.append(store_part(tube(along(base_f, offs), 0.045, 4), 0.34).outputs[0])
    else:   # 'rungs'
        for sgn in (-1.0, 1.0):
            ang = b.m('ADD', b.m('MULTIPLY', t, b.m('MULTIPLY', length, 1.2)), 0.0 if sgn < 0 else 2.0)
            offs = b.vm('ADD', b.vm('SCALE', side, b.m('ADD', b.m('MULTIPLY', width, 0.42 * sgn), b.m('MULTIPLY', b.m('SINE', ang), 0.05))),
                        b.vm('SCALE', up, b.m('ADD', -0.13, b.m('MULTIPLY', b.m('COSINE', ang), 0.03))))
            parts.append(store_part(tube(along(base, offs), 0.12, 7), 0.1).outputs[0])
            # a thin vine spiralling round each side vine binds the rungs on
            ang2 = b.m('MULTIPLY', t, b.m('MULTIPLY', length, 4.5))
            offs2 = b.vm('ADD', offs, b.vm('ADD', b.vm('SCALE', side, b.m('MULTIPLY', b.m('COSINE', ang2), 0.14)), b.vm('SCALE', up, b.m('MULTIPLY', b.m('SINE', ang2), 0.14))))
            parts.append(store_part(tube(along(base_f, offs2), 0.035, 3), 0.34).outputs[0])
        # vine rungs every 0.36 m (light walking surface): a wavy vine slung across between the side vines, thinner at its ends,
        # with a thin strand twisting round it (user request: the bridges keep the vine look, no straight poles)
        rl = b.make('GeometryNodeCurvePrimitiveLine', {'Start': b.xyz(b.m('MULTIPLY', width, -0.47), 0, 0), 'End': b.xyz(b.m('MULTIPLY', width, 0.47), 0, 0)})
        rl = b.make('GeometryNodeResampleCurve', {'Curve': rl, 'Count': 8}, mode='COUNT')
        ru = b.m('SUBTRACT', b.m('MULTIPLY', b.make('GeometryNodeSplineParameter').outputs['Factor'], 2.0), 1.0)   # -1 .. 1 across
        rc = b.make('GeometryNodeSetPosition', {'Geometry': rl, 'Offset': b.xyz(0, b.m('MULTIPLY', b.m('SINE', b.m('MULTIPLY', ru, 4.0)), 0.035),
                                                                                      b.m('SUBTRACT', b.m('MULTIPLY', b.m('MULTIPLY', ru, ru), 0.07), 0.1))})
        rmain = b.make('GeometryNodeCurveToMesh', {'Curve': rc, 'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 5, 'Radius': 0.065}),
                                                   'Scale': b.m('SUBTRACT', 1.0, b.m('MULTIPLY', b.m('ABSOLUTE', ru), 0.35)), 'Fill Caps': True})
        rmain = store_part(rmain, 0.12)
        ru2 = b.m('SUBTRACT', b.m('MULTIPLY', b.make('GeometryNodeSplineParameter').outputs['Factor'], 2.0), 1.0)
        rw = b.m('MULTIPLY', ru2, 9.0)
        rs2 = b.make('GeometryNodeSetPosition', {'Geometry': b.make('GeometryNodeResampleCurve', {'Curve': rc, 'Count': 14}, mode='COUNT'),
                                                 'Offset': b.xyz(0, b.m('MULTIPLY', b.m('COSINE', rw), 0.07), b.m('MULTIPLY', b.m('SINE', rw), 0.07))})
        rstr = store_part(tube(rs2, 0.022, 3), 0.34)
        rj = b.make('GeometryNodeJoinGeometry')
        tree.links.new(rmain.outputs[0], rj.inputs[0])
        tree.links.new(rstr.outputs[0], rj.inputs[0])
        parts.append(on_path(0.4, rj, 47, 0.1, None))

    # ---- rails, both sides (`rails`: the curves leaves and flowers grow on)
    rails = []
    for sgn in (-1.0, 1.0):
        edge = b.vm('SCALE', side, b.m('MULTIPLY', width, 0.5 * sgn))
        if style['rail'] == 'hand':
            hr = along(base, b.vm('ADD', edge, b.vm('SCALE', up, 0.85)))
            rails.append(hr)
            parts.append(store_part(tube(hr, 0.045, 5), 0.34).outputs[0])
            ph = b.m('MULTIPLY', t, b.m('MULTIPLY', length, 2.6))  # braid phase (tighter twist: reads as woven vines)
            for k in (0.0, math.pi):   # two twisting strands at the deck edge
                ang = b.m('ADD', ph, k)
                wob = b.vm('ADD', b.vm('SCALE', side, b.m('MULTIPLY', b.m('COSINE', ang), 0.15)), b.vm('SCALE', up, b.m('MULTIPLY', b.m('SINE', ang), 0.15)))
                parts.append(store_part(tube(along(base_f, b.vm('ADD', edge, wob)), 0.075), 0.34).outputs[0])
        elif style['rail'] == 'loops':
            # garland: the rail touches 0.95 m at each post and sags to 0.5 m between them
            yy = b.m('MULTIPLY', t, length)
            sag = b.m('ABSOLUTE', b.m('SINE', b.m('MULTIPLY', yy, math.pi / GARLAND)))
            hr = along(base_f, b.vm('ADD', edge, b.vm('SCALE', up, b.m('SUBTRACT', 0.95, b.m('MULTIPLY', sag, 0.45)))))
            rails.append(hr)
            parts.append(store_part(tube(hr, 0.05), 0.34).outputs[0])
            parts.append(store_part(tube(along(base, b.vm('ADD', edge, b.vm('SCALE', up, -0.1))), 0.07), 0.34).outputs[0])   # edge vine
            # posts: vine shoots rising from the edge vine, thinning upward and ending in a small curl over the rail
            sl = b.make('GeometryNodeResampleCurve', {'Curve': b.make('GeometryNodeCurvePrimitiveLine', {'Start': (0, 0, -0.15), 'End': (0, 0, 1.0)}), 'Count': 8}, mode='COUNT')
            sf = b.make('GeometryNodeSplineParameter').outputs['Factor']
            sl = b.make('GeometryNodeSetPosition', {'Geometry': sl, 'Offset': b.xyz(b.m('MULTIPLY', b.m('MULTIPLY', sf, sf), 0.08 * sgn), 0, 0)})
            post = b.make('GeometryNodeCurveToMesh', {'Curve': sl, 'Profile Curve': b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 5, 'Radius': 0.065}),
                                                      'Scale': b.m('SUBTRACT', 1.0, b.m('MULTIPLY', sf, 0.5)), 'Fill Caps': True})
            curl = b.make('GeometryNodeCurveSpiral', {'Resolution': 7, 'Rotations': 1.6, 'Start Radius': 0.13, 'End Radius': 0.03, 'Height': 0.0})
            curl = b.make('GeometryNodeTransform', {'Geometry': tube(curl, 0.025, 3), 'Rotation': (math.pi / 2, 0, 0), 'Translation': (0.08 * sgn - 0.13, 0, 1.0)})
            pj = b.make('GeometryNodeJoinGeometry')
            tree.links.new(post.outputs[0], pj.inputs[0])
            tree.links.new(curl.outputs[0], pj.inputs[0])
            ppts = b.make('GeometryNodeCurveToPoints', {'Curve': along(base, edge), 'Count': b.m('ADD', b.m('ROUND', b.m('DIVIDE', length, GARLAND)), 1.0)}, mode='COUNT')
            parts.append(store_part(b.make('GeometryNodeInstanceOnPoints', {'Points': ppts.outputs['Points'], 'Instance': pj}), 0.34, 'INSTANCE').outputs[0])
        else:   # 'spirals'
            ev = along(base, b.vm('ADD', b.vm('SCALE', side, b.m('MULTIPLY', width, 0.5 * sgn)), b.vm('SCALE', up, -0.08)))
            rails.append(ev)
            parts.append(store_part(tube(ev, 0.08, 6), 0.34).outputs[0])
            # tall curling tendrils standing up from the edge vine, every ~1.6 m, leaning outward
            sp = b.make('GeometryNodeCurveSpiral', {'Resolution': 7, 'Rotations': 2.4, 'Start Radius': 0.03, 'End Radius': 0.2, 'Height': 0.3})
            stem = b.make('GeometryNodeCurvePrimitiveLine', {'Start': (0, 0, 0), 'End': (0, 0, 0.7)})
            spm = b.make('GeometryNodeTransform', {'Geometry': tube(sp, 0.022, 3), 'Translation': (0.2, 0, 0.7)})
            tj = b.make('GeometryNodeJoinGeometry')
            tree.links.new(tube(stem, 0.035, 4).outputs[0], tj.inputs[0])
            tree.links.new(spm.outputs[0], tj.inputs[0])
            tpts = b.make('GeometryNodeCurveToPoints', {'Curve': ev, 'Count': b.m('MAXIMUM', b.m('ROUND', b.m('DIVIDE', length, 1.6)), 3.0)}, mode='COUNT')
            trot = b.make('FunctionNodeRandomValue', {'Min': (-0.25, 0.15 * sgn, -0.8), 'Max': (0.25, 0.45 * sgn, 0.8), 'Seed': b.m('ADD', seed, 61 + int(sgn))}, data_type='FLOAT_VECTOR')
            tsc = b.en(b.make('FunctionNodeRandomValue', {'Min': 0.8, 'Max': 1.25, 'Seed': b.m('ADD', seed, 63 + int(sgn))}, data_type='FLOAT'))
            parts.append(store_part(b.make('GeometryNodeInstanceOnPoints', {'Points': tpts.outputs['Points'], 'Instance': tj, 'Rotation': b.en(trot), 'Scale': b.xyz(tsc, tsc, tsc)}), 0.34, 'INSTANCE').outputs[0])

    # ---- leaves and blossoms scattered on the handrails
    leaf_n = b.m('MAXIMUM', b.m('ROUND', b.m('MULTIPLY', length, b.m('MULTIPLY', leafd, 1.3))), 0.0)
    flw_n = b.m('MAXIMUM', b.m('ROUND', b.m('MULTIPLY', length, b.m('MULTIPLY', leafd, 0.3))), 2.0)
    leaf_geo = leaf_shape(b, tree, style['leaf'])   # T67 blade, or this variant's own leaf shape
    o_spec, i_spec, c_spec = FLOWERS[style['flower']]

    def flower(outer_part, inner_part, centre_part):
        # T40: two rings of flattened, cupped petals (inner ring turned half a step) round a glowing bead; `part` is stored per vertex
        # so the outer petals, inner petals and centre can differ (shader PlantGrow: .995 glow centre, .985 white petals, .975 mist-blue petals; 1.0 stays plain white)
        def ring(count, radius, tilt, depth, rb, phase, part):
            fi = b.make('GeometryNodeInputIndex').outputs[0]
            ang = b.m('ADD', b.m('MULTIPLY', fi, 2 * math.pi / count), phase)
            fpts = b.make('GeometryNodeMeshToPoints', {'Mesh': b.make('GeometryNodeMeshLine', {'Count': count})}, mode='VERTICES')
            fpos = b.make('GeometryNodeSetPosition', {'Geometry': fpts, 'Position': b.xyz(b.m('MULTIPLY', b.m('COSINE', ang), radius), b.m('MULTIPLY', b.m('SINE', ang), radius), 0)})
            petal = rounded_petal(b, tree, depth, rb)
            pet = b.make('GeometryNodeInstanceOnPoints', {'Points': fpos, 'Instance': petal, 'Rotation': b.xyz(0, math.pi / 2 - tilt, ang)})
            pet = b.make('GeometryNodeRealizeInstances', {'Geometry': pet})
            return b.make('GeometryNodeStoreNamedAttribute', {'Geometry': pet, 'Name': 'part', 'Value': part}, data_type='FLOAT', domain='POINT')
        outer = ring(*o_spec, outer_part)
        inner = ring(*i_spec, inner_part)
        cen = b.make('GeometryNodeMeshCone', {'Vertices': 4, 'Radius Top': 0.0, 'Radius Bottom': c_spec[0], 'Depth': c_spec[1]})
        cen = b.make('GeometryNodeTransform', {'Geometry': cen, 'Translation': (0, 0, 0.03)})
        cen = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': cen, 'Name': 'part', 'Value': centre_part}, data_type='FLOAT', domain='POINT')
        fj = b.make('GeometryNodeJoinGeometry')
        tree.links.new(outer.outputs[0], fj.inputs[0])
        tree.links.new(inner.outputs[0], fj.inputs[0])
        tree.links.new(cen.outputs[0], fj.inputs[0])
        return store_sway(b, fj, 0.26)   # petal tips flutter, the centre stays on its stem
    flower_white = flower(0.985, 0.975, 0.995)    # white petals, mist-blue inner petals, glowing centre
    flower_yellow = flower(0.8, 0.82, 0.995)   # yellow petals, glowing centre
    inst = []
    for i, hr in enumerate(rails):
        for kind, cnt, geo, pid, smin, smax, sd in (('leaf', leaf_n, leaf_geo, 0.67, 0.6, 1.4, 11),
                                                  ('flw_w', flw_n, flower_white, None, 1.26, 1.82, 23),
                                                  ('flw_y', flw_n, flower_yellow, None, 1.26, 1.82, 37)):   # user request: flowers 30% smaller (were 1.8-2.6)
            rail = hr if pid is not None else b.make('GeometryNodeTrimCurve', {'Curve': hr, 'Start': FLOWER_START_CLEAR, 'End': 1000.0}, mode='LENGTH')   # flowers: the same count, spread past the start
            pts = b.make('GeometryNodeCurveToPoints', {'Curve': rail, 'Count': cnt}, mode='COUNT')
            tilt = 0.7 if pid is not None else 0.25     # leaves tumble, flowers stay mostly upright-facing
            hang = -math.pi / 2 if (pid is not None and style['rail'] == 'spirals') else 0.0   # 'spirals': the leaves hang under the deck edge, a curtain
            if hang:
                tilt = 0.35
            rv = b.make('FunctionNodeRandomValue', {'Min': (hang - tilt, -tilt, 0.0), 'Max': (hang + tilt, tilt, 6.28),
                                                    'Seed': b.m('ADD', seed, sd + i)}, data_type='FLOAT_VECTOR')
            rs = b.make('FunctionNodeRandomValue', {'Min': smin, 'Max': smax, 'Seed': b.m('ADD', seed, sd + 5 + i)},
                        data_type='FLOAT')
            scl, sel = b.en(rs), True
            if pid is not None:
                # user request: fewer, smaller leaves mid-span (walking area); full size toward the ends
                ypos = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Y']
                edge = b.m('MINIMUM', b.m('MULTIPLY', b.m('ABSOLUTE', b.m('SUBTRACT', b.m('MULTIPLY', b.m('DIVIDE', ypos, length), 2.0), 1.0)), 1.6), 1.0)
                scl = b.m('MULTIPLY', scl, b.m('ADD', 0.35, b.m('MULTIPLY', edge, 0.55)))
                keep = b.en(b.make('FunctionNodeRandomValue', {'Min': 0.0, 'Max': 1.0, 'Seed': b.m('ADD', seed, sd + 91 + i)}, data_type='FLOAT'))
                sel = b.m('LESS_THAN', b.m('MULTIPLY', keep, b.m('SUBTRACT', 1.5, edge)), 0.38)   # mid-span keeps only a few leaves
            ip = b.make('GeometryNodeInstanceOnPoints', {'Points': pts.outputs['Points'], 'Instance': geo,
                                                         'Rotation': b.en(rv), 'Scale': b.xyz(scl, scl, scl)})
            if pid is not None:
                tree.links.new(sel, ip.inputs['Selection'])
                ip = store_part(ip, pid, 'INSTANCE')
                ip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ip, 'Name': 'lf', 'Value': 1.0}, data_type='FLOAT', domain='INSTANCE')   # unrolls from its root
                ip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ip, 'Name': 'fpiv', 'Value': b.make('GeometryNodeInputPosition').outputs[0]},
                            data_type='FLOAT_VECTOR', domain='INSTANCE')
            else:   # flowers: remember the centre, so the shader opens each one round it once the growth front has passed (A, UV maps)
                ip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ip, 'Name': 'fl', 'Value': 1.0}, data_type='FLOAT', domain='INSTANCE')
                ip = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': ip, 'Name': 'fpiv', 'Value': b.make('GeometryNodeInputPosition').outputs[0]},
                            data_type='FLOAT_VECTOR', domain='INSTANCE')
            parts.append(ip.outputs[0])

    # ---- user request: the sprout (growth 0.08) reads as two small vines heading in the bridge direction. They sit in the first 0.9 m
    # (growth_t R <= 0.075) and are flagged `spr`; the rest of the bridge starts revealing only after the sprout (R remapped below).
    for side in (-1.0, 1.0):
        vl = b.make('GeometryNodeCurvePrimitiveLine', {'End': b.xyz(0, SPROUT_LEN, 0)})
        vr = b.make('GeometryNodeResampleCurve', {'Curve': vl, 'Count': 24}, mode='COUNT')
        vt = b.make('GeometryNodeSplineParameter').outputs['Factor']
        vx = b.m('MULTIPLY', b.m('ADD', 0.4, b.m('MULTIPLY', 0.22, b.m('SINE', b.m('MULTIPLY', vt, 5.0)))), side)
        vz = b.m('ADD', 0.12, b.m('MULTIPLY', 0.8, b.m('POWER', vt, 1.6)))
        vm = b.make('GeometryNodeSetPosition', {'Geometry': vr, 'Offset': b.xyz(vx, 0, vz)})
        vprof = b.make('GeometryNodeCurvePrimitiveCircle', {'Resolution': 6, 'Radius': 1.0})
        vmesh = b.make('GeometryNodeCurveToMesh', {'Curve': vm, 'Profile Curve': vprof, 'Scale': b.m('MULTIPLY', 0.075, b.m('SUBTRACT', 1.0, b.m('MULTIPLY', vt, 0.55))), 'Fill Caps': True})
        sv = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': store_part(vmesh, 0.34), 'Name': 'spr', 'Value': 1.0}, data_type='FLOAT', domain='POINT')
        parts.append(sv.outputs[0])
        lpts = b.make('GeometryNodeCurveToPoints', {'Curve': vm, 'Count': 5}, mode='COUNT')
        lrot = b.make('FunctionNodeRandomValue', {'Min': (-0.3, -0.3, 0.0), 'Max': (0.3, 0.3, 6.28), 'Seed': b.m('ADD', seed, 400 + int(side))}, data_type='FLOAT_VECTOR')
        lins = b.make('GeometryNodeInstanceOnPoints', {'Points': lpts.outputs['Points'], 'Instance': leaf_geo, 'Rotation': b.en(lrot), 'Scale': b.xyz(0.75, 0.75, 0.75)})
        lins = store_part(lins, 0.67, 'INSTANCE')
        lsv = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': lins, 'Name': 'spr', 'Value': 1.0}, data_type='FLOAT', domain='INSTANCE')
        parts.append(lsv.outputs[0])

    join = b.make('GeometryNodeJoinGeometry')
    for p in parts:
        tree.links.new(p, join.inputs[0])
    real = b.make('GeometryNodeRealizeInstances', {'Geometry': join})
    # ---- growth_t vertex colour: R = y / Length, G = part, B = sway weight, A = flower opening (1 = not a flower)
    py = b.make('ShaderNodeSeparateXYZ', {'Vector': b.make('GeometryNodeInputPosition')}).outputs['Y']
    tt0 = b.m('DIVIDE', py, length, clamp=True)
    tts = b.m('MULTIPLY', b.m('DIVIDE', py, SPROUT_LEN, clamp=True), 0.075)   # sprout vines: R spans 0..0.075 over their own length
    spr = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'spr'}).outputs['Attribute']
    tt = b.m('ADD', b.m('MULTIPLY', b.m('ADD', 0.085, b.m('MULTIPLY', tt0, 0.915)), b.m('SUBTRACT', 1.0, spr)), b.m('MULTIPLY', tts, spr))   # sprout vines have their own R range, the bridge starts after them
    part = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'part'}).outputs['Attribute']
    swayw = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'swayw'}).outputs['Attribute']
    fl = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'fl'}).outputs['Attribute']
    fpiv = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT_VECTOR', inputs={'Name': 'fpiv'}).outputs['Attribute']
    fsep = b.make('ShaderNodeSeparateXYZ', {'Vector': fpiv})
    fopen = b.m('MINIMUM', b.m('ADD', 0.085, b.m('MULTIPLY', b.m('DIVIDE', fsep.outputs['Y'], length, clamp=True), 0.915)), FLOWER_OPEN_MAX)
    alpha = b.m('ADD', b.m('MULTIPLY', fopen, fl), b.m('SUBTRACT', 1.0, fl))
    lf = b.make('GeometryNodeInputNamedAttribute', data_type='FLOAT', inputs={'Name': 'lf'}).outputs['Attribute']
    lroot = b.m('ADD', 0.085, b.m('MULTIPLY', b.m('DIVIDE', fsep.outputs['Y'], length, clamp=True), 0.915))
    lflag = b.m('MULTIPLY', lf, b.m('ADD', 1.0, lroot))   # leaves: 1 + the growth_t of the root, else 0
    col = b.make('FunctionNodeCombineColor', {'Red': tt, 'Green': part, 'Blue': swayw, 'Alpha': alpha}, mode='RGB')
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': real, 'Name': 'growth_t', 'Value': col},
                data_type='FLOAT_COLOR', domain='POINT')
    # flower centres and leaf roots as two UV maps (FBX carries UVs, not custom attributes): Unity object space = Blender (x, z, y)
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': st, 'Name': 'UVMap', 'Value': b.xyz(fsep.outputs['X'], fsep.outputs['Z'], 0)},
                data_type='FLOAT2', domain='CORNER')
    st = b.make('GeometryNodeStoreNamedAttribute', {'Geometry': st, 'Name': 'UVPivotY', 'Value': b.xyz(fsep.outputs['Y'], lflag, 0)},
                data_type='FLOAT2', domain='CORNER')
    mat = b.make('GeometryNodeSetMaterial', {'Geometry': st, 'Material': make_material()})
    tree.links.new(mat.outputs[0], go.inputs[0])
    return tree


# ---------------------------------------------------------------- variants
# Length, Arc, Width, Curl, LeafDensity, Droop per variant (every bridge is stretched and tilted to its gap in Unity, so the length only sets
# how dense the slats / pads / rungs and the foliage are along it)
VARIANTS = {
    1: (11.0, 1.5, 1.6, 0.8, 0.9, 0.1),
    2: (11.0, 1.2, 1.7, 0.5, 0.6, 0.05),
    3: (11.0, 1.7, 1.5, 1.2, 0.8, 0.15),
}


def variant_params(n):
    length, arc, width, curl, leafd, droop = VARIANTS[n]
    return dict(Seed=n * 17 + 3, Length=length, Arc=arc, Width=width, Thickness=0.14, Curl=curl, LeafDensity=leafd, Droop=droop)


def _modifier_obj(name, params):
    me = bpy.data.meshes.new(name + '_src')
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    for k, v in params.items():
        bpy.data.node_groups[GROUP].interface.items_tree[k].default_value = v
    md = ob.modifiers.new('GN_Plant_Bridge', 'NODES')
    md.node_group = bpy.data.node_groups[GROUP]
    # Blender 5.2 does not allow writing modifier inputs by key from Python: use the group's interface defaults
    # (a fresh modifier starts from them), so params must be set before the modifier is created.
    return ob


def _clear(name):
    coll = bpy.data.collections.get(name)
    if coll:
        for o in list(coll.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.collections.remove(coll)


def bake_variant(n, offset_x=0.0):
    name = 'Plant_Bridge_%02d' % n
    nn = '%02d' % n
    _clear(name)
    p = variant_params(n)
    build_group(STYLES[(n - 1) % len(STYLES) + 1])   # the group is rebuilt per variant: leaf and flower shapes are baked into it
    tmp = _modifier_obj('tmp_' + name, p)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = tmp.evaluated_get(dg)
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
    closed = [f for f in bm.faces if all(len(e.link_faces) == 2 for e in f.edges)]  # skip the leaf cards (front and back are separate faces)
    bmesh.ops.recalc_face_normals(bm, faces=closed)
    bm.to_mesh(me)
    bm.free()
    me.materials.clear()
    me.materials.append(bpy.data.materials[MAT])  # contract: one material slot
    shade_by_angle(me)
    # deck centreline from the deck strands (part id .1 in G; the slats are .12 and stay out, so the colliders sit where they always did)
    ca = me.color_attributes['growth_t']
    deck = [(v.co.copy(), ca.data[i].color[0]) for i, v in enumerate(me.vertices) if abs(ca.data[i].color[1] - 0.1) < 0.005]
    nseg = max(6, int(p['Length'] / 1.4))
    bins = [[] for _ in range(nseg + 1)]
    for co, tt in deck:
        bins[min(nseg, int(round(tt * nseg)))].append(co)
    centres = []
    for bn in bins:
        if bn:
            c = sum(bn, mathutils.Vector()) / len(bn)
            centres.append(c)
    mk = lambda nm, loc: _empty(nm, loc, main, coll)
    mk('Anchor_%s@B' % nn, mathutils.Vector((0, 0, 0)))
    mk('Tip_%s@B' % nn, centres[-1])
    mk('Land_%s@B' % nn, centres[-1] + mathutils.Vector((0, 0.8, 0.0)))
    for i in range(len(centres) - 1):
        a, c = centres[i], centres[i + 1]
        d = c - a
        mid = (a + c) / 2
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        for v in bm.verts:
            v.co.x *= p['Width']
            v.co.y *= d.length * 1.08
            v.co.z *= 0.3
            v.co.z -= 0.08
        cm = bpy.data.meshes.new('COL_%s_%d@B' % (nn, i))
        bm.to_mesh(cm)
        bm.free()
        co = bpy.data.objects.new('COL_%s_%d@B' % (nn, i), cm)
        coll.objects.link(co)
        co.parent = main
        co.matrix_parent_inverse = main.matrix_world.inverted()
        co.matrix_world = main.matrix_world @ mathutils.Matrix.Translation(mid) @ d.to_track_quat('Y', 'Z').to_matrix().to_4x4()
        co.display_type = 'WIRE'
        co.hide_render = True  # wire display still renders solid
    main['kind'] = 'Bridge'
    main['params'] = str({k: round(v, 3) for k, v in p.items()})
    main['style'] = str(STYLES[(n - 1) % len(STYLES) + 1])
    return main


def _empty(name, loc, parent, coll):
    e = bpy.data.objects.new(name, None)
    e.empty_display_type = 'ARROWS'
    e.empty_display_size = 0.4
    e.location = loc
    coll.objects.link(e)
    e.parent = parent
    return e


def build_all(count=3, save=True):
    for o in list(bpy.data.objects):
        if o.name in ('Cube',):
            bpy.data.objects.remove(o, do_unlink=True)
    for n in range(count + 1, 7):
        _clear('Plant_Bridge_%02d' % n)   # 2026-11-27: six variants became three
    mains = [bake_variant(i + 1, offset_x=i * 5.0) for i in range(count)]
    # editable procedural source, kept for the demo (hidden from export collections)
    old = bpy.data.objects.get('GN_Bridge_Source')
    if old:
        bpy.data.objects.remove(old, do_unlink=True)
    build_group(STYLES[1])
    src = _modifier_obj('GN_Bridge_Source', variant_params(1))
    src.location = (-6, 0, 0)
    if save:
        bpy.ops.wm.save_as_mainfile(filepath='/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/plants.blend')
    return [m.name for m in mains]
