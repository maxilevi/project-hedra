#version 330 core
in vec3 StarsRay;
in vec3 SunRay;
uniform vec4 topColor;
uniform vec4 botColor;
uniform float height;
uniform samplerCube StarsMap;
uniform samplerCube SunMap;
uniform vec4 StarsFactor;
uniform vec4 SunFactor;
layout(location = 0) out vec4 OutColor;
layout(location = 1) out vec4 OutPosition;
layout(location = 2) out vec4 OutNormal;
layout(location = 3) out vec4 OutViewDepth;
vec4 blend(vec4 source, vec4 destination) {
    return source * source.a + destination * (1.0 - source.a);
}
void main() {
    vec4 color = mix(botColor, topColor, gl_FragCoord.y / height + .15);
    color = blend(texture(StarsMap, StarsRay) * StarsFactor, color);
    color = blend(texture(SunMap, SunRay) * SunFactor, color);
    OutColor = color;
    OutPosition = vec4(0.0, 0.0, 0.0, -1.0);
    OutNormal = vec4(0.0);
    OutViewDepth = vec4(0.0, 0.0, 0.0, -1.0);
}
