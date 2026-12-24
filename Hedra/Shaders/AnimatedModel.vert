#version 330 core

!include<"Includes/GammaCorrection.shader">

const int MAX_JOINTS = 64;//max joints allowed in a skeleton
const int MAX_WEIGHTS = 3;//max number of joints that can affect a vertex

layout(location = 0)in vec3 in_position;
layout(location = 1)in vec3 in_color;
layout(location = 2)in vec3 in_normal;
layout(location = 3)in vec3 in_jointIndices;
layout(location = 4)in vec3 in_weights;

layout(std140) uniform FogSettings {
    vec4 U_BotColor;
    vec4 U_TopColor;
    float MinDist;
    float MaxDist;
    float U_Height;
};

out vec3 base_vertex_position;
out vec4 pass_color;
out vec3 pass_normal;
out float pass_visibility;
out float pass_height;
out vec4 pass_botColor;
out vec4 pass_topColor;
out vec3 pass_position;
out vec4 pass_coords;

const float ShadowTransition = 20.0;

uniform float ShadowDistance;
uniform bool UseFog;
uniform vec3 PlayerPosition;
uniform mat4 jointTransforms[MAX_JOINTS];
uniform mat4 projectionViewMatrix;
uniform mat4 ShadowMVP;
uniform float Alpha;
uniform vec3 BaseScale;
uniform vec4 Material;
uniform float MaterialTime;

void main(void)
{
    vec3 linear_color = srgb_to_linear(in_color);
    base_vertex_position = in_position * BaseScale;
    pass_height = U_Height;
    pass_botColor = U_BotColor;
    pass_topColor = U_TopColor;

    vec4 totalLocalPos = vec4(0.0, 0.0, 0.0, 0.0);
    vec4 totalNormal = vec4(0.0, 0.0, 0.0, 0.0);
    mat4 identity = mat4(
    1.0, 0.0, 0.0, 0.0,
    0.0, 1.0, 0.0, 0.0,
    0.0, 0.0, 1.0, 0.0,
    0.0, 0.0, 0.0, 1.0
    );

    float sum = 0.0;
    for (int i=0; i < MAX_WEIGHTS; i++)
    {
        mat4 jointTransform = jointTransforms[int(in_jointIndices[i])];
        vec4 posePosition = jointTransform * vec4(in_position, 1.0);
        totalLocalPos += posePosition * in_weights[i];
        sum += in_weights[i];

        vec4 worldNormal = jointTransform * vec4(in_normal, 0.0);
        totalNormal += worldNormal * in_weights[i];
    }

    /* Gel wobbles. The offset only depends on the position, so faces stay joined. */
    float wobble = Material.y * 0.16;
    totalLocalPos.x += sin(MaterialTime * 3.1 + totalLocalPos.y * 1.3) * wobble;
    totalLocalPos.z += cos(MaterialTime * 2.6 + totalLocalPos.y * 1.1) * wobble;
    totalLocalPos.y += sin(MaterialTime * 3.7 + totalLocalPos.x + totalLocalPos.z) * wobble * 0.6;

    float DistanceToCamera = length(vec3(PlayerPosition - totalLocalPos.xyz).xz);
    pass_visibility = clamp((MaxDist - DistanceToCamera) / (MaxDist - MinDist), 0.0, 1.0);

    pass_position = totalLocalPos.xyz;
    pass_normal = normalize(totalNormal.xyz);

    /* The fragment shader does the lighting. */
    pass_color = vec4(linear_color, Alpha);

    //Shadows Stuff

    float ShadowDist = DistanceToCamera - (ShadowDistance - ShadowTransition);
    ShadowDist /= ShadowTransition;
    ShadowDist = clamp(1.0 - ShadowDist, 0.0, 1.0);
    pass_coords = ShadowMVP * vec4(totalLocalPos.xyz, 1.0);
    // The shadow matrix is orthographic (w == 1), so w carries the distance fade
    // like ObjectMesh.vert does; simple_apply_shadows scales by it.
    pass_coords.w = ShadowDist;

    gl_Position = projectionViewMatrix * totalLocalPos;

}