namespace SteinAnimation.Platform.Gpu;

/// <summary>HLSL sources, compiled once per device.</summary>
internal static class Shaders
{
    /// <summary>
    /// Genie: one triangle over the whole surface. For every pixel the funnel walls are evaluated
    /// exactly, so the outline is a continuous curve with analytic antialiasing, not a staircase.
    /// </summary>
    public const string Genie = """
        cbuffer Frame : register(b0)
        {
            float4 ToDock;    // 2x2 screen -> dock space
            float4 Walls;     // left, right, dock left, dock right
            float4 Path;      // window top, path length, exponent, curve amount
            float4 Span;      // top, bottom, rows, opacity
            float4 Origin;    // uv of the window's dock-space origin, surface position on screen
            float4 UvAxes;    // uv step along the dock x and y axes
        };
        Texture2D Window : register(t0);
        SamplerState Smp : register(s0);

        float4 VS(uint id : SV_VertexID) : SV_Position
        {
            float2 p = float2((id << 1) & 2, id & 2);
            return float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
        }

        float2 WallsAt(float y)
        {
            float u = saturate((y - Path.x) / Path.y);
            float a = pow(max(u, 1e-6), Path.z);
            float b = pow(max(1 - u, 1e-6), Path.z);
            return lerp(Walls.xy, Walls.zw, a / (a + b) * Path.w);
        }

        float4 PS(float4 pos : SV_Position) : SV_Target
        {
            float2 s = pos.xy + Origin.zw;
            float2 p = float2(dot(ToDock.xy, s), dot(ToDock.zw, s));
            float2 w = WallsAt(p.y);
            float2 slope = WallsAt(p.y + 0.5) - WallsAt(p.y - 0.5);
            float width = max(w.y - w.x, 1e-3);

            float2 side = float2(p.x - w.x, w.y - p.x) / sqrt(1 + slope * slope);
            float2 ends = float2(p.y - Span.x, Span.y - p.y);
            float4 c = saturate(float4(side, ends) + 0.5);
            float coverage = c.x * c.y * c.z * c.w;

            // Melt into the taskbar instead of ending in a flat cut.
            float toDock = Path.x + Path.y - p.y;
            coverage *= lerp(1, smoothstep(0, 1, toDock / max(Walls.w - Walls.z, 1)), Path.w);

            float u = (p.x - w.x) / width;
            float v = (p.y - Span.x) / Span.z;
            float2 uv = Origin.xy + u * UvAxes.xy + v * UvAxes.zw;
            float2 alongX = UvAxes.xy / width;
            float2 alongY = UvAxes.zw / Span.z - UvAxes.xy * (lerp(slope.x, slope.y, u) / width);
            return Window.SampleGrad(Smp, uv, alongX, alongY) * (coverage * Span.w);
        }
        """;

    /// <summary>Shared by the two dock passes.</summary>
    private const string IconCommon = """
        cbuffer Icon : register(b0)
        {
            float4 Quad;      // clip-space left, top, right, bottom
            float4 Source;    // texel left, top, right, bottom
            float4 ArtBox;    // high-resolution icon: texel left, top, size, opacity
            float4 Style;     // shadow strength, shadow offset (texels), button left, button right (texels)
        };
        Texture2D Bar : register(t0);

        struct V { float4 pos : SV_Position; float2 t : TEXCOORD; nointerpolation float still : STILL; };

        V Place(uint id)
        {
            float2 k = float2(id & 1, id >> 1);
            V o;
            o.still = 1;
            o.pos = float4(lerp(Quad.xy, Quad.zw, k), 0, 1);
            o.t = lerp(Source.xy, Source.zw, k);
            return o;
        }

        float4 Raw(int2 p)
        {
            return any(p < (int2)Source.xy) || any(p >= (int2)Source.zw) ? 0 : Bar.Load(int3(p, 0));
        }

        float4 Texel(int2 p)
        {
            float4 c = Raw(p);
            // Icons are opaque; the hover/active plate behind them is a faint translucent fill.
            return c * saturate((c.a - 0.45) / 0.4);
        }

        """;

    /// <summary>Dock icon: sharp enlargement without the button background, over a soft shadow.</summary>
    public const string Icon = IconCommon + """
        Texture2D Art : register(t1);
        SamplerState Smp : register(s0);

        // Counters never reach the left half of an icon. If part of that is missing, Windows is animating the
        // whole icon (it shrinks for a moment when activated) and the difference is not a counter.
        V VS(uint id : SV_VertexID)
        {
            V o = Place(id);
            if (ArtBox.w > 0)
            {
                float size, high, levels, missing = 0, solid = 0.01;
                Art.GetDimensions(0, size, high, levels);
                for (int y = 0; y < 12; y++)
                    for (int x = 0; x < 6; x++)
                    {
                        float2 at = (float2(x, y) + 0.5) / 12;
                        float a = Art.SampleLevel(Smp, at, log2(size / ArtBox.z)).a;
                        missing += max(0, a - Raw((int2)floor(ArtBox.xy + at * ArtBox.zz)).a);
                        solid += a;
                    }
                o.still = 1 - smoothstep(0.1, 0.18, missing / solid);
            }
            return o;
        }

        float4 Weights(float f)
        {
            float f2 = f * f, f3 = f2 * f;
            return float4(-f + 2 * f2 - f3, 2 - 5 * f2 + 3 * f3, f + 4 * f2 - 3 * f3, f3 - f2) * 0.5;
        }

        float Box(float f, int k) { return k == 0 ? 1 - f : k == 5 ? f : 1; }

        // Live enlargement of what the taskbar shows, with the soft edge tightened as it grows.
        float4 Native(float2 t, float zoom)
        {
            float2 p = t - 0.5;
            int2 b = (int2)floor(p);
            float4 wx = Weights(p.x - b.x), wy = Weights(p.y - b.y);
            float4 c = 0;
            [unroll] for (int y = 0; y < 4; y++)
                [unroll] for (int x = 0; x < 4; x++)
                    c += Raw(b + int2(x - 1, y - 1)) * (wx[x] * wy[y]);
            c = saturate(c);
            c.rgb = min(c.rgb, c.a);
            // Cutting the faint button plate after enlarging, not before, keeps round edges round.
            float a = saturate((c.a - 0.5) * max(2.5, 1.5 * zoom) + 0.5);
            return c * (a / max(c.a, 0.1));
        }

        // Where the taskbar differs from the plain icon near its right corners: a counter or status dot.
        float Badge(float2 t, float2 uv, float lod)
        {
            float2 p = t - 0.5;
            int2 b = (int2)floor(p);
            float2 f = p - b;
            float sum = 0;
            [unroll] for (int y = -1; y <= 2; y++)
                [unroll] for (int x = -1; x <= 2; x++)
                {
                    int2 q = b + int2(x, y);
                    float2 at = (q + 0.5 - ArtBox.xy) / ArtBox.zz;
                    float4 plain = all(at == saturate(at)) ? Art.SampleLevel(Smp, at, lod) : 0;
                    float4 d = abs(Texel(q) - plain);
                    float2 w = float2(x == -1 ? 1 - f.x : x == 2 ? f.x : 1, y == -1 ? 1 - f.y : y == 2 ? f.y : 1);
                    sum += saturate(2 * max(max(d.r, d.g), max(d.b, d.a))) * w.x * w.y;
                }
            float corner = min(distance(uv, float2(1, 0)), distance(uv, float2(1, 1)));
            return smoothstep(0.38, 0.55, sum / 9) * (1 - smoothstep(0.55, 0.65, corner));
        }

        float4 PS(V i) : SV_Target
        {
            float2 dx = ddx(i.t), dy = ddy(i.t);
            float4 c = Native(i.t, 1 / max(length(dx), 0.01));
            if (ArtBox.w > 0)
            {
                float2 uv = (i.t - ArtBox.xy) / ArtBox.zz;
                float2 texel = float2(abs(dx.x), abs(dy.y)) / ArtBox.zz;
                float2 inside = saturate((0.5 - abs(uv - 0.5)) / texel + 0.5);
                // Slightly sharper than the exact mip level.
                float4 art = Art.SampleGrad(Smp, uv, dx / ArtBox.zz * 0.7, dy / ArtBox.zz * 0.7) * (inside.x * inside.y);
                float size, high, levels;
                Art.GetDimensions(0, size, high, levels);
                art = lerp(art, c, Badge(i.t, uv, log2(size / ArtBox.z)) * i.still);
                c = lerp(c, art, ArtBox.w);
            }

            float2 s = i.t - float2(0, Style.y) - 0.5;
            int2 o = (int2)floor(s);
            s -= o;
            float shadow = 0;
            [unroll] for (int sy = 0; sy < 6; sy++)
                [unroll] for (int sx = 0; sx < 6; sx++)
                    shadow += Texel(o + int2(sx - 2, sy - 2)).a * Box(s.x, sx) * Box(s.y, sy);
            return c + float4(0, 0, 0, shadow / 25 * Style.x * (1 - c.a));
        }
        """;

    /// <summary>
    /// Paints the bar's background over a native icon, so it does not show through the gaps of the
    /// enlarged copy. The background is interpolated from the empty margins of the button.
    /// </summary>
    public const string Patch = IconCommon + """
        Texture2D Screen : register(t1);

        V VS(uint id : SV_VertexID) { return Place(id); }

        float3 Margin(int x, int y)
        {
            return (Screen.Load(int3(x, y, 0)).rgb + Screen.Load(int3(x + 1, y, 0)).rgb) * 0.5;
        }

        float4 PS(V i) : SV_Target
        {
            int2 p = (int2)floor(i.t);
            float mask = 0;
            [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                    mask = max(mask, saturate((Raw(p + int2(x, y)).a - 0.2) * 5)); // translucent parts too, not the plate
            // A picture that may be translucent (the search lens) is covered completely.
            if (all(i.t > ArtBox.xy) && all(i.t < ArtBox.xy + ArtBox.zz)) mask = max(mask, ArtBox.w);
            float k = saturate((i.t.x - Style.z) / (Style.w - Style.z));
            float3 back = lerp(Margin((int)Style.z + 1, p.y), Margin((int)Style.w - 3, p.y), k);
            return float4(back, 1) * mask;
        }
        """;
}
