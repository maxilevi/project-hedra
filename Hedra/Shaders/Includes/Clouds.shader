/* How dark the shade of a passing cloud is: 0.0 at night, about 0.3 at midday */
uniform float CloudShadow;

float cloud_hash(vec2 p)
{
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float cloud_noise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(cloud_hash(i), cloud_hash(i + vec2(1.0, 0.0)), f.x),
               mix(cloud_hash(i + vec2(0.0, 1.0)), cloud_hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

/* Shade of clouds drifting with the wind; blobs a few hundred units wide, evaluated per vertex. */
float cloud_shade(vec2 world, float time)
{
    vec2 p = (world + vec2(9.0, 4.0) * time) / 520.0;
    float n = cloud_noise(p) * 0.65 + cloud_noise(p * 2.3 + vec2(17.0, 5.0)) * 0.35;
    return 1.0 - CloudShadow * smoothstep(0.52, 0.68, n);
}
