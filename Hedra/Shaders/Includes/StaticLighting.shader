/* Lights a vertex for Static.frag. Included at the end of the vertex shaders that feed it. */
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
