#version 330 core

// Mirror position Z and alpha so source-alpha blending remains identical.
layout(location = 3) out vec4 OutViewDepth;

layout(location = 0)out vec4 OutColor;
layout(location = 1)out vec4 OutPosition;
layout(location = 2)out vec4 OutNormal;

in vec4 Color;

void main(){
    OutColor = vec4(Color);
    OutPosition = vec4(0.0, 0.0, 0.0, gl_FragCoord.z);
    OutNormal = vec4(0.0, 0.0, 0.0, 0.0);
    OutViewDepth = vec4(OutPosition.zzz, OutPosition.w);
}