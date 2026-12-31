struct Emitter {
    float4 bounds; // screen xy, padded width/height
    float4 cell;   // atlas xy, padding xy
    float4 kernel; // horizontal and vertical tap offsets, strength, inverse gamma
    float4 tint;   // linear for additive lights, sRGB for source-over
    float4 effect; // layer opacity, additive, first unpadded source row
};
StructuredBuffer<Emitter> emitters : register(t0);
StructuredBuffer<float> taps : register(t1);
Texture2D<float4> artwork : register(t2);
Texture2D<float> mask : register(t3);

#ifndef COMPOSITE
RWTexture2D<float> result : register(u0);
// One group shares a kernel across four rows (or columns) of 128 outputs.
// Keep the line count in sync with StageGpuGlow.Composite. The last group
// repeats its last valid input line and writes only inside its atlas cell.
groupshared float4 samples[128 + 2 * 256];
groupshared float weights[1 + 2 * 256];

[numthreads(128, 1, 1)]
void main(uint3 group : SV_GroupID, uint thread : SV_GroupIndex) {
    Emitter e = emitters[group.z];
    if (e.kernel.z == 0) return;
    int2 origin = (int2)e.cell.xy;
    int2 pad = (int2)e.cell.zw;
    int2 size = (int2)e.bounds.zw;
    int lineIndex = (int)group.y * 4;
    int base = (int)group.x * 128;
#ifdef HORIZONTAL
    int length = size.x, r = pad.x, offset = (int)e.kernel.x;
    int lines = size.y - 2 * pad.y;
    if (lineIndex >= lines || base >= length) return;
    origin.y = (int)e.effect.z + lineIndex;
    int2 axis = int2(1, 0);
#else
    int length = size.y, r = pad.y, offset = (int)e.kernel.y;
    int lines = size.x;
    if (lineIndex >= lines || base >= length) return;
    origin.x += lineIndex;
    int2 axis = int2(0, 1);
#endif
    int valid = min(4, lines - lineIndex);
    int lo = max(0, base - 2 * r);
    int hi = min(length - 2 * r, base + 128);
    int lane = (int)thread;
    for (int i = lane; i < hi - lo; i += 128) {
        float4 v;
        [unroll] for (int c = 0; c < 4; c++) {
            int delta = min(c, valid - 1);
#ifdef HORIZONTAL
            v[c] = artwork.Load(int3(origin.x + r + lo + i, origin.y + delta, 0)).a;
#else
            v[c] = mask.Load(int3(origin.x + delta, (int)e.effect.z + lo + i, 0));
#endif
        }
        samples[i] = v;
    }
    for (int j = lane; j <= 2 * r; j += 128)
        weights[j] = taps[offset + j];
    GroupMemoryBarrierWithGroupSync();
    int pos = base + lane;
    if (pos >= length) return;
    float4 sum = 0;
    // A group shares its source interval, but each output sees only taps
    // 0..2*r. Intersect the two ranges, preserving the original sum order.
    int start = pos - lo;
    int k = max(0, start - 2 * r);
    int end = min(hi - lo, start + 1);
    [loop] for (; k + 3 < end; k += 4) {
        [unroll] for (int n = 0; n < 4; n++)
            sum += samples[k + n] * weights[start - k - n];
    }
    for (; k < end; k++)
        sum += samples[k] * weights[start - k];
    [unroll] for (int c = 0; c < 4; c++)
        if (c < valid) result[origin + axis * pos + axis.yx * c] = saturate(sum[c]);
}
#else
Texture2D<float4> backdrop : register(t4);
StructuredBuffer<int> tiles : register(t5);
RWTexture2D<float4> output : register(u0);
float3 Decode(float3 v) {
    return v <= 0.04045 ? v / 12.92 : pow(max(0, (v + 0.055) / 1.055), 2.4);
}
float3 Encode(float3 v) {
    return v <= 0.0031308 ? v * 12.92 : 1.055 * pow(max(v, 0), 1.0 / 2.4) - 0.055;
}
float4 Pack(float4 v) { return floor(saturate(v) * 255 + 0.5) / 255; }

[numthreads(16, 16, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID) {
    uint w, h;
    backdrop.GetDimensions(w, h);
    if (id.x >= w || id.y >= h) return;
    uint tile = group.y * ((w + 15) / 16) + group.x;
    float4 dst = backdrop.Load(int3(id.xy, 0));
    int end = tiles[tile + 1];
    [loop] for (int i = tiles[tile]; i < end; i++) {
        Emitter e = emitters[tiles[i]];
        int2 p = (int2)id.xy - (int2)e.bounds.xy;
        if (any(p < 0) || any(p >= (int2)e.bounds.zw)) continue;
        int row = p.y - (int)e.cell.w;
        p += (int2)e.cell.xy;
        float4 src = row >= 0 && row < (int)e.bounds.w - 2 * (int)e.cell.w
            ? artwork.Load(int3(p.x, (int)e.effect.z + row, 0)) : 0;
        float a = e.kernel.z == 0 ? 0 : mask.Load(int3(p, 0));
        if (a > 0 && src.a < 1) {
            if (e.kernel.w != 1) a = pow(saturate(a), e.kernel.w);
            float light = saturate(a * e.kernel.z) * e.tint.a;
            if (e.effect.y != 0) {
                // Match transport rounding and edge occlusion in CompositeGlow.
                float coverage = Encode(light.xxx).x;
                float delta = Pack(src.a + coverage * (1 - src.a)).a - src.a;
                float energy = Decode(saturate(delta / (1 - src.a)).xxx).x;
                energy *= (1 - src.a) * e.effect.x / (1 - src.a * e.effect.x);
                float3 rgb = saturate(Encode(Decode(dst.rgb) + e.tint.rgb * energy));
                dst = Pack(float4(rgb, max(dst.a, max(rgb.r, max(rgb.g, rgb.b)))));
            } else {
                src = Pack(src + float4(e.tint.rgb, 1) * (light * (1 - src.a)));
            }
        }
        src *= e.effect.x;
        dst = Pack(src + dst * (1 - src.a));
    }
    output[id.xy] = dst;
}
#endif
