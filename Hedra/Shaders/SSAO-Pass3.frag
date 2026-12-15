#version 330 core

!include<"Includes/CopyClamp.shader">

in vec2 TexCoords;

layout(location = 0)out vec4 OutColor;

uniform sampler2D SSAOInput;
uniform sampler2D ColorInput;
uniform sampler2D DepthInput;
uniform bool PresentDirect;

/*
 * Upsamples the half-resolution occlusion (red) with a 4x4 blur that only mixes
 * texels at a depth (green) close to this pixel's. Any 4x4 block of kernel texels
 * holds exactly one tile of the 4x4 rotation noise, so the noise averages out
 * without blurring occlusion across silhouettes.
 */
float occlusion(vec2 TexCoords) {
    vec2 UVCoords = vec2(TexCoords.x, 1.0 - TexCoords.y);
    ivec2 size = textureSize(SSAOInput, 0);
    float centreDepth = textureLod(DepthInput, TexCoords, 0.0).r;
    float tolerance = 0.04 * abs(centreDepth) + 0.1;
    ivec2 base = ivec2(floor(UVCoords * vec2(size) - 0.5)) - 1;
    float sum = 0.0;
    float weights = 0.0;
    for (int y = 0; y < 4; y++) {
        for (int x = 0; x < 4; x++) {
            vec2 s = texelFetch(SSAOInput, clamp(base + ivec2(x, y), ivec2(0), size - 1), 0).rg;
            float w = max(0.0, 1.0 - abs(s.g - centreDepth) / tolerance);
            sum += s.r * w;
            weights += w;
        }
    }
    if (weights > 0.001) return sum / weights;
    // Nothing nearby at this depth (thin features): use the nearest texel.
    return texelFetch(SSAOInput, clamp(ivec2(UVCoords * vec2(size)), ivec2(0), size - 1), 0).r;
}

vec4 compose(vec2 TexCoords) {
    float AO = occlusion(TexCoords);
    return vec4(texture(ColorInput, TexCoords).xyz, 1.0) * vec4(AO, AO, AO, 1.0);
}

float decode_unorm8(float value) {
    uint n = uint(roundEven(clamp(value, 0.0, 1.0) * 255.0));
    // Emulate the removed RGBA8 texture lookup. A reciprocal multiply rounds
    // some normalized bytes one float ULP high; these bits correct those bytes.
    const uint correction[8] = uint[](4278251720u, 4294901760u, 0u, 4294967295u, 0u, 0u, 4294967295u, 2147483647u);
    float normalized = float(n) * (1.0 / 255.0);
    return uintBitsToFloat(floatBitsToUint(normalized) - ((correction[n >> 5] >> (n & 31u)) & 1u));
}
vec4 storage_value(vec4 value) {
    return vec4(decode_unorm8(value.r), decode_unorm8(value.g), decode_unorm8(value.b), 1.0);
}

void main() {
    if (!PresentDirect) {
        OutColor = compose(TexCoords);
        return;
    }
    vec2 uv = clamp(TexCoords, vec2(.001), vec2(.999));
    if (all(equal(uv, TexCoords))) {
        // Pixel centers fold the GUI copy's vertical flip into composition.
        OutColor = storage_value(compose(vec2(gl_FragCoord.xy) / vec2(textureSize(ColorInput, 0))));
    } else {
        // The GUI clamp interpolated already quantized pixels at the borders.
        // Reconstruct those pixels before applying the texture filter weights.
        vec2 size = vec2(textureSize(ColorInput, 0));
        vec2 cell = floor(uv * size - 0.5);
        vec2 lo = (cell + 0.5) / size;
        vec2 hi = (cell + 1.5) / size;
        CopyQuad q = CopyQuad(
            storage_value(compose(vec2(lo.x, 1.0 - lo.y))), storage_value(compose(vec2(hi.x, 1.0 - lo.y))),
            storage_value(compose(vec2(lo.x, 1.0 - hi.y))), storage_value(compose(vec2(hi.x, 1.0 - hi.y))));
        vec2 weight = roundEven(clamp((uv - lo) / (hi - lo), vec2(0.0), vec2(1.0)) * 256.0) / 256.0;
        OutColor = roundEven(copy_sample(q, weight) * 4080.0) / 4080.0;
    }
    OutColor.a = 0.0;
}
