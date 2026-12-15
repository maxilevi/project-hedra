// View-space position of the surface seen at uv (0..1 screen coordinates) with view-space depth z.
// Solves the projection for x and y at that depth, so it holds for any projection matrix.
vec3 view_position_from_depth(vec2 uv, float z, mat4 P)
{
    vec2 ndc = uv * 2.0 - 1.0;
    float wz = P[2][3] * z + P[3][3];
    float a = P[0][0] - ndc.x * P[0][3], b = P[1][0] - ndc.x * P[1][3];
    float c = P[0][1] - ndc.y * P[0][3], d = P[1][1] - ndc.y * P[1][3];
    float e = ndc.x * wz - (P[2][0] * z + P[3][0]);
    float f = ndc.y * wz - (P[2][1] * z + P[3][1]);
    float det = a * d - b * c;
    return vec3((e * d - b * f) / det, (a * f - e * c) / det, z);
}
