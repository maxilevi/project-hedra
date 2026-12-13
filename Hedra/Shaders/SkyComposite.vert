#version 330 core
layout(location = 0) in vec3 in_vertex;
uniform mat4 mvp;
uniform mat4 trans_matrix;
uniform mat4 SunInverseRotation;
out vec3 StarsRay;
out vec3 SunRay;
void main() {
    StarsRay = in_vertex;
    SunRay = (SunInverseRotation * vec4(in_vertex, 0.0)).xyz;
    gl_Position = mvp * trans_matrix * vec4(in_vertex, 1.0);
}
