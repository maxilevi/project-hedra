#version 330 core
layout(location = 0) in vec2 InVertex;
uniform mat4 Sprites[32];
out vec2 UV;
flat out vec4 TintValue;
flat out float OpacityValue;
flat out int Flags;
void main() {
    mat4 data = Sprites[gl_InstanceID];
    mat2 rotation = mat2(data[1].xy, data[1].zw);
    gl_Position = vec4(rotation * InVertex * data[0].xy + data[0].zw, 0.0, 1.0);
    UV = vec2((InVertex.x + 1.0) / 2.0, 1.0 - (InVertex.y + 1.0) / 2.0);
    TintValue = data[2]; OpacityValue = data[3].x; Flags = int(data[3].y);
}
