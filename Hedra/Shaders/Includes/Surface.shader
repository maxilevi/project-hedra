/* Shared look of lit surfaces. Needs Lighting.shader. Sun and sky light stay apart, so that shadows only take the
 * sun away and keep the cool light of the sky instead of turning black. */

float daylight(vec3 LColor)
{
    return smoothstep(0.25, 0.8, dot(LColor, vec3(0.2126, 0.7152, 0.0722)));
}

vec3 sun_light(vec3 unitToLight, vec3 unitNormal, vec3 LColor, float wrap)
{
    vec3 tint = mix(vec3(1.0), vec3(1.12, 1.0, 0.82), daylight(LColor));
    float facing = (dot(unitNormal, unitToLight) + wrap) / (1.0 + wrap);
    return LColor * tint * max(facing, Ambient) * 0.64;
}

vec3 sky_light(vec3 unitNormal, vec3 LColor)
{
    float up = unitNormal.y * 0.5 + 0.5;
    /* Blue from above, a little warm light bounced from the ground below. */
    vec3 tint = mix(vec3(1.0), mix(vec3(1.05, 0.96, 0.8), vec3(0.76, 0.92, 1.2), up), daylight(LColor));
    return LColor * tint * mix(0.13, 0.27, up);
}

/* Light bent around the outline of a surface, mostly from the sky. */
float edge_light(vec3 unitToCamera, vec3 unitNormal)
{
    float edge = 1.0 - clamp(dot(unitToCamera, unitNormal), 0.0, 1.0);
    return edge * edge * edge * (0.45 + 0.55 * (unitNormal.y * 0.5 + 0.5));
}

float highlight(vec3 unitToLight, vec3 unitToCamera, vec3 unitNormal, float sharpness)
{
    vec3 halfway = normalize(unitToLight + unitToCamera);
    return pow(max(dot(unitNormal, halfway), 0.0), sharpness);
}

/* Rolls bright colours off instead of clipping them, which would flatten them into one neon tone. */
vec3 soft_clip(vec3 color)
{
    const float knee = 0.6;
    float peak = max(color.r, max(color.g, color.b));
    if (peak <= knee) return color;
    float rolled = knee + (1.0 - knee) * (1.0 - exp(-(peak - knee) / (1.0 - knee)));
    vec3 scaled = color * rolled / peak;
    return mix(scaled, vec3(rolled), clamp((peak - 1.0) * 0.18, 0.0, 0.5));
}

float hash21(vec2 p)
{
    p = fract(p * vec2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return fract((p.x + p.y) * p.x);
}

/* Smooth noise from zero to one with features about one unit wide. */
float soft_noise(vec2 p)
{
    vec2 cell = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(cell), hash21(cell + vec2(1.0, 0.0)), f.x),
        mix(hash21(cell + vec2(0.0, 1.0)), hash21(cell + vec2(1.0, 1.0)), f.x), f.y);
}
