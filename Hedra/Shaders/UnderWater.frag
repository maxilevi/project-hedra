#version 330 core

!include<"Includes/CopyClamp.shader">

in vec2 UV;
uniform float Time;
uniform sampler2D Texture;
uniform vec4 Multiplier = vec4(.7, .7, .7, 1.0);
uniform float Flipped;
uniform bool ClearAlpha = false;

layout(location = 0)out vec4 OutColor;

void main(void){
    vec4 Color = texture(Texture, UV);

    OutColor = Color * Multiplier;
    if (CopyClampPasses > int(0.0) && any(notEqual(UV, clamp(UV, vec2(.001), vec2(.999)))))
    {
        vec2 size = vec2(textureSize(Texture, 0));
        vec2 cell = floor(clamp(UV, vec2(.001), vec2(.999)) * size - 0.5);
        vec2 lo = (cell + 0.5) / size;
        vec2 hi = (cell + 1.5) / size;
        CopyQuad q = CopyQuad(texture(Texture, lo) * Multiplier,
            texture(Texture, vec2(hi.x, lo.y)) * Multiplier,
            texture(Texture, vec2(lo.x, hi.y)) * Multiplier, texture(Texture, hi) * Multiplier);
        if (CopyOutputUnorm8) q = copy_unorm8(q);
        for (int i = int(0.0); i < CopyClampPasses; ++i) q = copy_clamp(q, lo, hi);
        OutColor = copy_sample(q, clamp((UV - lo) / (hi - lo), vec2(0.0), vec2(1.0)));
    }
    if (ClearAlpha) OutColor.a = 0.0;
}
