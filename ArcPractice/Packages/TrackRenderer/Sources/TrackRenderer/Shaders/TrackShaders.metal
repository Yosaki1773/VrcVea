#include <metal_stdlib>
using namespace metal;

struct FrameUniforms {
    float4x4 viewProjection;
    float timeSeconds;
    float distortIntensity;
    float debrisIntensity;
    float redlinePulse;
};

struct TexturedVertexIn {
    float3 position [[attribute(0)]];
    float2 texCoord [[attribute(1)]];
    float4 color    [[attribute(2)]];
};

struct TexturedVertexOut {
    float4 position [[position]];
    float2 texCoord;
    float4 color;
};

// MARK: - Dual-Layer Background Pass (base bg + *_clear/*_diamond foreground + bg_darken + distort + redline)

vertex TexturedVertexOut backgroundVertex(
    uint vertexID [[vertex_id]]
) {
    constexpr float2 positions[4] = {
        float2(-1.0, -1.0),
        float2( 1.0, -1.0),
        float2(-1.0,  1.0),
        float2( 1.0,  1.0)
    };
    constexpr float2 uvs[4] = {
        float2(0.0, 1.0),
        float2(1.0, 1.0),
        float2(0.0, 0.0),
        float2(1.0, 0.0)
    };
    TexturedVertexOut out;
    out.position = float4(positions[vertexID], 0.999, 1.0);
    out.texCoord = uvs[vertexID];
    out.color = float4(1.0);
    return out;
}

fragment float4 backgroundFragment(
    TexturedVertexOut in [[stage_in]],
    constant FrameUniforms &u [[buffer(0)]],
    texture2d<float> bgTexture [[texture(0)]],
    texture2d<float> bgOverlayTexture [[texture(1)]],
    texture2d<float> darkenTexture [[texture(2)]],
    sampler linearSampler [[sampler(0)]]
) {
    float2 uv = in.texCoord;
    if (u.distortIntensity > 0.001) {
        float wave = sin(uv.y * 24.0 + u.timeSeconds * 6.5) * 0.014 * u.distortIntensity;
        float radial = cos(length(uv - 0.5) * 18.0 - u.timeSeconds * 4.0) * 0.008 * u.distortIntensity;
        uv.x = clamp(uv.x + wave + radial, 0.0, 1.0);
    }

    float4 texColor = bgTexture.sample(linearSampler, uv);

    // Subtle vertical breathing motion for companion `*_clear.png` / `*_diamond.png` foreground layer
    float2 ovUV = float2(uv.x, clamp(uv.y + sin(u.timeSeconds * 0.85) * 0.008, 0.0, 1.0));
    float4 ovColor = bgOverlayTexture.sample(linearSampler, ovUV);
    float3 composed = mix(texColor.rgb, ovColor.rgb, ovColor.a * 0.88);

    float4 vignette = darkenTexture.sample(linearSampler, in.texCoord);
    float3 rgb = mix(composed * 0.94, composed * vignette.rgb, vignette.a * 0.45);

    if (u.redlinePulse > 0.001) {
        float edgeMask = smoothstep(0.15, 0.85, abs(uv.x - 0.5) * 2.0);
        rgb = mix(rgb, float3(0.95, 0.14, 0.22), u.redlinePulse * 0.38 * (0.4 + 0.6 * edgeMask));
    }
    return float4(rgb, 1.0);
}

// MARK: - 3D Textured, Additive Glow & Solid Geometry Passes

vertex TexturedVertexOut trackVertex(
    TexturedVertexIn in [[stage_in]],
    constant FrameUniforms &u [[buffer(1)]]
) {
    TexturedVertexOut out;
    out.position = u.viewProjection * float4(in.position, 1.0);
    out.texCoord = in.texCoord;
    out.color = in.color;
    return out;
}

// MARK: - 2D Screen-Space NDC Pass (Full-Width Sky Input Line & SkyLabel)

vertex TexturedVertexOut screenSpaceVertex(
    TexturedVertexIn in [[stage_in]]
) {
    TexturedVertexOut out;
    out.position = float4(in.position.xy, 0.0, 1.0);
    out.texCoord = in.texCoord;
    out.color = in.color;
    return out;
}

fragment float4 trackTexturedFragment(
    TexturedVertexOut in [[stage_in]],
    texture2d<float> tex [[texture(0)]],
    sampler activeSampler [[sampler(0)]]
) {
    float4 sampleColor = tex.sample(activeSampler, in.texCoord);
    return float4(sampleColor.rgb * in.color.rgb, sampleColor.a * in.color.a);
}

fragment float4 solidColorFragment(
    TexturedVertexOut in [[stage_in]]
) {
    return in.color;
}
