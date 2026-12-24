#version 330 core

in vec2 UV;

uniform sampler2D Reflections;

layout(location = 0) out vec4 OutColor;

// Blended additively onto the final image: adds the reflections without a copy.
void main(void)
{
    vec2 TexCoords = vec2(clamp(UV.x, 0.001, 0.999), clamp(UV.y, 0.001, 0.999));
    OutColor = vec4(texture(Reflections, TexCoords).rgb, 0.0);
}
