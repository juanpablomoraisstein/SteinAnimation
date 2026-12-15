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
            float4 Style;     // shadow strength, shadow offset (texels), button left, button right (texels)
        };
        Texture2D Bar : register(t0);

        struct V { float4 pos : SV_Position; float2 t : TEXCOORD; };

        V VS(uint id : SV_VertexID)
        {
            float2 k = float2(id & 1, id >> 1);
            V o;
            o.pos = float4(lerp(Quad.xy, Quad.zw, k), 0, 1);
            o.t = lerp(Source.xy, Source.zw, k);
            return o;
        }

        float4 Texel(int2 p)
        {
            if (any(p < (int2)Source.xy) || any(p >= (int2)Source.zw)) return 0;
            float4 c = Bar.Load(int3(p, 0));
            // Icons are opaque; the hover/active plate behind them is a faint translucent fill.
            return c * saturate((c.a - 0.45) / 0.4);
        }

        """;

    /// <summary>Dock icon: sharp enlargement without the button background, over a soft shadow.</summary>
    public const string Icon = IconCommon + """
        float4 Weights(float f)
        {
            float f2 = f * f, f3 = f2 * f;
            return float4(-f + 2 * f2 - f3, 2 - 5 * f2 + 3 * f3, f + 4 * f2 - 3 * f3, f3 - f2) * 0.5;
        }

        float4 PS(V i) : SV_Target
        {
            float2 p = i.t - 0.5;
            int2 b = (int2)floor(p);
            float4 wx = Weights(p.x - b.x), wy = Weights(p.y - b.y);
            float4 c = 0;
            [unroll] for (int y = 0; y < 4; y++)
                [unroll] for (int x = 0; x < 4; x++)
                    c += Texel(b + int2(x - 1, y - 1)) * (wx[x] * wy[y]);
            c = saturate(c);
            c.rgb = min(c.rgb, c.a);

            float shadow = 0;
            [unroll] for (int sy = -2; sy <= 2; sy++)
                [unroll] for (int sx = -2; sx <= 2; sx++)
                    shadow += Texel((int2)floor(i.t + float2(sx, sy - Style.y))).a;
            return c + float4(0, 0, 0, shadow / 25 * Style.x * (1 - c.a));
        }
        """;

    /// <summary>
    /// Paints the bar's background over a native icon, so it does not show through the gaps of the
    /// enlarged copy. The background is interpolated from the empty margins of the button.
    /// </summary>
    public const string Patch = IconCommon + """
        Texture2D Screen : register(t1);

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
                    mask = max(mask, Texel(p + int2(x, y)).a);
            float k = saturate((i.t.x - Style.z) / (Style.w - Style.z));
            float3 back = lerp(Margin((int)Style.z + 1, p.y), Margin((int)Style.w - 3, p.y), k);
            return float4(back, 1) * saturate(mask * 2);
        }
        """;
}
