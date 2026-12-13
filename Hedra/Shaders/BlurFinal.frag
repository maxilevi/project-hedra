#version 330 core

!include<"Includes/CopyClamp.shader">

layout(location = 0)out vec4 FragColor;

uniform sampler2D s_texture;

in vec2 v_texCoord;
in vec2 v_blurTexCoords[14];

vec4 blur_at(vec2 uv)
{
    vec4 result = vec4(0.0, 0.0, 0.0, 1.0);
    result += texture(s_texture, uv + (v_blurTexCoords[0] - v_texCoord))*0.0044299121055113265;
    result += texture(s_texture, uv + (v_blurTexCoords[1] - v_texCoord))*0.00895781211794;
    result += texture(s_texture, uv + (v_blurTexCoords[2] - v_texCoord))*0.0215963866053;
    result += texture(s_texture, uv + (v_blurTexCoords[3] - v_texCoord))*0.0443683338718;
    result += texture(s_texture, uv + (v_blurTexCoords[4] - v_texCoord))*0.0776744219933;
    result += texture(s_texture, uv + (v_blurTexCoords[5] - v_texCoord))*0.115876621105;
    result += texture(s_texture, uv + (v_blurTexCoords[6] - v_texCoord))*0.147308056121;
    result += texture(s_texture, clamp(uv, vec2(.001, .001), vec2(.999, .999)))*0.159576912161;
    result += texture(s_texture, uv + (v_blurTexCoords[7] - v_texCoord))*0.147308056121;
    result += texture(s_texture, uv + (v_blurTexCoords[8] - v_texCoord))*0.115876621105;
    result += texture(s_texture, uv + (v_blurTexCoords[9] - v_texCoord))*0.0776744219933;
    result += texture(s_texture, uv + (v_blurTexCoords[10] - v_texCoord))*0.0443683338718;
    result += texture(s_texture, uv + (v_blurTexCoords[11] - v_texCoord))*0.0215963866053;
    result += texture(s_texture, uv + (v_blurTexCoords[12] - v_texCoord))*0.00895781211794;
    result += texture(s_texture, uv + (v_blurTexCoords[13] - v_texCoord))*0.0044299121055113265;
    return result;
}

vec4 blur_original()
{
    vec4 result = vec4(0.0, 0.0, 0.0, 1.0);
    result += texture(s_texture, v_blurTexCoords[0])*0.0044299121055113265;
    result += texture(s_texture, v_blurTexCoords[1])*0.00895781211794;
    result += texture(s_texture, v_blurTexCoords[2])*0.0215963866053;
    result += texture(s_texture, v_blurTexCoords[3])*0.0443683338718;
    result += texture(s_texture, v_blurTexCoords[4])*0.0776744219933;
    result += texture(s_texture, v_blurTexCoords[5])*0.115876621105;
    result += texture(s_texture, v_blurTexCoords[6])*0.147308056121;
    result += texture(s_texture, clamp(v_texCoord, vec2(.001, .001), vec2(.999, .999)))*0.159576912161;
    result += texture(s_texture, v_blurTexCoords[7])*0.147308056121;
    result += texture(s_texture, v_blurTexCoords[8])*0.115876621105;
    result += texture(s_texture, v_blurTexCoords[9])*0.0776744219933;
    result += texture(s_texture, v_blurTexCoords[10])*0.0443683338718;
    result += texture(s_texture, v_blurTexCoords[11])*0.0215963866053;
    result += texture(s_texture, v_blurTexCoords[12])*0.00895781211794;
    result += texture(s_texture, v_blurTexCoords[13])*0.0044299121055113265;
    return result;
}

void main()
{
    FragColor = blur_original();
    if (CopyClampPasses > int(0.0) && any(notEqual(v_texCoord, clamp(v_texCoord, vec2(.001), vec2(.999)))))
    {
        vec2 size = vec2(textureSize(s_texture, 0));
        vec2 cell = floor(clamp(v_texCoord, vec2(.001), vec2(.999)) * size - 0.5);
        vec2 lo = (cell + 0.5) / size;
        vec2 hi = (cell + 1.5) / size;
        CopyQuad q = CopyQuad(blur_at(lo), blur_at(vec2(hi.x, lo.y)),
                              blur_at(vec2(lo.x, hi.y)), blur_at(hi));
        // The first removed GUI pass wrote RGBA8; its following copy used a
        // float intermediate before the final RGBA8 target.
        for (int i = int(0.0); i < CopyClampPasses; ++i)
        {
            q = copy_clamp(q, lo, hi);
            if (i == int(0.0) && CopyOutputUnorm8) q = copy_unorm8(q);
        }
        FragColor = copy_sample(q, clamp((v_texCoord - lo) / (hi - lo), vec2(0.0), vec2(1.0)));
    }
    FragColor.a = 0.0;
}
