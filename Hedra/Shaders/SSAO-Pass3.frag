#version 330 core

!include<"Includes/CopyClamp.shader">

in vec2 TexCoords;

layout(location = 0)out vec4 OutColor;

uniform sampler2D SSAOInput;
uniform sampler2D ColorInput;
uniform bool PresentDirect;

vec4 compose(vec2 TexCoords) {
    vec2 UVCoords = vec2(TexCoords.x, 1.0-TexCoords.y);
    vec2 texelSize = 1.0 / vec2(textureSize(SSAOInput, 0));
    // At matching input/output pixel centers, each linear sample averages a
    // 2x2 block. These four blocks cover the original [-2, 1] box filter.
    float AO = (
        texture(SSAOInput, UVCoords + vec2(-1.5, -1.5) * texelSize).r +
        texture(SSAOInput, UVCoords + vec2(-1.5, 0.5) * texelSize).r +
        texture(SSAOInput, UVCoords + vec2(0.5, -1.5) * texelSize).r +
        texture(SSAOInput, UVCoords + vec2(0.5, 0.5) * texelSize).r) * 0.25;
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
