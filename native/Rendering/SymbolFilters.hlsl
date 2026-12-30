cbuffer Settings : register(b0) { float4 bounds; float4 kernel; float4 tint; float4 effect; float4 endTint; float4 stopColors[16]; float4 stopOffsets[4]; };
Texture2D<float4> source : register(t0);
Texture2D<float4> mask : register(t1);
#ifdef ALPHA_ONLY
#define TEXEL float
#else
#define TEXEL float4
#endif
RWTexture2D<TEXEL> target : register(u0);
TEXEL Read(int2 p) {
    if (any(p < 0) || any(p >= (int2)bounds.xy)) return 0;
    float4 v = source.Load(int3(p, 0));
    #ifdef ALPHA_ONLY
    // First axis reads the original alpha. Later axes read R32_FLOAT.
    return tint.w != 0 ? v.x : v.w;
    #else
    return float4(min(v.xyz, v.www), v.w);
    #endif
}
float Alpha(int2 p) {
    if (any(p < 0) || any(p >= (int2)bounds.xy)) return 0;
    // When neither axis ran, the original RGBA image is still the mask.
    float4 v = mask.Load(int3(p, 0));
    return effect.w != 0 ? v.w : v.x;
}
float SampleAlpha(float2 q) {
    int2 a = (int2)floor(q); float2 f = q - a;
    return lerp(lerp(Alpha(a), Alpha(a+int2(1,0)), f.x), lerp(Alpha(a+int2(0,1)), Alpha(a+1), f.x), f.y);
}
float PlacedAlpha(int2 p) {
    float alpha = 0;
    [branch] if (all(effect.xy == 0)) alpha = Alpha(p);
    else alpha = SampleAlpha((float2)p - effect.xy);
    return alpha;
}
// In normal/quantized composites kernel.x is the inverse glow gamma.
// Shadows and untouched Flash filters use the original coverage.
float GlowMask(float alpha) {
    [branch] if (kernel.x != 1) alpha = pow(saturate(alpha), kernel.x);
    return alpha;
}
float4 PackColor(float4 value) {
    // Match CPU half-up rounding, including premultiplied channel bounds.
    value = floor(saturate(value) * 255 + 0.5) / 255;
    return float4(min(value.xyz, value.www), value.w);
}
float Offset(uint i) { return stopOffsets[i / 4u][i % 4u]; }
float3 EncodeLinear(float3 v) {
    float3 encoded = 1.055 * pow(max(v, 0), 1.0 / 2.4) - 0.055;
    return v <= 0.0031308 ? v * 12.92 : encoded;
}
float4 Gradient(float t) {
    int count = (int)kernel.y;
    float4 color = stopColors[count - 1];
    if (t < Offset(0)) color = stopColors[0];
    else for (int i = 1; i < count; i++) {
        if (t >= Offset(i)) continue;
        color = lerp(stopColors[i - 1], stopColors[i], saturate((t - Offset(i - 1)) / max(1e-10, Offset(i) - Offset(i - 1))));
        break;
    }
    return float4(color.w > 0 ? EncodeLinear(color.xyz / max(color.w, 1e-10)) : 0, color.w);
}
[numthreads(16,16,1)]
void Pixels(uint3 id : SV_DispatchThreadID) {
    int2 p = id.xy;
    if (any(p >= (int2)bounds.xy)) return;
    if (bounds.z == 0 || bounds.z == 6) {
        int2 axis = bounds.w == 0 ? int2(1,0) : int2(0,1);
        bool flash = bounds.z == 6;
        int radius = flash ? (int)kernel.y : (int)floor(kernel.x);
        float fraction = flash ? kernel.z : kernel.x - radius;
        TEXEL value = 0;
        for (int i = -radius; i <= radius; i++)
            value += flash ? floor(Read(p + axis * i) * 255 + 0.5) : Read(p + axis * i);
        TEXEL edge = Read(p - axis * (radius + 1));
        TEXEL other = Read(p + axis * (radius + 1));
        if (flash) value = saturate(floor((value * 255 + fraction * (floor(edge * 255 + 0.5) + floor(other * 255 + 0.5))) / (255 * kernel.w)) / 255);
        else value = saturate((value + fraction * (edge + other)) / (2 * kernel.x + 1));
        target[p] = value;
        return;
    }
    #ifndef ALPHA_ONLY
    float4 value = Read(p);
    if (bounds.z == 1) {
        float alpha = GlowMask(PlacedAlpha(p));
        float coverage = saturate(alpha * effect.z) * tint.w;
        [branch] if (kernel.y != 0) coverage = EncodeLinear(coverage.xxx).x;
        float behind = coverage * (1 - value.w);
        value += float4(tint.xyz, 1) * behind;
        if (bounds.w != 0) value = PackColor(value);
    } else if (bounds.z == 7) {
        int options = (int)bounds.w;
        bool inner = (options & 1) != 0;
        bool knockout = (options & 2) != 0;
        bool hide = (options & 4) != 0;
        float alpha = PlacedAlpha(p);
        float coverage = saturate(GlowMask(inner ? 1 - alpha : alpha) * effect.z * tint.w);
        float added = coverage * (inner ? value.w : hide ? 1 : 1 - value.w);
        float keep = knockout || hide ? 0 : inner ? 1 - coverage : 1;
        value = PackColor(value * keep + float4(tint.xyz, 1) * added);
    } else if (bounds.z == 8) {
        value.xyz = value.w > 0 ? saturate(value.xyz / value.w * tint.xyz + effect.xyz) * value.w : 0;
        value *= tint.w;
    } else if (bounds.z == 9) {
        value.xyz = clamp(float3(dot(kernel, value), dot(tint, value), dot(effect, value)), 0, value.www);
    } else if (bounds.z >= 3) {
        bool glow = bounds.z == 5;
        float signal = glow ? Alpha(p) : SampleAlpha((float2)p + effect.xy) - SampleAlpha((float2)p - effect.xy);
        float t = glow ? saturate(signal) : bounds.z == 4 ? (signal + 1) * 0.5 : signal >= 0 ? 1 : 0;
        float4 color = kernel.y >= 2 ? Gradient(t) : lerp(tint, endTint, t);
        float alpha = saturate(abs(signal) * effect.z) * kernel.x * color.w;
        alpha *= glow ? 1 - value.w : value.w;
        float keep = glow ? 1 : 1 - alpha / max(value.w, 1e-10);
        value.xyz = value.xyz * keep + color.xyz * alpha;
        if (glow) value.w += alpha;
    } else {
        value = PackColor(value);
    }
    target[p] = value;
    #endif
}
// FlashKernelWidth is at most 255. Each group owns 256 outputs with
// a 128-sample halo on each side, including the fractional edge taps.
// All prefix values are integers <= 512 * 255, exact even in float.
groupshared TEXEL blockSums[256];
groupshared TEXEL prefixes[512];
[numthreads(128,1,1)]
void FlashTiles(uint3 group : SV_GroupID, uint threadIndex : SV_GroupIndex) {
    bool vertical = bounds.w != 0;
    int length = vertical ? bounds.y : bounds.x;
    int2 axis = vertical ? int2(0,1) : int2(1,0);
    int tile = (int)group.x * 256;
    int2 start = vertical ? int2(group.y,tile) : int2(tile,group.y);
    int lane = (int)threadIndex;
    int first = lane * 4;
    int2 p = start + axis * (first - 128);
    TEXEL a = floor(Read(p) * 255 + 0.5);
    TEXEL b = a + floor(Read(p + axis) * 255 + 0.5);
    TEXEL c = b + floor(Read(p + axis * 2) * 255 + 0.5);
    TEXEL d = c + floor(Read(p + axis * 3) * 255 + 0.5);

    // Scan the four-tap totals using alternating halves of shared memory.
    // Every lane participates, including the padded lanes in the last tile.
    int bank = 0;
    blockSums[lane] = d;
    GroupMemoryBarrierWithGroupSync();
    [unroll] for (int stride = 1; stride < 128; stride *= 2) {
        TEXEL sum = blockSums[bank + lane];
        if (lane >= stride) sum += blockSums[bank + lane - stride];
        bank = 128 - bank;
        blockSums[bank + lane] = sum;
        GroupMemoryBarrierWithGroupSync();
    }
    TEXEL prior = blockSums[bank + lane] - d;
    prefixes[first] = prior + a;
    prefixes[first + 1] = prior + b;
    prefixes[first + 2] = prior + c;
    prefixes[first + 3] = prior + d;
    GroupMemoryBarrierWithGroupSync();

    int radius = (int)kernel.y;
    [unroll] for (int halfTile = 0; halfTile < 2; ++halfTile) {
        int pos = lane + halfTile * 128;
        if (tile + pos >= length) continue;
        int left = 128 + pos - radius - 1;
        int right = 128 + pos + radius;
        TEXEL middle = prefixes[right] - prefixes[left];
        TEXEL edges = (prefixes[left] - prefixes[left - 1]) + (prefixes[right + 1] - prefixes[right]);
        TEXEL value = floor((middle * 255 + kernel.z * edges) / (255 * kernel.w)) / 255;
        target[start + axis * pos] = saturate(value);
    }
}
// A raised gamma would make small cancellation errors visible in transparent
// gaps. Neumaier summation retains the low bits lost when a sample leaves.
void AddTap(inout TEXEL sum, inout TEXEL residual, TEXEL tap, bool compensate) {
    precise TEXEL next = sum + tap;
    if (compensate) {
        precise TEXEL error = abs(sum) >= abs(tap) ? (sum - next) + tap : (tap - next) + sum;
        residual += error;
    }
    sum = next;
}
void BlurLine(uint3 id, bool compensate) {
    bool vertical = bounds.w != 0;
    int length = vertical ? bounds.y : bounds.x;
    int count = vertical ? bounds.x : bounds.y;
    if (id.x >= (uint)count) return;
    int2 axis = vertical ? int2(0,1) : int2(1,0);
    int2 start = vertical ? int2(id.x,0) : int2(0,id.x);
    int radius = (int)floor(kernel.x);
    float fraction = kernel.x - radius;
    TEXEL sum = 0, residual = 0;
    for (int i=0; i<=min(radius,length-1); i++)
        AddTap(sum, residual, Read(start+axis*i), compensate);
    for (int pos=0; pos<length; pos++) {
        TEXEL edge = Read(start+axis*(pos-radius-1));
        TEXEL other = Read(start+axis*(pos+radius+1));
        precise TEXEL total = sum + residual;
        TEXEL value = (total + fraction * (edge + other)) / (2*kernel.x+1);
        target[start+axis*pos] = saturate(value);
        AddTap(sum, residual, -Read(start+axis*(pos-radius)), compensate);
        AddTap(sum, residual, other, compensate);
    }
}
// Select once per line, outside the sliding-window loops.
[numthreads(64,1,1)]
void Lines(uint3 id : SV_DispatchThreadID) {
    [branch] if (tint.z != 0) BlurLine(id, true);
    else BlurLine(id, false);
}
