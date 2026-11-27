// T01: shared plant-growth shader (URP). Used by material M_PlantGrow.
//
// Contract (AGENTS.md 5.3): vertex colour R = growth_t (0 at the base -> 1 at the tip), G = part id, B = sway weight (0 at a leaf's or
// petal's root -> 1 at its tip, 0 on everything that must stay on its colliders), A = flower opening (1 = not a flower; below 1 = the
// growth_t of the flower's centre, which UV0.xy + UV1.x hold in object space: bridges only). A leaf that unfurls keeps its root in the
// same UVs and 1 + the root's growth_t in UV1.y (0 on everything else).
//   * Geometry with growth_t >  _Growth is clipped away (hidden). The edge is ragged: it wanders by up to _FrontNoise of growth_t
//     (object-space noise), so the plant creeps in like living tissue instead of being sliced by a plane (leaves and flowers keep a clean
//     whole reveal; none at the sprout and over the last 8%, so a sprout and a grown plant look as before).
//   * Within _TaperLength of the growth front the surface is pulled inward along its normals,
//     so the growing tip scales in as a tapered point instead of a hard cut.
//   * A thin glowing band marks the front while growing.
//   * Two-tone gradient (_BaseColor -> _TipColor) driven by growth_t, soft toon lighting, rim light.
//   * With part ids on (_PartColors): leaves and petals sway a few centimetres at the tip, scaled by the sway weight (_Sway; decks, vines,
//     steps, caps and bowls have weight 0, so the look stays on its colliders), and the glowing flower centres pulse (_GlowPulse).
//   * Flowers appear whole as a closed bud when the growth front reaches their centre and spring open over _BloomWindow of growth.
//   * Leaves appear whole, rolled up small against their root, when the growth front reaches the root and unroll over _UnfurlWindow.
//   * Glyph veins (needs part ids): thin glowing veins and small diamond glyph marks on the stalks and vines (and the leaves with
//     _GlyphLeaves) carry the old civilisation's magic: faint at rest, a pulse runs from the root to the tip every few seconds, and the
//     veins flush bright just behind the growth front.
// Hand-written HLSL instead of Shader Graph so it is reviewable as text and diffs cleanly.
// Per-instance growth: set _Growth with a MaterialPropertyBlock (see GrowSweep.cs) or on a material instance.
Shader "PlantGame/PlantGrow"
{
    Properties
    {
        [MainColor] _BaseColor ("Base Color (leaf green)", Color) = (0.365, 0.706, 0.420, 1)
        _TipColor ("Tip Color (cloud white)", Color) = (0.957, 0.973, 0.965, 1)
        _ShadeColor ("Shade Color (moss)", Color) = (0.184, 0.490, 0.310, 1)
        _RimColor ("Rim Color (glow cyan)", Color) = (0.486, 0.949, 0.902, 1)
        _FlowerColor ("Flower Color (yellow flowers: part id ~0.8)", Color) = (0.949, 0.784, 0.294, 1)
        _CapColor ("Cap Color (mushroom red, caps: part id ~0.92)", Color) = (0.839, 0.271, 0.239, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 3
        _RimStrength ("Rim Strength", Range(0, 2)) = 0.6
        _GradientStart ("Gradient Start (growth_t)", Range(0, 1)) = 0.35
        _GradientEnd ("Gradient End (growth_t)", Range(0, 1)) = 1.0
        _Growth ("Growth", Range(0, 1)) = 1
        _TaperLength ("Taper Length (growth_t)", Range(0.001, 0.5)) = 0.08
        _TaperAmount ("Taper Amount (m)", Range(0, 1)) = 0.15
        _FrontGlowWidth ("Front Glow Width (growth_t)", Range(0, 0.1)) = 0.02
        _FrontNoise ("Ragged growth front (growth_t)", Range(0, 0.1)) = 0.035
        _FrontNoiseScale ("Ragged growth front scale (per metre)", Range(0.5, 8)) = 2.5
        _FrontGlowStrength ("Front Glow Strength", Range(0, 4)) = 1.5
        _ShadeSoftness ("Toon Softness", Range(0.01, 0.5)) = 0.15
        _DetailStrength ("T49 surface detail strength (bark, veins, mottling)", Range(0, 2)) = 1
        _DetailScale ("T49 surface detail scale (per metre)", Range(1, 4)) = 1.8
        [NoScaleOffset] _BarkTex ("T67 bark / fibre texture (stalks, vines, stems)", 2D) = "white" {}
        [NoScaleOffset] _LeafTex ("T67 leaf texture (veins, blades, petals)", 2D) = "white" {}
        [NoScaleOffset] _CapTex ("T67 cap texture (mushroom caps, bowls)", 2D) = "white" {}
        _TexStrength ("T67 texture strength", Range(0, 1)) = 0.85
        _TexScale ("T67 texture tiling (per metre)", Range(0.2, 6)) = 1.4
        [Toggle] _PartColors ("Use part id (vertex colour G) for the palette", Float) = 0
        _Sway ("Leaf / flower sway (m, needs part ids)", Range(0, 0.1)) = 0.022
        _GlowPulse ("Flower-centre glow pulse (needs part ids)", Range(0, 2)) = 0.7
        _BloomWindow ("Flower opening (growth after the front reaches a flower)", Range(0.01, 0.3)) = 0.15
        _UnfurlWindow ("Leaf unfurling (growth after the front reaches a leaf's root)", Range(0.01, 0.5)) = 0.18
        _UnfurlCurl ("Leaf roll while unfurling (radians per metre from the root)", Range(0, 6)) = 2.5
        _UnfurlBud ("Leaf size when rolled up (fraction of the open leaf)", Range(0.1, 1)) = 0.3
        _GlyphGlow ("Glyph veins: glow (rim colour, needs part ids)", Range(0, 3)) = 0.8
        _GlyphScale ("Glyph veins: cells per metre", Range(0.5, 6)) = 2.2
        [ToggleUI] _GlyphLeaves ("Glyph veins on leaves, heart and basin too (part ids .5-.72, .88-.97)", Float) = 0
        _GillGlow ("Glow under mushroom caps (rim colour, part ids .88-.97)", Range(0, 2)) = 0
        [ToggleUI] _StemFibre ("Mushroom stems (part id 1): fine fibres along the stem instead of the bark map", Float) = 0
        [HideInInspector] _Bend ("Stalk bend: tip offset x, z (object space, m), stalk height (z); set per plant by PlantInstance", Vector) = (0, 0, 0, 0)
        [HideInInspector] _Squash ("Cap squash: object-space point (xyz), depth in m (w); set per plant by PlantInstance", Vector) = (0, 0, 0, 0)
        [HideInInspector] _Sag ("Bridge sag: load z, anchor z, tip z (object space), depth in m (w); set per plant by PlantInstance", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float4 _TipColor;
            float4 _ShadeColor;
            float4 _RimColor;
            float4 _CapColor;
            float4 _FlowerColor;
            float _RimPower;
            float _RimStrength;
            float _GradientStart;
            float _GradientEnd;
            float _Growth;
            float _TaperLength;
            float _TaperAmount;
            float _FrontGlowWidth;
            float _FrontGlowStrength;
            float _FrontNoise;
            float _FrontNoiseScale;
            float _ShadeSoftness;
            float _PartColors;
            float _DetailStrength;
            float _DetailScale;
            float _TexStrength;
            float _TexScale;
            float _Sway;
            float _GlowPulse;
            float _BloomWindow;
            float _UnfurlWindow;
            float _UnfurlCurl;
            float _UnfurlBud;
            float _GlyphGlow;
            float _GlyphScale;
            float _GlyphLeaves;
            float _GillGlow;
            float _StemFibre;
            float4 _Squash;
            float4 _Bend;
            float4 _Sag;
        CBUFFER_END

        TEXTURE2D(_BarkTex); SAMPLER(sampler_BarkTex);
        TEXTURE2D(_LeafTex); SAMPLER(sampler_LeafTex);
        TEXTURE2D(_CapTex); SAMPLER(sampler_CapTex);

        // T67: triplanar sample of a tileable map (the bakes carry no UVs), weighted by the surface normal
        float TriTex(TEXTURE2D_PARAM(tex, smp), float3 posOS, float3 n)
        {
            float3 w = pow(abs(n), 4.0); w /= (w.x + w.y + w.z + 1e-4);
            float3 p = posOS * _TexScale;
            return SAMPLE_TEXTURE2D(tex, smp, p.zy).r * w.x + SAMPLE_TEXTURE2D(tex, smp, p.xz).r * w.y + SAMPLE_TEXTURE2D(tex, smp, p.xy).r * w.z;
        }


        // T49: cheap procedural surface detail from the object-space position (the bakes carry no UVs): fibre / bark grain, cracks and veins, cap mottling.
        float Hash13(float3 p) { p = frac(p * 0.1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
        float VNoise(float3 p)
        {
            float3 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
            float a = lerp(lerp(Hash13(i), Hash13(i + float3(1, 0, 0)), f.x), lerp(Hash13(i + float3(0, 1, 0)), Hash13(i + float3(1, 1, 0)), f.x), f.y);
            float b = lerp(lerp(Hash13(i + float3(0, 0, 1)), Hash13(i + float3(1, 0, 1)), f.x), lerp(Hash13(i + float3(0, 1, 1)), Hash13(i + float3(1, 1, 1)), f.x), f.y);
            return lerp(a, b, f.z);
        }
        // returns a brightness multiplier around 1
        float SurfaceDetail(float3 posOS, float part, float partColors, float3 normalWS)
        {
            float3 p = posOS * _DetailScale;
            float fine = VNoise(p * 9.0), mid = VNoise(p * 3.5 + 11.0);
            float grain = 0.72 + 0.5 * (fine * 0.6 + mid * 0.4);                         // fibres / mottling
            float ridge = 1.0 - abs(2.0 * VNoise(p * 5.0 + 3.0) - 1.0); ridge = pow(saturate(ridge), 6.0);   // thin dark cracks / leaf veins
            float cracks = 1.0 - 0.32 * ridge;
            float d = grain * cracks;
            if (partColors > 0.5 && part > 0.88 && part < 0.97)                          // mushroom caps: darker toward the rim of the blotches, paler underside
            {
                float under = saturate(-normalWS.y * 1.6);
                d = lerp(0.85 + 0.3 * mid, 1.35, under);
            }
            if (partColors > 0.5)
            {
                float t;
                if (part > 0.88 && part < 0.97) t = TriTex(TEXTURE2D_ARGS(_CapTex, sampler_CapTex), posOS, normalWS);
                else if (part > 0.5 && part < 0.72) t = TriTex(TEXTURE2D_ARGS(_LeafTex, sampler_LeafTex), posOS, normalWS);
                else t = TriTex(TEXTURE2D_ARGS(_BarkTex, sampler_BarkTex), posOS, normalWS);
                d *= lerp(1.0, t * 1.15, _TexStrength);
                if (part > 0.9975 && _StemFibre > 0.5)
                {
                    // mushroom stems, warts and mycelium: smooth white flesh with fine fibres running along the stem (the surface's most upward
                    // tangent), no bark cracks
                    float3 up = float3(0, 1, 0) - normalWS * normalWS.y;
                    float3 ax = dot(up, up) > 1e-3 ? normalize(up) : float3(1, 0, 0);
                    float3 q = (posOS - ax * dot(posOS, ax) * 0.92) * 26.0;
                    float fib = VNoise(q) * 0.65 + VNoise(q * 2.3 + 7.0) * 0.35;
                    d = 0.8 + 0.24 * fib + 0.08 * (mid - 0.5);
                }
            }
            return lerp(1.0, d, saturate(_DetailStrength));
        }

        // Leaves and petals drift in a light breeze, bending from their root: the bake's sway weight (vertex colour B) is 0 where a leaf
        // meets its stalk and 1 at its tip, and 0 on decks, steps, vines, caps and bowls. The phase changes slowly across the plant, so
        // neighbours follow a moment later. Shared by all three passes (depth and shadows must match the lit pass).
        float3 SwayOS(float3 positionOS, float weight)
        {
            float amount = _Sway * 1.8 * weight * step(0.5, _PartColors);
            float ph = dot(positionOS, float3(1.7, 0.9, 1.3));
            float t = _Time.y;
            return float3(sin(t * 1.31 + ph), 0.6 * sin(t * 1.73 + ph * 1.3), cos(t * 1.07 + ph * 0.8)) * amount;
        }

        // A mushroom cap (part ~.92) and the white spots on it (part > .97) dip round the point the player landed on and spring back:
        // PlantInstance animates the depth. Only the cap that was hit moves (the point's height picks it); its collider stays where it is.
        float3 SquashOS(float3 positionOS, float part)
        {
            float cap = part > 0.88 ? 1.0 : 0.0;
            float near = smoothstep(1.6, 0.0, distance(positionOS.xz, _Squash.xz)) * step(abs(positionOS.y - _Squash.y), 0.6);
            return float3(0.0, -_Squash.w * cap * near * step(0.5, _PartColors), 0.0);
        }

        // A grown beanstalk leans with the breeze from its base: the offset grows with the square of the height, so the root stays put and
        // the tip moves most (PlantInstance animates _Bend.xy and eases it to zero while the player climbs; colliders never move).
        float3 BendOS(float3 positionOS)
        {
            if (_Bend.z <= 0.0) return float3(0.0, 0.0, 0.0);
            float h = saturate(positionOS.y / _Bend.z);
            return float3(_Bend.x, 0.0, _Bend.y) * (h * h);
        }

        // A grown vine bridge gives under the player like a rope under a weight: everything on it (deck, rails, leaves) dips, zero at the
        // anchor and the tip and deepest under the feet (_Sag.x, along object-space z between _Sag.y and _Sag.z), rounded at both. PlantInstance
        // springs the depth (_Sag.w); colliders stay put and the player's model sinks with the deck.
        float3 SagOS(float3 p)
        {
            if (_Sag.w == 0.0) return float3(0.0, 0.0, 0.0);
            float len = max(_Sag.z - _Sag.y, 0.01);
            float s = saturate((p.z - _Sag.y) / len), s0 = clamp((_Sag.x - _Sag.y) / len, 0.03, 0.97);
            float f = s < s0 ? s / s0 : (1.0 - s) / (1.0 - s0);
            return float3(0.0, -_Sag.w * f * f * (3.0 - 2.0 * f), 0.0);
        }

        // How far a flower has opened (0 bud, 1 open): it starts when the growth front reaches its centre (a = vertex colour A). A flower
        // near the tip gets a shorter window, so every flower is fully open at growth 1.
        float FlowerOpen(float a)
        {
            float w = max(min(_BloomWindow, 1.0 - a), 0.004);
            return saturate((_Growth - a) / w);
        }

        // A flower opening round its centre c (object space, Y up): closed, the petals are pulled in to the stem, folded upward and wrapped
        // round each other; they unfurl and spring slightly past open before they settle. Open (o = 1) leaves the vertex where it is.
        float3 BloomOS(float3 p, float3 c, float o)
        {
            const float k = 1.4;                                  // overshoot
            float u = o - 1.0;
            float e = 1.0 + (k + 1.0) * u * u * u + k * u * u;    // ease out back: 0 -> 1
            float3 d = p - c;
            float r = length(d.xz);
            float tw = (1.0 - e) * 1.1;
            float sn = sin(tw), cs = cos(tw);
            float2 xz = float2(d.x * cs - d.z * sn, d.x * sn + d.z * cs) * lerp(0.3, 1.0, e);
            float y = d.y * lerp(0.6, 1.0, e) + (1.0 - e) * r * 0.85;
            return c + float3(xz.x, y, xz.y) * lerp(0.5, 1.0, e);
        }

        // How far a leaf has unrolled (0 rolled up, 1 open): it starts when the growth front reaches the leaf's root (a = its growth_t).
        float LeafOpen(float a)
        {
            float w = max(min(_UnfurlWindow, 1.0 - a), 0.004);
            return saturate((_Growth - a) / w);
        }

        // A leaf unrolling from its root c (object space, Y up). Rolled up, each point is turned about the root toward the sky, the more
        // the further out it is (a fiddlehead: the blade folds up against the stalk and its tip curls over), and the leaf is drawn in to a
        // small bud (_UnfurlBud of its size). It springs a little past open and settles. Open (o = 1) leaves the vertex where it is. The
        // normal n turns with the point (the same rotation), so a leaf half unrolled is lit as it faces, not as the open leaf would be.
        float3 UnfurlOS(float3 p, float3 c, float o, inout float3 n)
        {
            const float k = 0.9;                                  // overshoot
            float u = o - 1.0;
            float e = 1.0 + (k + 1.0) * u * u * u + k * u * u;    // ease out back: 0 -> 1
            float3 d = p - c;
            float3 ax = cross(d, float3(0.0, 1.0, 0.0));
            float al = length(ax);
            if (al > 1e-5)
            {
                ax /= al;                                         // turning about it moves d toward +Y
                float th = (1.0 - e) * min(0.5 + _UnfurlCurl * length(d), 2.6);
                float sn = sin(th), cs = cos(th);
                d = d * cs + cross(ax, d) * sn + ax * dot(ax, d) * (1.0 - cs);
                n = n * cs + cross(ax, n) * sn + ax * dot(ax, n) * (1.0 - cs);
            }
            return c + d * lerp(_UnfurlBud, 1.0, e);
        }

        // Everything the vertex stage does to a plant vertex, shared by the three passes. A flower (A < 1) is revealed by its centre's
        // growth_t and a leaf (UV1.y > 0.5) by its root's, so each appears whole (a bud), and both skip the taper and the ragged front (whole = 1).
        void PlantVertex(float3 positionOS, float3 normalOS, float4 col, float2 uv0, float2 uv1, out float3 posOS, out float3 nOS, out float growthT, out float whole)
        {
            nOS = normalOS;
            float flower = col.a < 0.995 ? 1.0 : 0.0;
            float leaf = (uv1.y > 0.5 && flower < 0.5) ? 1.0 : 0.0;
            whole = max(flower, leaf);
            growthT = flower > 0.5 ? col.a : leaf > 0.5 ? uv1.y - 1.0 : col.r;
            float3 p = positionOS;
            if (flower > 0.5) p = BloomOS(p, float3(uv0.x, uv0.y, uv1.x), FlowerOpen(col.a));
            else if (leaf > 0.5) p = UnfurlOS(p, float3(uv0.x, uv0.y, uv1.x), LeafOpen(growthT), nOS);
            // Tapered tip: inset along the normal near the growth front (t = 1 well behind the front, 0 at the front). The taper fades
            // out over the last 8% of growth so a finished plant keeps its full-width tip.
            float t = saturate((_Growth - growthT) / _TaperLength);
            float fade = 1.0 - smoothstep(0.92, 1.0, _Growth);
            p -= normalOS * (_TaperAmount * (1.0 - t) * fade * (1.0 - max(flower, leaf)));
            posOS = p + SwayOS(positionOS, col.b) + SquashOS(positionOS, col.g) + BendOS(positionOS) + SagOS(positionOS);
        }

        // Glyph veins: the plants carry the magic of the ruins' builders (gold runes on the stones, glowing glyphs on the explorer's cloak).
        // p = object-space position * _GlyphScale. Veins are a thin iso-line of 3D value noise; glyph marks are diamond outlines with a dot
        // (octahedral distance, like the cloak's gem glyphs), one in roughly every other cell. Returns 0..1.
        float GlyphMask(float3 p)
        {
            float n = VNoise(p * 1.3 + 7.0) - 0.5;
            float fw = max(fwidth(n), 1e-4);
            float vein = (1.0 - smoothstep(0.012, 0.012 + 1.5 * fw, abs(n))) * saturate(1.5 - fw * 10.0);   // fades out where it would alias
            float3 cell = floor(p), f = frac(p) - 0.5;
            float3 jit = (float3(Hash13(cell + 1.7), Hash13(cell + 2.3), Hash13(cell + 3.1)) - 0.5) * 0.35;
            float3 d = abs(f - jit);
            float l1 = d.x + d.y + d.z;
            float fl = max(fwidth(l1), 1e-4);
            float mark = (1.0 - smoothstep(0.025, 0.025 + fl, abs(l1 - 0.2))) + (1.0 - smoothstep(0.05, 0.05 + fl, l1));
            mark *= step(0.5, Hash13(cell + 17.0)) * saturate(2.0 - fl * 12.0);
            return saturate(vein * 0.8 + mark);
        }

        // How brightly the glyph veins shine at growth_t g: faint at rest, a pulse runs from the root to the tip every 7 s (each plant on
        // its own beat, from its world position), and a flush of light trails the growth front while the plant grows.
        float GlyphLight(float g)
        {
            float3 o = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
            float head = frac(_Time.y / 7.0 + dot(o, float3(0.071, 0.13, 0.053))) * 1.6 - 0.2;
            float pulse = exp(-(g - head) * (g - head) / 0.004);
            float inProgress = step(0.0001, _Growth) * step(_Growth, 0.9999);
            float flush = inProgress * (1.0 - smoothstep(0.0, 0.2, _Growth - g));
            return 0.22 + 1.3 * pulse + 1.6 * flush;
        }

        // The growth_t the front tests against: the vertex's own, pulled earlier by 0 to 2 x _FrontNoise (two octaves of object-space
        // noise at the rest position), so the reveal edge is ragged. Only earlier, never later: the colliders follow the plain growth_t,
        // so a surface never shows up after the collider under it. Leaves and flowers (whole) stay clean; the raggedness fades in after
        // the sprout (growth 0.08) and out over the last 8%. All three passes clip with it, so shadows and depth match the lit surface.
        float FrontT(float growthT, float3 restOS, float whole)
        {
            float amp = _FrontNoise * (1.0 - whole) * smoothstep(0.08, 0.12, _Growth) * (1.0 - smoothstep(0.92, 1.0, _Growth));
            float3 p = restOS * _FrontNoiseScale;
            float n = VNoise(p) * 0.65 + VNoise(p * 2.7 + 5.3) * 0.35;
            return growthT - saturate(n * 1.3 - 0.15) * 2.0 * amp;
        }

        // Returns > 0 when the fragment must be discarded.
        float GrowClip(float growthT)
        {
            if (_Growth <= 0.0001) return 1.0;
            if (_Growth >= 0.9999) return 0.0;
            return growthT > _Growth ? 1.0 : 0.0;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv0        : TEXCOORD0;   // flower centre / leaf root x, y (object space)
                float2 uv1        : TEXCOORD1;   // flower / leaf root z, leaf flag + root growth_t
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  growthT    : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                float  part       : TEXCOORD4;
                float3 positionOS : TEXCOORD5;
                float  whole      : TEXCOORD6;   // leaf or flower: no ragged front
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float growthT, whole; float3 posOS, nOS;
                PlantVertex(IN.positionOS.xyz, IN.normalOS, IN.color, IN.uv0, IN.uv1, posOS, nOS, growthT, whole);
                VertexPositionInputs vp = GetVertexPositionInputs(posOS);
                VertexNormalInputs vn = GetVertexNormalInputs(nOS);
                OUT.positionCS = vp.positionCS;
                OUT.positionWS = vp.positionWS;
                OUT.normalWS = vn.normalWS;
                OUT.growthT = growthT;
                OUT.part = IN.color.g;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.whole = whole;
                OUT.fogFactor = ComputeFogFactor(vp.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float frontT = FrontT(IN.growthT, IN.positionOS, IN.whole);
                clip(-GrowClip(frontT));

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                // Soft toon ramp: half-Lambert squeezed through a smoothstep.
                float ndl = dot(N, mainLight.direction) * 0.5 + 0.5;
                float ramp = smoothstep(0.5 - _ShadeSoftness, 0.5 + _ShadeSoftness, ndl) * mainLight.shadowAttenuation;

                float h = smoothstep(_GradientStart, max(_GradientEnd, _GradientStart + 0.001), IN.growthT);
                float3 albedo = lerp(_BaseColor.rgb, _TipColor.rgb, h);
                if (_PartColors > 0.5)
                {
                    // part id from the bakes: 0 beanstalk stalk, .1-.12 bridge walking surface, .34 vines, .67 leaves, ~.8 yellow flowers,
                    // ~.92 mushroom caps (platform), 1 blossoms / white
                    float3 deck = _ShadeColor.rgb * 1.15;
                    float3 walk = lerp(_BaseColor.rgb, _TipColor.rgb, 0.45);   // light, so the path reads against the drop (art bible)
                    float3 vine = _BaseColor.rgb;
                    float3 leaf = lerp(_BaseColor.rgb, _TipColor.rgb, 0.4);
                    float3 blossom = _TipColor.rgb;
                    float3 mist = float3(0.749, 0.851, 0.933);   // T40: flower inner petals, mist blue
                    float3 glow = _RimColor.rgb * 1.15;           // T40: glowing flower centre
                    albedo = IN.part > 0.9975 ? blossom : IN.part > 0.99 ? glow : IN.part > 0.98 ? blossom : IN.part > 0.97 ? mist : IN.part > 0.88 ? _CapColor.rgb : IN.part > 0.72 ? _FlowerColor.rgb : IN.part > 0.5 ? leaf : IN.part > 0.17 ? vine : IN.part > 0.05 ? walk : deck;
                    // cap shading from the part id: .92 is the plain cap colour (the collector's basin), below it deeper and richer (a cap's
                    // middle, buttons), above it paler toward cream (the margin); a dead zone round .92 absorbs 8-bit vertex colour rounding
                    if (IN.part > 0.9975 && _StemFibre > 0.5) albedo *= float3(0.93, 0.88, 0.79);   // mushroom flesh: cream, not snow white (white blows out in sunlight)
                    if (IN.part > 0.88 && IN.part < 0.97)
                    {
                        float k = clamp((IN.part - 0.92) / 0.025, -1.0, 1.0);
                        k = sign(k) * saturate((abs(k) - 0.2) / 0.8);
                        albedo = k < 0.0 ? pow(saturate(_CapColor.rgb), 1.0 - 0.7 * k) * (1.0 + 0.1 * k) : lerp(_CapColor.rgb, float3(1.0, 0.9, 0.78), 0.55 * k);
                    }
                }

                albedo *= SurfaceDetail(IN.positionOS, IN.part, _PartColors, N);

                float3 lit = lerp(albedo * _ShadeColor.rgb * 1.2, albedo, ramp) * mainLight.color;
                float3 ambient = SampleSH(N) * albedo;
                float3 color = lit * 0.9 + ambient * 0.6;

                float rim = pow(1.0 - saturate(dot(N, V)), _RimPower) * _RimStrength;
                // caps and basins (part .88-.97) are broad, flat and mostly seen edge-on: the full rim floods them cyan, so they keep a third
                if (_PartColors > 0.5 && IN.part > 0.88 && IN.part < 0.97) rim *= 0.35;
                color += _RimColor.rgb * rim;

                // Gills: the underside of a mushroom cap glows softly (seen from below, where the player jumps up from).
                if (_PartColors > 0.5 && IN.part > 0.88 && IN.part < 0.97)
                    color += _RimColor.rgb * (_GillGlow * smoothstep(0.15, 0.75, -N.y));

                // The glowing flower centres (part .99 - .9975) pulse softly, each on its own beat.
                if (_PartColors > 0.5 && IN.part > 0.99 && IN.part <= 0.9975)
                    color += _RimColor.rgb * (_GlowPulse * (0.5 + 0.5 * sin(_Time.y * 2.1 + dot(IN.positionOS, float3(0.9, 0.7, 1.1)))));

                // Glyph veins on stalks (part 0) and vines (.34), not on the walking surface (.05-.17); leaves, heart and basin with _GlyphLeaves.
                if (_PartColors > 0.5 && _GlyphGlow > 0.0)
                {
                    float onPart = (IN.part < 0.05 || (IN.part > 0.17 && IN.part < 0.5)) ? 1.0
                                 : ((IN.part > 0.5 && IN.part < 0.72) || (IN.part > 0.88 && IN.part < 0.97)) ? step(0.5, _GlyphLeaves) : 0.0;
                    float glyph = GlyphMask(IN.positionOS * _GlyphScale);   // outside any per-pixel branch: it takes screen-space derivatives
                    color += _RimColor.rgb * (glyph * GlyphLight(IN.growthT) * _GlyphGlow * onPart);
                }

                // Glowing growth front (only while growing).
                float inProgress = step(0.0001, _Growth) * step(_Growth, 0.9999);
                float front = saturate(1.0 - (_Growth - frontT) / max(_FrontGlowWidth, 0.0001));   // follows the ragged edge
                color += _RimColor.rgb * front * _FrontGlowStrength * inProgress;

                color = MixFog(color, IN.fogFactor);
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv0 : TEXCOORD0; float2 uv1 : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float growthT : TEXCOORD0; float4 rest : TEXCOORD1; };   // rest: object-space position, whole

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float growthT, whole; float3 posOS, nOS;
                PlantVertex(IN.positionOS.xyz, IN.normalOS, IN.color, IN.uv0, IN.uv1, posOS, nOS, growthT, whole);
                float3 positionWS = TransformObjectToWorld(posOS);
                float3 normalWS = TransformObjectToWorldNormal(nOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                OUT.positionCS = positionCS;
                OUT.growthT = growthT;
                OUT.rest = float4(IN.positionOS.xyz, whole);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                clip(-GrowClip(FrontT(IN.growthT, IN.rest.xyz, IN.rest.w)));
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv0 : TEXCOORD0; float2 uv1 : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float growthT : TEXCOORD0; float4 rest : TEXCOORD1; };   // rest: object-space position, whole

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float growthT, whole; float3 posOS, nOS;
                PlantVertex(IN.positionOS.xyz, IN.normalOS, IN.color, IN.uv0, IN.uv1, posOS, nOS, growthT, whole);
                OUT.positionCS = TransformObjectToHClip(posOS);
                OUT.growthT = growthT;
                OUT.rest = float4(IN.positionOS.xyz, whole);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                clip(-GrowClip(FrontT(IN.growthT, IN.rest.xyz, IN.rest.w)));
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
