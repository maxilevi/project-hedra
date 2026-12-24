#version 330 core

// Mirror position Z and alpha so source-alpha blending remains identical.
layout(location = 3) out vec4 OutViewDepth;

!include<"Includes/GammaCorrection.shader">
!include<"Includes/Sky.shader">
!include<"Includes/NoiseTexture.shader">
!include<"Includes/Lighting.shader">
!include<"Includes/Surface.shader">

in vec4 raw_color;
in vec4 InPos;
in vec4 InNorm;
in float Visibility;
in vec4 Coords;
in float DitherVisibility;
in float NoiseScaling;
in vec3 base_vertex_position;
in float use_shadows;
in float shadow_quality;
in vec3 worldColor;
in vec3 skyColor;
in vec3 surfaceColor;
in vec3 unitToLight;
in vec3 ViewPosition;
in vec3 ViewNormal;
in float cloud_light;

layout(location = 0)out vec4 OutColor;
layout(location = 1)out vec4 OutPosition;
layout(location = 2)out vec4 OutNormal;

const vec2 poissonDisk[4] = vec2[](
vec2(-0.94201624, -0.39906216),
vec2(0.94558609, -0.76890725),
vec2(-0.094184101, -0.92938870),
vec2(0.34495938, 0.29387760)
);

const mat4 ditherMat = mat4(
1.0 / 17.0, 9.0 / 17.0, 3.0 / 17.0, 11.0 / 17.0,
13.0 / 17.0, 5.0 / 17.0, 15.0 / 17.0, 7.0 / 17.0,
4.0 / 17.0, 12.0 / 17.0, 2.0 / 17.0, 10.0 / 17.0,
16.0 / 17.0, 8.0 / 17.0, 14.0 / 17.0, 6.0 / 17.0
);

uniform sampler2DShadow  ShadowTex;
uniform bool Dither;
/* Far terrain: hidden where loaded chunks already cover the ground. Zero for everything else. */
uniform float InnerRadius;
uniform vec3 PlayerPosition;
const float NoShadowsFlag = -1.0;
const float NoHighlightFlag = -2.0;
const float FlagEpsilon = 0.1;

float CalculateShadows();

void main()
{
#ifndef HEDRA_NO_DISCARD
    if (Visibility < 0.005)
    {
        discard;
    }
    if (InnerRadius > 0.0 && length(base_vertex_position.xz - PlayerPosition.xz) < InnerRadius)
    {
        discard;
    }
    if (Dither)
    {
        if (DitherVisibility - ditherMat[int(gl_FragCoord.x) % 4][int(gl_FragCoord.y) % 4] < 0.0) discard;
    }
#endif

    vec3 FLightColor = calculate_lights(LightColor, InPos.xyz);
    vec3 point_light_color = diffuse(normalize(unitToLight), normalize(InNorm.xyz), FLightColor).rgb;

    // A zero fade contributes no shadow, regardless of the sampled depth.
    float ShadowVisibility = use_shadows > 0.0 && Coords.w != 0.0 ? CalculateShadows() : 1.0;
    // Clouds shade the ground the same way as other shadows: they only take the sun.
    float sunlight = ShadowVisibility * cloud_light;
    // Fine grain close by and broader mottling that carries further.
    float grain = (CalculateNoiseTex(InNorm.xyz, base_vertex_position * 0.55) - 0.62) * 0.2 * NoiseScaling;
    // Turned between octaves, so that the grid of the noise does not show.
    vec2 ground = base_vertex_position.xz + base_vertex_position.y * vec2(0.37, 0.61);
    float mottling = (soft_noise(mat2(0.8, 0.6, -0.6, 0.8) * ground * 0.11) * 0.6
        + soft_noise(mat2(0.6, -0.8, 0.8, 0.6) * ground * 0.31) * 0.4 - 0.5) * 0.3;
    // Fine texture close by, so that surfaces do not read as sheets of flat color.
    float fine = (soft_noise(mat2(0.96, 0.28, -0.28, 0.96) * ground * 1.9) * 0.45
        + soft_noise(mat2(0.28, -0.96, 0.96, 0.28) * ground * 5.3) * 0.55 - 0.5) * 0.34 * NoiseScaling * NoiseScaling;
    // Uneven layers on steep ground.
    float steep = 1.0 - smoothstep(0.35, 0.75, abs(normalize(InNorm.xyz).y));
    float layers = sin(base_vertex_position.y * 0.9 + mottling * 14.0) * 0.07 * steep * NoiseScaling;
    float detail = 1.45 * (1.0 + grain + mottling + fine + layers);
    vec3 completeColor = worldColor * sunlight + skyColor * mix(0.5, 0.95, sunlight)
        + point_light_color * surfaceColor;
    vec3 final_color = grade(linear_to_srbg(soft_clip(completeColor * detail)));
    vec4 NewColor = mix(sky_color(), vec4(final_color, raw_color.w), Visibility);

    if (Visibility < 0.005)
    {
        OutColor = NewColor;
        OutPosition = vec4(InPos.xyz, gl_FragCoord.z);
        OutNormal = vec4(0.0, 0.0, 0.0, 1.0);
    }
    else
    {
        float ditherVisibility = (Dither ? DitherVisibility : 1.0);
        OutPosition = vec4(ViewPosition, gl_FragCoord.z) * ditherVisibility;
        OutColor = NewColor;
        OutNormal = vec4(ViewNormal, 0.0) * ditherVisibility;
    }
    OutViewDepth = vec4(OutPosition.zzz, OutPosition.w);
}

float CalculateShadows()
{
    float bias = max(0.001 * (1.0 - dot(InNorm.xyz, unitToLight)), 0.0) + 0.0015;
    // A 3x3 grid of linear comparison samples has weights (1-f,1,1,f)
    // along each axis. Pair those four texels into two weighted samples.
    // The four Poisson offsets keep their full footprint with 16 reads instead of 36.
    if (shadow_quality > 1.9) {
        vec2 dimensions = vec2(textureSize(ShadowTex, 0));
        vec2 texel = 1.0 / dimensions;
        vec4 shadowCoords = Coords * vec4(.5, .5, .5, 1.0) + vec4(.5, .5, .5, 0.0);
        float refDepth = shadowCoords.z - bias;
        float lit = 0.0;
        for (int i = 0; i < 4; i++) {
            vec2 p = (shadowCoords.xy + poissonDisk[i] * texel * 2.0) * dimensions - 0.5;
            vec2 f = fract(p);
            vec2 base = floor(p);
            vec2 lowWeight = 2.0 - f;
            vec2 highWeight = 1.0 + f;
            vec2 low = (base - 1.0 + 1.0 / lowWeight + 0.5) * texel;
            vec2 high = (base + 1.0 + f / highWeight + 0.5) * texel;
            lit += texture(ShadowTex, vec3(low, refDepth)) * lowWeight.x * lowWeight.y;
            lit += texture(ShadowTex, vec3(low.x, high.y, refDepth)) * lowWeight.x * highWeight.y;
            lit += texture(ShadowTex, vec3(high.x, low.y, refDepth)) * highWeight.x * lowWeight.y;
            lit += texture(ShadowTex, vec3(high, refDepth)) * highWeight.x * highWeight.y;
        }
        return 1.0 - ((36.0 - lit) * Coords.w / 36.0) * 0.8;
    }

    vec4 ShadowCoords = Coords * vec4(.5, .5, .5, 1.0) + vec4(.5, .5, .5, 0.0);
    float shadow = 0.0;
    vec2 texelSize = 1.0 / textureSize(ShadowTex, 0);
    float samples = 0.0;
    int addedMax = shadow_quality > 1.0 ? 1 : 0;
    for (int x = -1; x < 1 + addedMax; ++x)
    {
        for (int y = -1; y < 1 + addedMax; ++y)
        {
            vec3 shadowUV = vec3(ShadowCoords.xy + vec2(x, y) * texelSize, ShadowCoords.z - bias);
            float fetch = 1.0 - texture(ShadowTex, shadowUV);
            shadow += fetch * Coords.w;
            samples += 1.0;
        }
    }
    return 1.0 - ((shadow / samples) * .8);
}
