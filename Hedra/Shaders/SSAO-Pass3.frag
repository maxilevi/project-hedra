#version 330 core

!include<"Includes/CopyClamp.shader">

in vec2 TexCoords;

layout(location = 0)out vec4 OutColor;

uniform sampler2D SSAOInput;
uniform sampler2D ColorInput;
uniform sampler2D DepthInput;
uniform bool PresentDirect;

// Depth change per texel towards the side where it changes least, so that edges are not mistaken for slopes.
float slope(float center, float before, float after)
{
    float a = center - before;
    float b = after - center;
    return abs(a) < abs(b) ? a : b;
}

// Averages exactly one four by four tile of the half resolution occlusion, whose rotations cancel out within it.
// The window slides with the pixel (its border texels count partially) to stay smooth when upsampling. Only texels
// on the same surface as this pixel count, so occlusion does not leak over silhouettes.
float occlusion(vec2 TexCoords)
{
    ivec2 fullSize = textureSize(DepthInput, int(0.0));
    ivec2 last = fullSize - int(1.0);
    ivec2 pixel = clamp(ivec2(TexCoords * vec2(fullSize)), ivec2(0.0), last);
    float depth = texelFetch(DepthInput, pixel, int(0.0)).r;
    if (depth >= 0.0) return 1.0;

    ivec2 right = ivec2(1.0, 0.0);
    ivec2 up = ivec2(0.0, 1.0);
    vec2 gradient = vec2(
        slope(depth, texelFetch(DepthInput, max(pixel - right, ivec2(0.0)), int(0.0)).r, texelFetch(DepthInput, min(pixel + right, last), int(0.0)).r),
        slope(depth, texelFetch(DepthInput, max(pixel - up, ivec2(0.0)), int(0.0)).r, texelFetch(DepthInput, min(pixel + up, last), int(0.0)).r));

    // The occlusion is stored upside down relative to the scene.
    vec2 UVCoords = vec2(TexCoords.x, 1.0 - TexCoords.y);
    ivec2 size = textureSize(SSAOInput, int(0.0));
    vec2 scale = vec2(fullSize) / vec2(size) * vec2(1.0, -1.0);
    vec2 place = UVCoords * vec2(size) - 0.5;
    vec2 base = floor(place + 0.5);
    vec2 part = place + 0.5 - base;
    float tolerance = 0.012 * -depth + 0.12;

    float sum = 0.0;
    float weights = 0.0;
    for (float y = -2.0; y <= 2.0; y++)
    {
        for (float x = -2.0; x <= 2.0; x++)
        {
            vec2 cell = base + vec2(x, y);
            vec2 texel = texelFetch(SSAOInput, ivec2(clamp(cell, vec2(0.0), vec2(size) - 1.0)), int(0.0)).rg;
            float expected = depth + dot(gradient, (cell - place) * scale);
            vec2 border = mix(vec2(1.0), vec2(1.0) - part, equal(vec2(x, y), vec2(-2.0)));
            border *= mix(vec2(1.0), part, equal(vec2(x, y), vec2(2.0)));
            float weight = border.x * border.y * max(1.0 - abs(texel.g - expected) / tolerance, 0.0);
            sum += texel.r * weight;
            weights += weight;
        }
    }
    // Thin things can fall between the half resolution texels. No occlusion is better than somebody else's.
    return weights > 0.01 ? sum / weights : 1.0;
}

// Light bounces between bright surfaces, so their corners get more saturated instead of gray.
vec3 occlude(vec3 color, float visibility)
{
    vec3 a = 2.0404 * color - 0.3324;
    vec3 b = -4.7951 * color + 0.6417;
    vec3 c = 2.7552 * color + 0.6903;
    vec3 bounced = max(vec3(visibility), ((visibility * a + b) * visibility + c) * visibility);
    return color * min(mix(vec3(visibility), bounced, 0.35), vec3(1.0));
}

vec4 compose(vec2 TexCoords)
{
    vec3 color = texture(ColorInput, TexCoords).xyz;
    return vec4(occlude(clamp(color, 0.0, 1.0), occlusion(TexCoords)), 1.0);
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
