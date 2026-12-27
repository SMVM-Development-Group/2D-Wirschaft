// Shared by the generated terrain and the local chart projection.
float hash21(float2 p)
{
    float3 q = frac(p.xyx * float3(.1031,.1030,.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float noise2d(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f*f*(3-2*f);
    return lerp(lerp(hash21(i), hash21(i+float2(1,0)), f.x),
                lerp(hash21(i+float2(0,1)), hash21(i+1), f.x), f.y);
}

half4 IslandSurface(float2 p, float2 coastUV, sampler2D shoreline, sampler2D terrain, float biome, float variation)
{
    float2 coast = tex2D(shoreline, coastUV).rg;
    float d = (coast.r - .5) * (255.0/32.0);
    float lake = coast.g;
    float broad = noise2d(p*.16);
    float patch = noise2d(p*.66);
    float detail = noise2d(p*3.7);
    float grain = hash21(floor(p*32));
    d += (patch-.5)*.32 + (detail-.5)*.12;
    float aa = clamp(fwidth(d), .025, .32);
    float rock = step(2.5, biome);
    float desert = 1-step(.5, abs(biome-1));
    float jungle = 1-step(.5, abs(biome-2));

    // Alternate two differently scaled and rotated samples to hide tiling.
    float2 uv = p / (5 + 2*variation);
    half3 ground = lerp(tex2D(terrain, uv).rgb,
        tex2D(terrain, float2(uv.y,-uv.x)*.61).rgb, broad);
    ground *= (.68 + .52*broad + .25*patch) *
        lerp(half3(.83,1,.91),half3(1.16,1,.85),variation);
    ground *= lerp(half3(1,1,1), half3(.7,1.35,.86), jungle);
    // Low directional dunes and broken ridges in the exposed rock.
    float dune = sin(p.y*3.1 + p.x*.8 + 8*broad + 1.8*patch);
    float ridge = abs(2*noise2d(p*.36 + broad) - 1);
    float slope = ddx(ridge) - ddy(ridge);
    ground *= 1 + desert*.085*dune*(.12+broad)
        + rock*(.18-.38*ridge + .33*clamp(slope/max(.04,fwidth(p.x)), -1, 1));
    half3 beach = lerp(half3(.86,.64,.34),half3(.44,.40,.32),rock);
    beach *= .73 + .26*detail + .17*grain + .1*patch;
    // Wet-sand shoreline darkening synced subtly with incoming wave runup
    float wetWave = 1 - smoothstep(0.0, 0.34 + 0.08*sin(_Time.y*1.12 + broad*5), d);
    beach *= 1 - 0.16 * wetWave * (1 - lake);
    float width = .35 + 1.5*broad + .4*patch + .4*desert;
    beach = lerp(beach, half3(.19,.32,.085)*(.62+detail), lake);
    width = lerp(width,.38,lake);
    float inland = smoothstep(width-.42, width+.24, d + .27*(detail-.5));
    half3 land = lerp(beach, ground, inland);
    land *= .64 + .36*smoothstep(.02,.36,d);
    land *= 1 - .17*inland*(1-inland)*4;

    // Keep the build grid legible only when zoomed in.
    float2 pixel = max(fwidth(p), .0001);
    float2 edge = abs(frac(p)-.5)/pixel;
    land *= 1 - .12*(1-smoothstep(0,.85,min(edge.x,edge.y))) *
        (1-smoothstep(.04,.13,pixel.x));

    half3 water = lerp(half3(.06,.50,.66),half3(.22,.82,.82),
        smoothstep(-2.4,0,d + .38*(broad-.5)));
    float ripple = sin(8*d + 3*patch - _Time.y*1.35);
    float runup = .11*sin(_Time.y*1.12 + broad*5);
    float breakers = smoothstep(.72,1,ripple) * smoothstep(-1.7,-.3,d) * (.2+.8*detail);
    water += half3(.24,.36,.36)*breakers;
    float foam = 1-smoothstep(.045,.16+aa,abs(d+.18+runup+.055*ripple));
    water = lerp(water, half3(.92,.99,.98), foam*(.52+.46*detail));
    float opacity = smoothstep(-3.2,-.55,d + .36*(patch-.5));
    float glint = smoothstep(.86,1,noise2d(p*float2(2,13)+_Time.y*.24));
    half3 fresh = lerp(half3(.015,.13,.21),half3(.08,.51,.43),
        smoothstep(-2.6,.15,d+.32*patch));
    water += glint * .18;
    water = lerp(water,fresh + glint*.13 + foam*.06,lake);
    opacity = max(opacity,lake);
    return half4(lerp(water,land,smoothstep(-aa,aa,d)),opacity);
}
