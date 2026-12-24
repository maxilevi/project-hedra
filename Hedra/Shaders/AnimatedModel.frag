#version 330 core

// Mirror position Z and alpha so source-alpha blending remains identical.
layout(location = 3) out vec4 OutViewDepth;
!include<"Includes/GammaCorrection.shader">
!include<"Includes/Sky.shader">
!include<"Includes/Shadows.shader">
!include<"Includes/NoiseTexture.shader">
!include<"Includes/Lighting.shader">
!include<"Includes/Surface.shader">

in vec3 base_vertex_position;
in vec4 pass_color;
in vec3 pass_normal;
in float pass_visibility;
in vec3 pass_position;
in vec4 pass_coords;

layout(location = 0)out vec4 out_colour;
layout(location = 1)out vec4 out_position;
layout(location = 2)out vec4 out_normal;

uniform bool UseFog;
uniform bool UseShadows;
uniform bool UseNoise;
uniform vec4 Tint;
uniform float Alpha;
uniform bool Outline;
uniform vec4 OutlineColor;
uniform float Time;
/* Shine, gel and glow. */
uniform vec4 Material;
/* Replaces the colours of the model by the amount in its alpha. */
uniform vec4 MaterialColor;
uniform float ModelHeight;
/* Where the feet are. */
uniform vec3 ModelPosition;
uniform float MaterialTime;
const float bias = 0.005;

/* How much of a ball inside the body the line of sight goes through, from zero to one. */
float ball_inside(vec3 center, float radius, vec3 unitToCamera)
{
    vec3 offset = center - pass_position;
    float depth = dot(offset, -unitToCamera);
    float miss = length(offset + unitToCamera * depth);
    return smoothstep(radius, radius * 0.45, miss) * smoothstep(0.0, radius * 0.5, depth + radius * 0.5);
}

vec3 gel(vec3 albedo, vec3 lit, vec3 unitToLight, vec3 unitToCamera, vec3 unitNormal, float height, float lightAmount)
{
    /* Thick in the middle and thin at the edges: deep and saturated inside, bright where light gets through. */
    float thin = 1.0 - clamp(dot(unitToCamera, unitNormal), 0.0, 1.0);
    vec3 deep = albedo * albedo * 0.7 + albedo * 0.1;
    vec3 pale = mix(albedo, vec3(1.0), 0.16);
    vec3 body = mix(deep, albedo, 0.3 + 0.35 * height + 0.35 * thin) * (lit + 0.15 * lightAmount);

    /* Light entering from the far side comes out at the thin parts. */
    float through = pow(clamp(dot(-unitToLight, unitToCamera) * 0.5 + 0.5, 0.0, 1.0), 2.0);
    body += pale * lightAmount * (pow(thin, 2.5) * 0.6 + through * 0.12);

    /* A glowing core and bubbles that rise through the body. */
    float size = ModelHeight;
    vec3 middle = ModelPosition + vec3(0.0, size * 0.42, 0.0);
    float pulse = 1.0 + 0.12 * sin(MaterialTime * 2.4 + ModelPosition.x);
    float core = ball_inside(middle, size * 0.24 * pulse, unitToCamera);
    /* Never fully dark, so that it can be seen at night. */
    vec3 bright = albedo / max(max(albedo.r, max(albedo.g, albedo.b)), 0.05);
    body = mix(body, mix(bright, vec3(1.0), 0.18) * (0.3 + 0.8 * lightAmount), core * 0.75);
    for (int i = int(0.0); i < int(6.0); i++)
    {
        float index = float(i);
        float rise = fract(MaterialTime * (0.09 + index * 0.013) + index * 0.37);
        float angle = index * 2.4 + rise * 1.7;
        vec3 center = ModelPosition + vec3(cos(angle), 0.0, sin(angle)) * size * 0.27 * (1.0 - rise * 0.5)
            + vec3(0.0, size * (0.08 + rise * 0.75), 0.0);
        float fade = smoothstep(0.0, 0.15, rise) * smoothstep(1.0, 0.8, rise);
        float bubble = ball_inside(center, size * (0.045 + 0.012 * mod(index, 3.0)), unitToCamera);
        /* Brighter around the outside, like a real bubble. */
        body += pale * lightAmount * fade * bubble * (1.15 - bubble) * 1.1;
    }
    return body;
}

vec3 shade(float shadow, float grain)
{
    vec3 unitNormal = normalize(pass_normal);
    vec3 unitToLight = normalize(LightPosition);
    vec3 unitToCamera = normalize((inverse(_modelViewMatrix) * vec4(0.0, 0.0, 0.0, 1.0)).xyz - pass_position);
    vec3 albedo = mix(pass_color.rgb, MaterialColor.rgb, MaterialColor.a);
    /* Pure black hides every shape. */
    albedo = max(albedo, vec3(0.012, 0.012, 0.016));
    float height = clamp((pass_position.y - ModelPosition.y) / max(ModelHeight, 0.1), 0.0, 1.0);

    /* Jelly has no hard faces, so round it off around the middle of the body. */
    vec3 round = pass_position - ModelPosition - vec3(0.0, ModelHeight * 0.4, 0.0);
    unitNormal = normalize(mix(unitNormal, normalize(round + vec3(0.0, 0.001, 0.0)), Material.y * 0.72));

    vec3 sun = sun_light(unitToLight, unitNormal, LightColor, mix(0.25, 0.7, Material.y)) * shadow;
    vec3 sky = sky_light(unitNormal, LightColor);
    /* Less light reaches the parts close to the ground. */
    float grounding = mix(0.5, 1.0, smoothstep(0.0, 0.45, height));
    vec3 points = diffuse(unitToLight, unitNormal, calculate_lights(LightColor, pass_position)).rgb;
    vec3 lit = (sun * mix(1.0, grounding, 0.5) + sky * grounding * 0.88) * 1.36 + points;

    float lightAmount = dot(LightColor, vec3(0.333)) * mix(0.45, 1.0, shadow);
    vec3 color = albedo * lit * (1.0 + grain);
    if (Material.y > 0.0)
    {
        color = mix(color, gel(albedo, lit, unitToLight, unitToCamera, unitNormal, height, lightAmount), Material.y);
    }

    float edge = edge_light(unitToCamera, unitNormal);
    color += mix(albedo, vec3(0.75, 0.9, 1.0), 0.3) * edge * lightAmount * 0.22;

    /* A tight glint over a broad sheen. */
    float glint = highlight(unitToLight, unitToCamera, unitNormal, 90.0) * 1.6
        + highlight(unitToLight, unitToCamera, unitNormal, 14.0) * 0.3;
    color += LightColor * mix(vec3(1.0), albedo, 0.25) * glint * Material.x * shadow;

    /* The sky mirrored on shiny surfaces, which also works in the shade. */
    float mirrored = smoothstep(0.05, 0.85, reflect(-unitToCamera, unitNormal).y);
    float facing = clamp(dot(unitToCamera, unitNormal), 0.0, 1.0);
    color += vec3(0.62, 0.84, 1.0) * lightAmount * Material.x * mirrored * mix(0.42, 0.07, facing) * (1.0 - 0.6 * Material.y);

    /* Spirits shine by themselves, mostly along their outline. */
    vec3 spirit = mix(albedo, vec3(0.35, 0.8, 1.0), 0.6);
    float pulse = 0.85 + 0.15 * sin(MaterialTime * 2.2 + pass_position.y);
    color += spirit * Material.z * pulse * (0.1 + 1.4 * edge);
    return color;
}

void main(void)
{
    if (UseFog && pass_visibility < 0.005 || pass_color.a <= 0.0)
    {
        discard;
    }
    float grain = (CalculateNoiseTex(pass_normal, base_vertex_position) - 0.62) * 0.22;
    float ShadowVisibility = UseShadows ? simple_apply_shadows(pass_coords, bias) : 1.0;
    vec4 new_color = vec4(shade(ShadowVisibility, grain), pass_color.a) * Tint;
    new_color = vec4(grade(linear_to_srbg(soft_clip(new_color.xyz))), new_color.w);
    new_color = clamp(new_color, vec4(0.0), vec4(1.0));

    if (Outline)
    {
        new_color += vec4(pass_color.xyz, -1.0) * .5;
    }

    if (UseFog)
    {
        vec4 NewColor = mix(sky_color(), new_color, pass_visibility);
        out_colour = vec4(NewColor.xyz, new_color.w);
    }
    else
    {
        out_colour = vec4(new_color.xyz, new_color.w);
    }

    if (Outline)
    {
        vec3 unitToCamera = normalize((inverse(_modelViewMatrix) * vec4(0.0, 0.0, 0.0, 1.0)).xyz - pass_position);
        float outlineDot = max(0.4, 1.0 - dot(pass_normal, unitToCamera));
        out_colour = outlineDot * (cos(Time * (pass_position.x + pass_position.z) * 0.001)) * OutlineColor * Alpha;
        out_position = vec4(0.0, 0.0, 0.0, 0.0);
        out_normal = vec4(0.0, 0.0, 0.0, 0.0);
    }
    else
    {
        mat3 mat = mat3(transpose(inverse(_modelViewMatrix)));
        vec3 transformed_position =  (_modelViewMatrix * vec4(pass_position, 1.0)).xyz;
        out_position = vec4(transformed_position, gl_FragCoord.z) * Alpha;
        out_normal = vec4(mat * pass_normal, 0.0) * Alpha;
    }
    OutViewDepth = vec4(out_position.zzz, out_position.w);
}
