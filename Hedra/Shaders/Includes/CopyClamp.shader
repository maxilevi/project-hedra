// Fold the removed GUI copies into effect output at the screen border. GUI
// copies clamp UVs to [.001, .999], even at matching source/target sizes.
uniform int CopyClampPasses = int(0.0);
uniform bool CopyOutputUnorm8 = true;

struct CopyQuad
{
    vec4 a;
    vec4 b;
    vec4 c;
    vec4 d;
};

vec4 copy_sample(CopyQuad q, vec2 t)
{
    return mix(mix(q.a, q.b, t.x), mix(q.c, q.d, t.x), t.y);
}

CopyQuad copy_clamp(CopyQuad q, vec2 lo, vec2 hi)
{
    vec2 t0 = (clamp(lo, vec2(.001), vec2(.999)) - lo) / (hi - lo);
    vec2 t1 = (clamp(hi, vec2(.001), vec2(.999)) - lo) / (hi - lo);
    return CopyQuad(copy_sample(q, t0), copy_sample(q, vec2(t1.x, t0.y)),
                    copy_sample(q, vec2(t0.x, t1.y)), copy_sample(q, t1));
}

vec4 copy_unorm8(vec4 value)
{
    return roundEven(clamp(value, vec4(0.0), vec4(1.0)) * 255.0) / 255.0;
}

CopyQuad copy_unorm8(CopyQuad q)
{
    return CopyQuad(copy_unorm8(q.a), copy_unorm8(q.b), copy_unorm8(q.c), copy_unorm8(q.d));
}
