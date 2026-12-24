#version 330 core

!include<"Includes/ViewPosition.shader">

// Ambient occlusion at half resolution. Looks at the surfaces around each pixel and darkens it by how far
// they rise above its own surface. Every sample adds a smooth amount, instead of being either in or out,
// so there is no speckle on slopes and no jump where the depth changes.

in vec2 TexCoords;

uniform sampler2D SampleDepth;
uniform sampler2D Normal2;
uniform mat4 Projection;

layout(location = 0) out vec4 Color;

const float sample_count = 20.0;
// Reach in world units.
const float radius = 5.0;
// Largest reach on the screen, as a fraction of its height. Keeps close objects from sampling all over it.
const float max_reach = 0.18;
const float strength = 3.2;
// Neighbours that rise less than this (sine of the angle) are ignored: it hides the facets of low poly ground.
const float angle_bias = 0.14;
const float fade_start = 160.0;
const float fade_end = 420.0;
const float golden_angle = 2.3999632;
const float tau = 6.2831853;

// Every pixel of a tile of four by four gets another rotation. The composition averages whole tiles.
const float rotations[16] = float[](
0.0, 8.0, 2.0, 10.0,
12.0, 4.0, 14.0, 6.0,
3.0, 11.0, 1.0, 9.0,
15.0, 7.0, 13.0, 5.0
);

void main()
{
    vec2 size = vec2(textureSize(SampleDepth, int(0.0)));
    // Half resolution pixel centers land exactly between two texels. Step off the border, or rounding would
    // pick a different side from pixel to pixel.
    ivec2 texel = ivec2(clamp(TexCoords * size - 0.25, vec2(0.0), size - 1.0));
    float depth = texelFetch(SampleDepth, texel, int(0.0)).r;
    // Green carries the depth for the composition.
    Color = vec4(1.0, depth, 0.0, 1.0);

    vec4 normalSample = texelFetch(Normal2, texel, int(0.0));
    // The sky, water, particles, outlines and meshes that opt out are left alone. Most write no normal.
    if (depth >= 0.0 || normalSample.a > 0.0 || dot(normalSample.rgb, normalSample.rgb) < 0.000001 || -depth > fade_end) return;

    vec3 normal = normalize(normalSample.rgb);
    vec2 center = (vec2(texel) + 0.5) / size;
    vec3 position = view_position_from_depth(center, depth, Projection);

    vec2 reach = vec2(Projection[0].x, Projection[1].y) * radius * 0.5 / -depth;
    reach *= min(1.0, max_reach / reach.y);

    ivec2 tile = ivec2(gl_FragCoord.xy) & int(3.0);
    float turn = rotations[tile.y * int(4.0) + tile.x] / 16.0;
    float spread = fract(turn * 16.0 * 0.618034);

    float occlusion = 0.0;
    float count = 0.0;
    for (float i = 0.0; i < sample_count; i++)
    {
        float distance_ratio = (i + 0.15 + spread * 0.85) / sample_count;
        float angle = i * golden_angle + turn * tau;
        vec2 uv = center + vec2(cos(angle), sin(angle)) * distance_ratio * reach;
        // Nothing is known outside of the screen: leave it out instead of counting it as open.
        if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) continue;
        count += 1.0;

        ivec2 other = ivec2(uv * size);
        float other_depth = texelFetch(SampleDepth, other, int(0.0)).r;
        if (other == texel || other_depth >= 0.0) continue;
        vec3 offset = view_position_from_depth((vec2(other) + 0.5) / size, other_depth, Projection) - position;
        float squared = dot(offset, offset);
        float falloff = max(1.0 - squared / (radius * radius), 0.0);
        float rise = dot(offset, normal) / sqrt(squared + 0.0001);
        occlusion += falloff * max(rise - angle_bias, 0.0) / (1.0 - angle_bias);
    }

    float amount = clamp(strength * occlusion / max(count, 1.0), 0.0, 0.85);
    Color.r = 1.0 - amount * (1.0 - smoothstep(fade_start, fade_end, -depth));
}
