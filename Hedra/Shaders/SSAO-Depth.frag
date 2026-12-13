#version 330 core

uniform sampler2D Position;
layout(location = 0) out float Depth;

void main()
{
    // Same-size targets: copy view-space depth exactly, without interpolation.
    Depth = texelFetch(Position, ivec2(gl_FragCoord.xy), int(0.0)).z;
}
