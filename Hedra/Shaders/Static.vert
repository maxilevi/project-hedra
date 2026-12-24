#version 330 core

!include<"Includes/GammaCorrection.shader">
!include<"Includes/Lighting.shader">
!include<"Includes/Highlights.shader">
!include<"Includes/Surface.shader">

layout(location = 0)in vec3 InVertex;
layout(location = 1)in vec4 InColor;
layout(location = 2)in vec3 InNormal;

float Config;
out vec4 raw_color;
out vec4 InPos;
out vec4 InNorm;
out float Visibility;
out float pass_height;
out vec4 pass_botColor;
out vec4 pass_topColor;
out vec4 Coords;
out float DitherVisibility;
out float NoiseScaling;
out vec3 base_vertex_position;
out float use_shadows;
out float shadow_quality;
/* Sun and sky light apart: shadows only take the first away. */
out vec3 worldColor;
out vec3 skyColor;
out vec3 surfaceColor;
out vec3 unitToLight;

layout(std140) uniform FogSettings {
    vec4 U_BotColor;
    vec4 U_TopColor;
    float MinDist;
    float MaxDist;
    float U_Height;
};

uniform vec3 PlayerPosition;
uniform vec4 TimeFancyShadowDistanceUseShadows;
uniform mat4 ShadowMVP;
uniform vec3 Scale;
uniform vec3 Offset;
uniform vec3 BakedOffset;
uniform mat4 TransformationMatrix;
uniform float MinDitherDistance;
uniform float MaxDitherDistance;
const float ShadowTransition = 10.0;
const float NoShadowsFlag = -1.0;
const float NoHighlightFlag = -2.0;
const float FlagEpsilon = 0.1;
void CalculateColor();

float when_neq(float x, float y)
{
    return abs(sign(x - y));
}

float when_lt(float x, float y)
{
    return max(sign(y - x), 0.0);
}

float when_ge(float x, float y)
{
    return 1.0 - when_lt(x, y);
}

float not(float x){
    return 1.0 - x;
}

vec2 Unpack(float inp, int prec)
{
    vec2 outp = vec2(0.0, 0.0);

    outp.y = mod(inp, prec);
    outp.x = floor(inp / prec);

    return outp / (prec - 1.0);
}

void main()
{
    vec4 linear_color = srgb_to_linear(InColor);
    Config = InColor.a;
    vec4 Vertex = vec4((InVertex + BakedOffset) * Scale + Offset, 1.0);
    base_vertex_position = Vertex.xyz;

    float config_set = when_ge(InColor.a, 0.0) * TimeFancyShadowDistanceUseShadows.y;
    vec2 Unpacked = Unpack(InColor.a, int(2048.0));
    float Addon = config_set * (cos(TimeFancyShadowDistanceUseShadows.x + Unpacked.y * 8.0) + 0.8) * 0.715 * Unpacked.x;

    float invert_uk = when_lt(Unpacked.y, 0.5);
    Vertex.x += invert_uk * Addon * Scale.x;
    Vertex.z -= invert_uk * Addon * Scale.z;
    Vertex.x -= not(invert_uk) * Addon * Scale.x;
    Vertex.z += not(invert_uk) * Addon * Scale.z;

    pass_height = U_Height;
    pass_botColor = U_BotColor;
    pass_topColor = U_TopColor;

    float DistanceToCamera = length(vec3(PlayerPosition - Vertex.xyz).xz);
    Visibility = clamp((MaxDist - DistanceToCamera) / (MaxDist - MinDist), 0.0, 1.0);
    DitherVisibility = clamp((MaxDitherDistance - DistanceToCamera) / (MaxDitherDistance - MinDitherDistance), 0.0, 1.0);
    NoiseScaling = clamp((384.0 - DistanceToCamera) / (384.0 - 24.0), 0.0, 1.0);

    Vertex = TransformationMatrix * Vertex;
    gl_Position = _modelViewProjectionMatrix * Vertex;

    use_shadows = when_neq(TimeFancyShadowDistanceUseShadows.w, 0.0) * when_neq(InColor.a, NoShadowsFlag);
    shadow_quality = TimeFancyShadowDistanceUseShadows.w;
    float ShadowDist = DistanceToCamera - (TimeFancyShadowDistanceUseShadows.z - ShadowTransition);
    ShadowDist /= ShadowTransition;
    Coords = use_shadows * ShadowMVP * vec4(InVertex, 1.0);
    Coords.w = use_shadows * clamp(1.0 - ShadowDist, 0.0, 1.0);

    InPos = Vertex;
    InNorm = vec4(InNormal, 1.0);
    raw_color = linear_color;
    unitToLight = normalize(LightPosition);
    CalculateColor();
}

void CalculateColor()
{
    //Lighting
    vec3 unitNormal = normalize(InNorm.xyz);
    vec3 unitToCamera = normalize((inverse(_modelViewMatrix) * vec4(0.0, 0.0, 0.0, 1.0)).xyz - InPos.xyz);

    vec4 InputColor = vec4(raw_color.xyz, 1.0);
    if (Config - NoHighlightFlag > FlagEpsilon)
    {
        InputColor = apply_highlights(InputColor, InPos.xyz);
    }

    /* Large soft patches of warmer and cooler, lighter and darker ground. */
    float patches = soft_noise(base_vertex_position.xz * 0.018) * 0.65 + soft_noise(base_vertex_position.zx * 0.06) * 0.35;
    InputColor.rgb *= mix(vec3(0.8, 0.93, 0.95), vec3(1.2, 1.08, 0.88), patches);
    /* Steep sides are a little darker than the tops. */
    InputColor.rgb *= mix(0.84, 1.04, smoothstep(0.2, 0.9, unitNormal.y));

    Ambient += Config - NoShadowsFlag < FlagEpsilon ? 0.25 : 0.0;
    float edge = edge_light(unitToCamera, unitNormal);
    surfaceColor = InputColor.rgb;
    worldColor = sun_light(unitToLight, unitNormal, LightColor, 0.0) * InputColor.rgb;
    skyColor = sky_light(unitNormal, LightColor) * InputColor.rgb
        + mix(InputColor.rgb, vec3(0.7, 0.88, 1.0), 0.15) * LightColor * edge * 0.14;
    /* Leaves and grass let light through when the sun is behind them. */
    float leaf = when_ge(Config, 0.0);
    float through = pow(max(dot(-unitToCamera, unitToLight), 0.0), 2.0);
    worldColor += leaf * through * InputColor.rgb * vec3(1.1, 1.05, 0.5) * LightColor * 0.45;
}