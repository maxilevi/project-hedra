#version 330 core
in vec2 UV;
flat in vec4 TintValue;
flat in float OpacityValue;
flat in int Flags;
layout(location = 0) out vec4 OutColor;
uniform sampler2D Image0;
uniform sampler2D Image1;
uniform sampler2D Image2;
uniform sampler2D Image3;
uniform sampler2D Image4;
uniform sampler2D Image5;
uniform sampler2D Image6;
uniform sampler2D Image7;
vec4 sample_image(int index, vec2 uv, vec2 dx, vec2 dy) {
 switch(index) {
case int(0.0): return textureGrad(Image0, uv, dx, dy);
case int(1.0): return textureGrad(Image1, uv, dx, dy);
case int(2.0): return textureGrad(Image2, uv, dx, dy);
case int(3.0): return textureGrad(Image3, uv, dx, dy);
case int(4.0): return textureGrad(Image4, uv, dx, dy);
case int(5.0): return textureGrad(Image5, uv, dx, dy);
case int(6.0): return textureGrad(Image6, uv, dx, dy);
case int(7.0): return textureGrad(Image7, uv, dx, dy);
} return vec4(0.0);
}
void main() {
    bool flipped = (Flags & int(2048.0)) != int(0.0);
    vec2 uv = flipped ? vec2(clamp(UV.x, .001, .999), clamp(1.0 - UV.y, .001, .999)) : clamp(UV, vec2(.001), vec2(.999));
    vec2 dx = dFdx(uv), dy = dFdy(uv);
    vec4 color = sample_image(Flags & int(7.0), uv, dx, dy) * vec4(1.0, 1.0, 1.0, OpacityValue);
    int background = (Flags >> int(3.0)) & int(7.0);
    vec4 highlight = background == int(0.0) ? vec4(0.0) : sample_image(background, uv, dx, dy) * vec4(1.0, 1.0, 1.0, OpacityValue);
    OutColor = color + vec4(highlight.rgb, 0.0);
    if ((Flags & int(1024.0)) != int(0.0)) {
        float scale = (OutColor.r + OutColor.g + OutColor.b) / 3.0;
        OutColor = vec4(scale, scale, scale, OutColor.a) * TintValue;
    }
    if ((Flags & int(512.0)) != int(0.0)) OutColor.a = sample_image((Flags >> int(6.0)) & int(7.0), uv, dx, dy).a * OutColor.a;
}
