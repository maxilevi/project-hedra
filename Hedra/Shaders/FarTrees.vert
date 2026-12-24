#version 330 core

!include<"Includes/GammaCorrection.shader">
!include<"Includes/Lighting.shader">
!include<"Includes/Highlights.shader">

layout(location = 0)in vec3 InVertex;
layout(location = 1)in vec4 InColor;
layout(location = 2)in vec3 InNormal;
/* Far trees: one shared unit tree mesh drawn per instance. InColor of the mesh holds the vertex's part in b
 * (0.0 trunk, 1.0 conifer cone, 2.0 broadleaf crown) and a shade in g; per instance: */
layout(location = 3)in vec4 InGround; /* xyz base of the trunk, w tree height */
layout(location = 4)in vec4 InLeaf; /* rgb leaf colour, a rotation around y */
layout(location = 5)in vec4 InWood; /* rgb wood colour, a = crown radius (fraction of height) + 10 * shape */
uniform float TreeScale; /* above 1.0 for far tiles that draw only some of their trees */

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
out vec3 worldColor;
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
vec3 CalculateColor();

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
    float shape = floor(InWood.a / 10.0);
    float crown = InWood.a - shape * 10.0;
    float part = InColor.b;
    /* Bare trees (shape 0.0) are only a trunk; the others keep the trunk and their own crown. */
    float keep = part < 0.5 ? 1.0 : (abs(part - shape) < 0.5 ? 1.0 : 0.0);
    /* Trunk height and radius as fractions of the tree height, by shape. */
    float trunkTop = shape < 0.5 ? 0.85 : (shape < 1.5 ? 0.25 : 0.5);
    float trunkRadius = shape < 0.5 ? 0.04 : 0.05;
    float height = InGround.w * TreeScale;
    vec3 size = part < 0.5
        ? vec3(trunkRadius, trunkTop, trunkRadius) * height
        : vec3(crown, 1.0, crown) * height;
    size *= keep;
    float c = cos(InLeaf.a);
    float s = sin(InLeaf.a);
    mat3 rotation = mat3(c, 0.0, -s, 0.0, 1.0, 0.0, s, 0.0, c);
    vec3 tree_vertex = InGround.xyz + rotation * (InVertex * size);
    vec3 tree_normal = normalize(rotation * (InNormal / max(size, vec3(0.0001))));
    vec3 tree_color = (part < 0.5 ? InWood.rgb : InLeaf.rgb) * InColor.g;

    vec4 linear_color = srgb_to_linear(vec4(tree_color, 0.0));
    Config = 0.0;
    vec4 Vertex = vec4((tree_vertex + BakedOffset) * Scale + Offset, 1.0);
    base_vertex_position = Vertex.xyz;

    float config_set = when_ge(Config, 0.0) * TimeFancyShadowDistanceUseShadows.y;
    vec2 Unpacked = Unpack(Config, int(2048.0));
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

    use_shadows = when_neq(TimeFancyShadowDistanceUseShadows.w, 0.0) * when_neq(Config, NoShadowsFlag);
    shadow_quality = TimeFancyShadowDistanceUseShadows.w;
    float ShadowDist = DistanceToCamera - (TimeFancyShadowDistanceUseShadows.z - ShadowTransition);
    ShadowDist /= ShadowTransition;
    Coords = use_shadows * ShadowMVP * vec4(tree_vertex, 1.0);
    Coords.w = use_shadows * clamp(1.0 - ShadowDist, 0.0, 1.0);

    InPos = Vertex;
    InNorm = vec4(tree_normal, 1.0);
    raw_color = linear_color;
    unitToLight = normalize(LightPosition);
    worldColor = CalculateColor();
}

vec3 CalculateColor()
{
    //Lighting
    vec3 unitNormal = normalize(InNorm.xyz);
    vec3 unitToCamera = normalize((inverse(_modelViewMatrix) * vec4(0.0, 0.0, 0.0, 1.0)).xyz - InPos.xyz);

    vec4 InputColor = vec4(raw_color.xyz, 1.0);
    if (Config - NoHighlightFlag > FlagEpsilon)
    {
        InputColor = apply_highlights(InputColor, InPos.xyz);
    }

    Ambient += Config - NoShadowsFlag < FlagEpsilon ? 0.25 : 0.0;
    vec4 Rim = rim(InputColor.rgb, LightColor, unitToCamera, unitNormal);
    vec4 Diffuse = diffuse(unitToLight, unitNormal, LightColor);
    vec4 realColor = Rim + Diffuse * InputColor;

    return realColor.xyz;
}