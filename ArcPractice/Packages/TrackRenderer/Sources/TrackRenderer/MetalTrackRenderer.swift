import Foundation
import simd
import ChartCore
import AudioSyncEngine
import LibraryManager

#if canImport(MetalKit) && canImport(UIKit)
import MetalKit
import QuartzCore
import UIKit

private struct FrameUniforms {
    var viewProjection: simd_float4x4
    var timeSeconds: Float
    var distortIntensity: Float
    var debrisIntensity: Float
    var redlinePulse: Float
}

private struct TrackVertex {
    var position: SIMD3<Float>
    var texCoord: SIMD2<Float>
    var color: SIMD4<Float>
}

/// Multi-touch-enabled `MTKView` forwarding raw `UITouch` contacts to `MetalTrackRenderer` for 2.5D unprojection.
public final class InteractiveMetalTrackView: MTKView {
    public weak var touchRenderer: MetalTrackRenderer?
    private var activeTouches: [ObjectIdentifier: (id: Int, touch: UITouch, isNew: Bool)] = [:]
    private var nextTouchID: Int = 1

    public override init(frame frameRect: CGRect, device: MTLDevice?) {
        super.init(frame: frameRect, device: device)
        isMultipleTouchEnabled = true
        isExclusiveTouch = false
    }

    public required init(coder: NSCoder) {
        super.init(coder: coder)
        isMultipleTouchEnabled = true
    }

    public override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        for t in touches {
            let key = ObjectIdentifier(t)
            let assigned = nextTouchID
            nextTouchID += 1
            activeTouches[key] = (assigned, t, true)
        }
        syncTouchesToRenderer()
    }

    public override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        for t in touches {
            let key = ObjectIdentifier(t)
            if var entry = activeTouches[key] {
                entry.isNew = false
                activeTouches[key] = entry
            }
        }
        syncTouchesToRenderer()
    }

    public override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        for t in touches {
            activeTouches.removeValue(forKey: ObjectIdentifier(t))
        }
        syncTouchesToRenderer()
    }

    public override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) {
        for t in touches {
            activeTouches.removeValue(forKey: ObjectIdentifier(t))
        }
        syncTouchesToRenderer()
    }

    private func syncTouchesToRenderer() {
        guard let touchRenderer else { return }
        let w = max(1.0, Double(bounds.width))
        let h = max(1.0, Double(bounds.height))
        var raw: [(id: Int, normX: Double, normY: Double, isNew: Bool)] = []
        raw.reserveCapacity(activeTouches.count)
        for (key, value) in activeTouches {
            let loc = value.touch.location(in: self)
            raw.append((value.id, Double(loc.x) / w, Double(loc.y) / h, value.isNew))
            if value.isNew {
                var cleared = value
                cleared.isNew = false
                activeTouches[key] = cleared
            }
        }
        touchRenderer.updateRawScreenTouches(raw)
    }
}

/// High-fidelity 120Hz Metal 2.5D gameplay renderer featuring:
/// - Dual-layer breathing background (`<bg>.jpg` + `<bg>_clear.png`/`_diamond.png` + `bg_darken.png`)
/// - Calibrated 1:1 steep Arcaea perspective + BPM-scrolling 4K/6K track & 6K replacement UV slicing
/// - Full-screen-width `air_input.png` (`Sky Input`) + right-aligned `skylabel.png` in 2D NDC
/// - Dedicated Additive Glow pipeline (`sourceAlpha + one`) for radiant `lane_hit`, `burst_mini` hit flares,
///   `4×4` `particle/note_*.png` crystal explosions, held `arc_cap` white-hot flares & orbiting `particle_arc` sparkles
/// - Held-arc translucent vertical light curtain, Arc ground shadows, ArcTap ground shadows & double-hit tie lines
public final class MetalTrackRenderer: NSObject, MTKViewDelegate {
    private let device: MTLDevice
    private let commandQueue: MTLCommandQueue
    private let backgroundPipeline: MTLRenderPipelineState
    private let texturedPipeline: MTLRenderPipelineState
    private let additiveTexturedPipeline: MTLRenderPipelineState
    private let solidPipeline: MTLRenderPipelineState
    private let screenSpacePipeline: MTLRenderPipelineState
    private let screenSpaceAdditivePipeline: MTLRenderPipelineState
    private let clampSampler: MTLSamplerState
    private let repeatVSampler: MTLSamplerState

    // Active loaded or procedural skin textures
    private var backgroundTexture: MTLTexture
    private var bgOverlayTexture: MTLTexture
    private var bgDarkenTexture: MTLTexture
    private var debrisTexture: MTLTexture?

    private var trackTexture: MTLTexture
    private var extraLaneTexture: MTLTexture
    private var criticalLineTexture: MTLTexture
    private var criticalExtraTexture: MTLTexture
    private var laneDividerTexture: MTLTexture
    private var laneHitTexture: MTLTexture

    private var tapNoteTexture: MTLTexture
    private var holdTexture: MTLTexture
    private var holdHighlightTexture: MTLTexture

    private var arcBodyTexture: MTLTexture
    private var arcBodyHighlightTexture: MTLTexture
    private var arcCapTexture: MTLTexture
    private var arcTapBoxTexture: MTLTexture
    private var arcTapSfxBoxTexture: MTLTexture
    private var airInputTexture: MTLTexture
    private var skyLabelTexture: MTLTexture?
    private var heightIndicatorTexture: MTLTexture

    private var hitParticleSheetTexture: MTLTexture
    private var touchEffectSheetTexture: MTLTexture?
    private var arcHoldParticleTexture: MTLTexture
    private var burstFlareTexture: MTLTexture
    private var hitPureBadgeTexture: MTLTexture
    private var hitFarBadgeTexture: MTLTexture
    private var hitLostBadgeTexture: MTLTexture
    private var earlyTagTexture: MTLTexture
    private var lateTagTexture: MTLTexture

    public var transport: PracticeTransportController? {
        didSet {
            if let doc = transport?.document {
                cachedConnections = TrackGeometry6K.buildSimultaneousConnections(from: doc)
            } else {
                cachedConnections = []
            }
        }
    }
    public var speedConfig: PlaybackSpeedConfig = PlaybackSpeedConfig()
    public var isReplacementTrackActive: Bool = false
    public var showEarlyLateHints: Bool = true
    public var onFrameSampled: ((PracticeFrameOutput) -> Void)?

    private var cachedConnections: [SimultaneousConnectionAnchor] = []
    private var latestInverseVP: simd_float4x4 = matrix_identity_float4x4
    private var latestSixKeyActive: Bool = false
    private let unitZScale: Double = 0.056

    public init?(mtkView: MTKView) {
        guard let device = mtkView.device ?? MTLCreateSystemDefaultDevice(),
              let queue = device.makeCommandQueue() else {
            return nil
        }
        self.device = device
        self.commandQueue = queue
        mtkView.device = device
        mtkView.colorPixelFormat = .bgra8Unorm
        mtkView.clearColor = MTLClearColor(red: 0.05, green: 0.06, blue: 0.10, alpha: 1.0)
        mtkView.preferredFramesPerSecond = 120

        let library: MTLLibrary
        if let bundleLib = try? device.makeDefaultLibrary(bundle: Bundle.module) {
            library = bundleLib
        } else if let defaultLib = device.makeDefaultLibrary() {
            library = defaultLib
        } else {
            return nil
        }

        let vertexDesc = MTLVertexDescriptor()
        vertexDesc.attributes[0].format = .float3
        vertexDesc.attributes[0].offset = MemoryLayout<TrackVertex>.offset(of: \.position) ?? 0
        vertexDesc.attributes[0].bufferIndex = 0
        vertexDesc.attributes[1].format = .float2
        vertexDesc.attributes[1].offset = MemoryLayout<TrackVertex>.offset(of: \.texCoord) ?? 16
        vertexDesc.attributes[1].bufferIndex = 0
        vertexDesc.attributes[2].format = .float4
        vertexDesc.attributes[2].offset = MemoryLayout<TrackVertex>.offset(of: \.color) ?? 32
        vertexDesc.attributes[2].bufferIndex = 0
        vertexDesc.layouts[0].stride = MemoryLayout<TrackVertex>.stride

        func makePipeline(vertex: String, fragment: String, useVertexDesc: Bool, additive: Bool) throws -> MTLRenderPipelineState {
            let desc = MTLRenderPipelineDescriptor()
            desc.vertexFunction = library.makeFunction(name: vertex)
            desc.fragmentFunction = library.makeFunction(name: fragment)
            if useVertexDesc { desc.vertexDescriptor = vertexDesc }
            desc.colorAttachments[0].pixelFormat = mtkView.colorPixelFormat
            desc.colorAttachments[0].isBlendingEnabled = true
            desc.colorAttachments[0].rgbBlendOperation = .add
            desc.colorAttachments[0].alphaBlendOperation = .add
            desc.colorAttachments[0].sourceRGBBlendFactor = .sourceAlpha
            desc.colorAttachments[0].destinationRGBBlendFactor = additive ? .one : .oneMinusSourceAlpha
            desc.colorAttachments[0].sourceAlphaBlendFactor = .one
            desc.colorAttachments[0].destinationAlphaBlendFactor = additive ? .one : .oneMinusSourceAlpha
            return try device.makeRenderPipelineState(descriptor: desc)
        }

        guard let bgPipe = try? makePipeline(vertex: "backgroundVertex", fragment: "backgroundFragment", useVertexDesc: false, additive: false),
              let trkPipe = try? makePipeline(vertex: "trackVertex", fragment: "trackTexturedFragment", useVertexDesc: true, additive: false),
              let addPipe = try? makePipeline(vertex: "trackVertex", fragment: "trackTexturedFragment", useVertexDesc: true, additive: true),
              let solPipe = try? makePipeline(vertex: "trackVertex", fragment: "solidColorFragment", useVertexDesc: true, additive: false),
              let scrPipe = try? makePipeline(vertex: "screenSpaceVertex", fragment: "trackTexturedFragment", useVertexDesc: true, additive: false),
              let scrAddPipe = try? makePipeline(vertex: "screenSpaceVertex", fragment: "trackTexturedFragment", useVertexDesc: true, additive: true) else {
            return nil
        }

        self.backgroundPipeline = bgPipe
        self.texturedPipeline = trkPipe
        self.additiveTexturedPipeline = addPipe
        self.solidPipeline = solPipe
        self.screenSpacePipeline = scrPipe
        self.screenSpaceAdditivePipeline = scrAddPipe

        let clampDesc = MTLSamplerDescriptor()
        clampDesc.minFilter = .linear
        clampDesc.magFilter = .linear
        clampDesc.sAddressMode = .clampToEdge
        clampDesc.tAddressMode = .clampToEdge

        let repeatDesc = MTLSamplerDescriptor()
        repeatDesc.minFilter = .linear
        repeatDesc.magFilter = .linear
        repeatDesc.sAddressMode = .clampToEdge
        repeatDesc.tAddressMode = .repeat

        guard let clampS = device.makeSamplerState(descriptor: clampDesc),
              let repeatS = device.makeSamplerState(descriptor: repeatDesc),
              let white = Self.makeSolidTexture(device: device, rgba: [255, 255, 255, 255]),
              let clear = Self.makeSolidTexture(device: device, rgba: [0, 0, 0, 0]),
              let softVignette = Self.makeSolidTexture(device: device, rgba: [0, 0, 0, 45]) else {
            return nil
        }
        self.clampSampler = clampS
        self.repeatVSampler = repeatS

        self.backgroundTexture = ProceduralSkinTextureGenerator.makeBackgroundTexture(device: device, side: .light) ?? white
        self.bgOverlayTexture = clear
        self.bgDarkenTexture = softVignette
        self.trackTexture = ProceduralSkinTextureGenerator.makeFourLaneTrackTexture(device: device, isDark: false) ?? white
        self.extraLaneTexture = white
        self.criticalLineTexture = white
        self.criticalExtraTexture = white
        self.laneDividerTexture = white
        self.laneHitTexture = white
        self.tapNoteTexture = ProceduralSkinTextureGenerator.makeTapNoteTexture(device: device, isDark: false) ?? white
        self.holdTexture = ProceduralSkinTextureGenerator.makeHoldNoteTexture(device: device, isDark: false, highlighted: false) ?? white
        self.holdHighlightTexture = ProceduralSkinTextureGenerator.makeHoldNoteTexture(device: device, isDark: false, highlighted: true) ?? white
        self.arcBodyTexture = white
        self.arcBodyHighlightTexture = white
        self.arcCapTexture = ProceduralSkinTextureGenerator.makeArcCapTexture(device: device) ?? white
        self.arcTapBoxTexture = ProceduralSkinTextureGenerator.makeArcTapBoxTexture(device: device, isDark: false) ?? white
        self.arcTapSfxBoxTexture = self.arcTapBoxTexture
        self.airInputTexture = white
        self.heightIndicatorTexture = white
        self.hitParticleSheetTexture = ProceduralSkinTextureGenerator.makeHitParticleSheet4x4(device: device, isDark: false) ?? white
        self.arcHoldParticleTexture = self.arcCapTexture
        self.burstFlareTexture = self.arcCapTexture
        self.hitPureBadgeTexture = ProceduralSkinTextureGenerator.makeJudgmentBadgeTexture(device: device, text: "PURE", tint: .cyan) ?? white
        self.hitFarBadgeTexture = ProceduralSkinTextureGenerator.makeJudgmentBadgeTexture(device: device, text: "FAR", tint: .orange) ?? white
        self.hitLostBadgeTexture = ProceduralSkinTextureGenerator.makeJudgmentBadgeTexture(device: device, text: "LOST", tint: .systemPink) ?? white
        self.earlyTagTexture = ProceduralSkinTextureGenerator.makeTimingBiasTagTexture(
            device: device,
            text: "EARLY",
            tint: UIColor(red: 0.28, green: 0.86, blue: 1.0, alpha: 1.0)
        ) ?? white
        self.lateTagTexture = ProceduralSkinTextureGenerator.makeTimingBiasTagTexture(
            device: device,
            text: "LATE",
            tint: UIColor(red: 1.0, green: 0.34, blue: 0.44, alpha: 1.0)
        ) ?? white

        super.init()
        mtkView.delegate = self
        if let interactive = mtkView as? InteractiveMetalTrackView {
            interactive.touchRenderer = self
        }
    }

    public func applyGameplaySkin(_ skin: ResolvedGameplaySkin) {
        let isDark = skin.side.isDarkTrackStyle
        let white = Self.makeSolidTexture(device: device, rgba: [255, 255, 255, 255])!
        let clear = Self.makeSolidTexture(device: device, rgba: [0, 0, 0, 0])!
        let softVignette = Self.makeSolidTexture(device: device, rgba: [10, 10, 18, 65])!

        self.isReplacementTrackActive = skin.isReplacementFourKeyTrack

        self.backgroundTexture = Self.loadTexture(device: device, url: skin.backgroundURL)
            ?? ProceduralSkinTextureGenerator.makeBackgroundTexture(device: device, side: skin.side)
            ?? white
        self.bgOverlayTexture = Self.loadTexture(device: device, url: skin.backgroundOverlayURL) ?? clear
        self.bgDarkenTexture = Self.loadTexture(device: device, url: skin.bgDarkenOverlayURL) ?? softVignette
        self.debrisTexture = Self.loadTexture(device: device, url: skin.arcahvDebrisOverlayURL)

        self.trackTexture = Self.loadTexture(device: device, url: skin.trackURL)
            ?? ProceduralSkinTextureGenerator.makeFourLaneTrackTexture(device: device, isDark: isDark)
            ?? white
        self.extraLaneTexture = Self.loadTexture(device: device, url: skin.extraLaneURL) ?? white
        self.criticalLineTexture = Self.loadTexture(device: device, url: skin.criticalLineURL) ?? white
        self.criticalExtraTexture = Self.loadTexture(device: device, url: skin.criticalExtraURL) ?? self.criticalLineTexture
        self.laneDividerTexture = Self.loadTexture(device: device, url: skin.laneDividerURL) ?? white
        self.laneHitTexture = Self.loadTexture(device: device, url: skin.laneHitURL) ?? white

        self.tapNoteTexture = Self.loadTexture(device: device, url: skin.tapNoteURL)
            ?? ProceduralSkinTextureGenerator.makeTapNoteTexture(device: device, isDark: isDark)
            ?? white
        self.holdTexture = Self.loadTexture(device: device, url: skin.holdNoteURL)
            ?? ProceduralSkinTextureGenerator.makeHoldNoteTexture(device: device, isDark: isDark, highlighted: false)
            ?? white
        self.holdHighlightTexture = Self.loadTexture(device: device, url: skin.holdNoteHighlightURL)
            ?? ProceduralSkinTextureGenerator.makeHoldNoteTexture(device: device, isDark: isDark, highlighted: true)
            ?? white

        self.arcBodyTexture = Self.loadTexture(device: device, url: skin.arcBodyURL) ?? white
        self.arcBodyHighlightTexture = Self.loadTexture(device: device, url: skin.arcBodyHighlightURL) ?? self.arcBodyTexture
        self.arcCapTexture = Self.loadTexture(device: device, url: skin.arcCapURL)
            ?? ProceduralSkinTextureGenerator.makeArcCapTexture(device: device)
            ?? white
        self.arcTapBoxTexture = Self.loadTexture(device: device, url: skin.arcTapBoxURL)
            ?? ProceduralSkinTextureGenerator.makeArcTapBoxTexture(device: device, isDark: isDark)
            ?? white
        self.arcTapSfxBoxTexture = Self.loadTexture(device: device, url: skin.arcTapSfxBoxURL) ?? self.arcTapBoxTexture
        self.airInputTexture = Self.loadTexture(device: device, url: skin.airInputLineURL) ?? white
        self.skyLabelTexture = Self.loadTexture(device: device, url: skin.skyLabelURL)
        self.heightIndicatorTexture = Self.loadTexture(device: device, url: skin.heightIndicatorURL) ?? white

        self.hitParticleSheetTexture = Self.loadTexture(device: device, url: skin.hitParticleSheetURL)
            ?? ProceduralSkinTextureGenerator.makeHitParticleSheet4x4(device: device, isDark: isDark)
            ?? white
        self.touchEffectSheetTexture = Self.loadTexture(device: device, url: skin.touchEffectSheetURL)
        self.arcHoldParticleTexture = Self.loadTexture(device: device, url: skin.arcHoldParticleURL) ?? self.arcCapTexture
        self.burstFlareTexture = Self.loadTexture(device: device, url: skin.burstFlareURL) ?? self.arcHoldParticleTexture
        self.hitPureBadgeTexture = Self.loadTexture(device: device, url: skin.hitPureBadgeURL)
            ?? ProceduralSkinTextureGenerator.makeJudgmentBadgeTexture(device: device, text: "PURE", tint: .cyan)
            ?? white
        self.hitFarBadgeTexture = Self.loadTexture(device: device, url: skin.hitFarBadgeURL)
            ?? ProceduralSkinTextureGenerator.makeJudgmentBadgeTexture(device: device, text: "FAR", tint: .orange)
            ?? white
        self.hitLostBadgeTexture = Self.loadTexture(device: device, url: skin.hitLostBadgeURL)
            ?? ProceduralSkinTextureGenerator.makeJudgmentBadgeTexture(device: device, text: "LOST", tint: .systemPink)
            ?? white
        // Re-bake EARLY / LATE tags after skin fonts (`Exo-SemiBold`) are registered
        if let earlyTex = ProceduralSkinTextureGenerator.makeTimingBiasTagTexture(
            device: device,
            text: "EARLY",
            tint: UIColor(red: 0.28, green: 0.86, blue: 1.0, alpha: 1.0)
        ) {
            self.earlyTagTexture = earlyTex
        }
        if let lateTex = ProceduralSkinTextureGenerator.makeTimingBiasTagTexture(
            device: device,
            text: "LATE",
            tint: UIColor(red: 1.0, green: 0.34, blue: 0.44, alpha: 1.0)
        ) {
            self.lateTagTexture = lateTex
        }
    }

    public func updateRawScreenTouches(_ rawTouches: [(id: Int, normX: Double, normY: Double, isNew: Bool)]) {
        guard let transport else { return }
        let invVP = latestInverseVP
        let is6K = latestSixKeyActive
        let projected = rawTouches.map { t in
            TrackGeometry6K.unprojectTouch(
                touchID: t.id,
                normX: t.normX,
                normY: t.normY,
                isNewTouchDown: t.isNew,
                inverseViewProjection: invVP,
                isSixKeyActive: is6K
            )
        }
        transport.setTouchContacts(projected)
    }

    public func mtkView(_ view: MTKView, drawableSizeWillChange size: CGSize) {}

    public func draw(in view: MTKView) {
        guard let transport,
              let drawable = view.currentDrawable,
              let passDesc = view.currentRenderPassDescriptor,
              let cmdBuffer = commandQueue.makeCommandBuffer(),
              let encoder = cmdBuffer.makeRenderCommandEncoder(descriptor: passDesc) else {
            return
        }

        let hostSec = CACurrentMediaTime()
        guard let frameOut = try? transport.tick(atHostTime: hostSec) else {
            encoder.endEncoding()
            cmdBuffer.commit()
            return
        }
        onFrameSampled?(frameOut)

        let snapshot = frameOut.visualSnapshot
        let judgment = frameOut.judgment
        let aspect = Float(max(1.0, view.drawableSize.width / max(1.0, view.drawableSize.height)))
        let pose = TrackGeometry6K.effectiveCameraPose(from: snapshot)
        let vp = TrackGeometry6K.makeViewProjection(pose: pose, aspect: aspect)
        latestInverseVP = vp.inverse
        latestSixKeyActive = snapshot.scene.enwidenLanesProgress > 0.35

        let timeSec = Float(hostSec.truncatingRemainder(dividingBy: 3600.0))
        var uniforms = FrameUniforms(
            viewProjection: vp,
            timeSeconds: timeSec,
            distortIntensity: Float(snapshot.scene.arcahvDistortIntensity),
            debrisIntensity: Float(snapshot.scene.arcahvDebrisIntensity),
            redlinePulse: Float(snapshot.scene.redlinePulseIntensity)
        )

        // 1. Dual-Layer Background Pass (base bg + *_clear/*_diamond foreground + bg_darken)
        encoder.setRenderPipelineState(backgroundPipeline)
        encoder.setFragmentBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 0)
        encoder.setFragmentTexture(backgroundTexture, index: 0)
        encoder.setFragmentTexture(bgOverlayTexture, index: 1)
        encoder.setFragmentTexture(bgDarkenTexture, index: 2)
        encoder.setFragmentSamplerState(clampSampler, index: 0)
        encoder.drawPrimitives(type: .triangleStrip, vertexStart: 0, vertexCount: 4)

        let baseNowFP = transport.timingEngine.floorPosition(at: snapshot.timeMs, timingGroupID: 0)
        let zScale = Float(speedConfig.effectiveScrollSpeed * unitZScale)
        let vScrollOffset = Float(baseNowFP) * zScale * 0.22

        // 2. BPM-Scrolling 4K/6K Track Surface, Dividers, Critical Line & Additive Lane Hit Beams
        drawTrackAndGuides(
            encoder: encoder,
            uniforms: &uniforms,
            snapshot: snapshot,
            judgment: judgment,
            vScrollOffset: vScrollOffset
        )

        // 3. Full-Screen-Width Sky Input Line + Right-Aligned `Sky Input` Label (2D Screen-Space NDC)
        drawFullWidthSkyInputOverlay(
            encoder: encoder,
            vp: vp,
            aspect: aspect,
            trackAlpha: Float(snapshot.scene.trackAlpha)
        )

        // 4. Textured 3D Notes, Arc Curtains, ArcTap Ground Shadows, Additive Glow VFX & Judgment Badges
        drawTexturedNotesAndAdditiveEffects(
            encoder: encoder,
            uniforms: &uniforms,
            transport: transport,
            snapshot: snapshot,
            judgment: judgment,
            zScale: zScale,
            timeSec: timeSec
        )

        encoder.endEncoding()
        cmdBuffer.present(drawable)
        cmdBuffer.commit()
    }

    // MARK: - Track Surface, Dividers, Critical Line & Additive Lane Hit Pass

    private func drawTrackAndGuides(
        encoder: MTLRenderCommandEncoder,
        uniforms: inout FrameUniforms,
        snapshot: ChartVisualSnapshot,
        judgment: JudgmentFrameResult,
        vScrollOffset: Float
    ) {
        let trkAlpha = Float(snapshot.scene.trackAlpha)
        guard trkAlpha > 0.001 else { return }
        let enwidenP = Float(snapshot.scene.enwidenLanesProgress)

        encoder.setRenderPipelineState(texturedPipeline)
        encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)

        let trackQuads = TrackGeometry6K.buildTrackQuads(
            enwidenLanesProgress: snapshot.scene.enwidenLanesProgress,
            trackAlpha: snapshot.scene.trackAlpha,
            isReplacementTrackActive: isReplacementTrackActive
        )

        let vNear = (TrackGeometry6K.trackNearZ * 0.22) + vScrollOffset
        let vFar = (TrackGeometry6K.trackFarZ * 0.22) + vScrollOffset

        var coreVerts: [TrackVertex] = []
        var nativeExtraVerts: [TrackVertex] = []

        for q in trackQuads {
            let c = SIMD4<Float>(1, 1, 1, q.alpha)
            let p0 = TrackVertex(position: [q.minX, 0, TrackGeometry6K.trackFarZ], texCoord: [q.minU, vFar], color: c)
            let p1 = TrackVertex(position: [q.maxX, 0, TrackGeometry6K.trackFarZ], texCoord: [q.maxU, vFar], color: c)
            let p2 = TrackVertex(position: [q.minX, 0, TrackGeometry6K.trackNearZ], texCoord: [q.minU, vNear], color: c)
            let p3 = TrackVertex(position: [q.maxX, 0, TrackGeometry6K.trackNearZ], texCoord: [q.maxU, vNear], color: c)
            if q.label.hasPrefix("native_ext_") {
                nativeExtraVerts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
            } else {
                coreVerts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
            }
        }

        drawBatch(encoder: encoder, verts: coreVerts, texture: trackTexture, sampler: repeatVSampler)
        drawBatch(encoder: encoder, verts: nativeExtraVerts, texture: extraLaneTexture, sampler: repeatVSampler)

        // Crisp Lane Dividers (`track_lane_divider.png`)
        var divVerts: [TrackVertex] = []
        for boundary in [-1.0, 0.0, 1.0] as [Float] {
            appendTexturedFlatQuad(
                to: &divVerts,
                minX: boundary - 0.018, maxX: boundary + 0.018, y: 0.004,
                zNear: TrackGeometry6K.trackNearZ, zFar: TrackGeometry6K.trackFarZ,
                color: SIMD4<Float>(1, 1, 1, trkAlpha * 0.88)
            )
        }
        if enwidenP > 0.01 {
            for boundary in [-2.0, 2.0] as [Float] {
                appendTexturedFlatQuad(
                    to: &divVerts,
                    minX: boundary - 0.022, maxX: boundary + 0.022, y: 0.004,
                    zNear: TrackGeometry6K.trackNearZ, zFar: TrackGeometry6K.trackFarZ,
                    color: SIMD4<Float>(1, 1, 1, trkAlpha * enwidenP * 0.92)
                )
            }
        }
        drawBatch(encoder: encoder, verts: divVerts, texture: laneDividerTexture, sampler: clampSampler)

        // Critical Judgment Line (`track_critical_line.png` + 6K `track_critical_extra_*.png`)
        let coreHalfW = 2.0 * TrackGeometry6K.laneWidth
        var critVerts: [TrackVertex] = []
        appendTexturedFlatQuad(
            to: &critVerts,
            minX: -coreHalfW, maxX: coreHalfW, y: 0.012,
            zNear: 0.075, zFar: -0.075,
            color: SIMD4<Float>(1, 1, 1, trkAlpha)
        )
        drawBatch(encoder: encoder, verts: critVerts, texture: criticalLineTexture, sampler: clampSampler)

        if enwidenP > 0.01 {
            let extW = enwidenP * TrackGeometry6K.laneWidth
            var critExtVerts: [TrackVertex] = []
            appendTexturedFlatQuad(
                to: &critExtVerts,
                minX: -coreHalfW - extW, maxX: -coreHalfW, y: 0.012,
                zNear: 0.075, zFar: -0.075,
                color: SIMD4<Float>(1, 1, 1, trkAlpha * enwidenP)
            )
            appendTexturedFlatQuad(
                to: &critExtVerts,
                minX: coreHalfW, maxX: coreHalfW + extW, y: 0.012,
                zNear: 0.075, zFar: -0.075,
                color: SIMD4<Float>(1, 1, 1, trkAlpha * enwidenP)
            )
            drawBatch(encoder: encoder, verts: critExtVerts, texture: criticalExtraTexture, sampler: clampSampler)
        }

        // Additive Glowing Lane Press Beams (`lane_hit.png`)
        if !judgment.pressedLanes.isEmpty {
            encoder.setRenderPipelineState(additiveTexturedPipeline)
            encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)
            var hitBeamVerts: [TrackVertex] = []
            for lane in judgment.pressedLanes {
                let cx = TrackGeometry6K.laneCenterX(lane: lane)
                appendTexturedFlatQuad(
                    to: &hitBeamVerts,
                    minX: cx - 0.49, maxX: cx + 0.49, y: 0.008,
                    zNear: 0.16, zFar: -12.0,
                    color: SIMD4<Float>(0.55, 0.88, 1.0, 0.65 * trkAlpha)
                )
            }
            drawBatch(encoder: encoder, verts: hitBeamVerts, texture: laneHitTexture, sampler: clampSampler)
        }
    }

    // MARK: - Full-Screen-Width Sky Input Line & Right-Aligned `Sky Input` Label

    private func drawFullWidthSkyInputOverlay(
        encoder: MTLRenderCommandEncoder,
        vp: simd_float4x4,
        aspect: Float,
        trackAlpha: Float
    ) {
        guard trackAlpha > 0.01 else { return }
        let skyWorldY = TrackGeometry6K.skyBaseY + TrackGeometry6K.skyHeightScale * 0.62
        let clip = vp * SIMD4<Float>(0.0, skyWorldY, 0.0, 1.0)
        let ndcY = (abs(clip.w) > 1e-5) ? (clip.y / clip.w) : 0.0

        // 1. Full-width vivid `air_input.png` spanning 100% of screen (`ndcX in [-1, +1]`)
        // Uses standard alpha blend so its magenta-pink halo + crisp white core stays clearly visible over bright Light tracks
        encoder.setRenderPipelineState(screenSpacePipeline)
        let lineHalfH: Float = 0.020
        var lineVerts: [TrackVertex] = []
        appendScreenQuad(
            to: &lineVerts,
            minX: -1.0, maxX: 1.0,
            minY: ndcY - lineHalfH, maxY: ndcY + lineHalfH,
            color: SIMD4<Float>(1.0, 0.92, 0.98, 0.94 * trackAlpha)
        )
        drawBatch(encoder: encoder, verts: lineVerts, texture: airInputTexture, sampler: clampSampler)

        // 2. Crisp right-aligned `img/skylabel.png` (`130 × 39`) sitting cleanly above the Sky Input line
        if let labelTex = skyLabelTexture {
            encoder.setRenderPipelineState(screenSpacePipeline)
            let labelH: Float = 0.052
            let labelW: Float = labelH * (130.0 / 39.0) / max(1.0, aspect)
            let rightX: Float = 0.965
            var labelVerts: [TrackVertex] = []
            appendScreenQuad(
                to: &labelVerts,
                minX: rightX - labelW, maxX: rightX,
                minY: ndcY + 0.006, maxY: ndcY + 0.006 + labelH,
                color: SIMD4<Float>(1.0, 1.0, 1.0, 0.95 * trackAlpha)
            )
            drawBatch(encoder: encoder, verts: labelVerts, texture: labelTex, sampler: clampSampler)
        }
    }

    // MARK: - Multi-Texture Notes, Arc Curtains, ArcTap Ground Shadows & Additive Glow VFX

    private func drawTexturedNotesAndAdditiveEffects(
        encoder: MTLRenderCommandEncoder,
        uniforms: inout FrameUniforms,
        transport: PracticeTransportController,
        snapshot: ChartVisualSnapshot,
        judgment: JudgmentFrameResult,
        zScale: Float,
        timeSec: Float
    ) {
        let nowMs = snapshot.timeMs
        let hidden = snapshot.scene.hiddenTimingGroupIDs
        let trkAlpha = Float(snapshot.scene.trackAlpha)
        let zMin = TrackGeometry6K.trackFarZ
        let zMax: Float = 1.6

        var holdNormalVerts: [TrackVertex] = []
        var holdHiVerts: [TrackVertex] = []
        var tapVerts: [TrackVertex] = []
        var arcBodyVerts: [TrackVertex] = []
        var arcBodyHiVerts: [TrackVertex] = []
        var arcCapSolidVerts: [TrackVertex] = []
        var arcCapAdditiveVerts: [TrackVertex] = []
        var arcSparkleAdditiveVerts: [TrackVertex] = []
        var heightStemVerts: [TrackVertex] = []
        var arcTapBoxVerts: [TrackVertex] = []
        var arcTapSfxBoxVerts: [TrackVertex] = []
        var solidAuxVerts: [TrackVertex] = [] // Arc shadows, ArcTap ground shadows, vertical light curtains & tie lines

        var globalTapCounter = 0
        var globalHoldCounter = 0
        var globalArcCounter = 0

        for group in transport.document.timingGroups {
            let isNoInput = group.attributes.noInput
            let isGroupHidden = hidden.contains(group.id)
            let groupTapStart = globalTapCounter
            let groupHoldStart = globalHoldCounter
            let groupArcStart = globalArcCounter

            if !isNoInput {
                globalTapCounter += group.taps.count
                globalHoldCounter += group.holds.count
                globalArcCounter += group.arcs.count
            }
            if isGroupHidden { continue }
            guard let integrator = transport.timingEngine.integrator(for: group.id) else { continue }

            let nowFP = integrator.floorPosition(at: nowMs)
            let slopeX = Float(tan((group.attributes.angleX ?? 0.0) * .pi / 180.0)) * 0.12
            let slopeY = Float(tan((group.attributes.angleY ?? 0.0) * .pi / 180.0)) * 0.12

            func zForTime(_ tMs: Double) -> Float {
                let fp = integrator.floorPosition(at: tMs)
                return -Float(fp - nowFP) * zScale
            }

            // 1. Textured Holds
            for (localIdx, hold) in group.holds.enumerated() {
                let gIdx = groupHoldStart + localIdx
                let z1 = zForTime(Double(hold.startTimeMs))
                let z2 = zForTime(Double(hold.endTimeMs))
                let near = min(max(z1, z2), zMax)
                let far = max(min(z1, z2), zMin)
                if near < zMin || far > zMax { continue }
                let isHeld = !isNoInput && (judgment.holdActiveStates[gIdx] ?? false)
                let clippedNear = isHeld ? min(near, 0.0) : near
                if clippedNear <= far { continue }

                let cx = TrackGeometry6K.laneCenterX(lane: hold.lane) + clippedNear * slopeX
                let alpha: Float = group.attributes.fadingHolds
                    ? max(0.25, min(0.96, 1.0 - abs(clippedNear) / 24.0))
                    : 0.96
                if isHeld {
                    appendTexturedFlatQuad(
                        to: &holdHiVerts,
                        minX: cx - 0.45, maxX: cx + 0.45, y: 0.016,
                        zNear: clippedNear, zFar: far,
                        color: SIMD4<Float>(1, 1, 1, alpha)
                    )
                    // Blazing white-cyan X-flare & star burst right at the critical line contact point (vulcanus.mp4 01:49-01:52)
                    let holdPulse: Float = 0.88 + 0.14 * sin(timeSec * 38.0)
                    let holdR: Float = 0.62 * holdPulse
                    appendRotatedVerticalQuad(
                        to: &arcSparkleAdditiveVerts,
                        center: SIMD3<Float>(cx, 0.09, 0.03),
                        halfSize: holdR,
                        angleRad: sin(timeSec * 5.0) * 0.12,
                        color: SIMD4<Float>(0.78, 0.95, 1.0, 0.96)
                    )
                    appendVerticalQuad(
                        to: &arcCapAdditiveVerts,
                        minX: cx - holdR * 0.72, maxX: cx + holdR * 0.72,
                        minY: 0.09 - holdR * 0.52, maxY: 0.09 + holdR * 0.52,
                        z: 0.028,
                        color: SIMD4<Float>(0.62, 0.92, 1.0, 0.86)
                    )
                } else {
                    appendTexturedFlatQuad(
                        to: &holdNormalVerts,
                        minX: cx - 0.45, maxX: cx + 0.45, y: 0.016,
                        zNear: clippedNear, zFar: far,
                        color: SIMD4<Float>(1, 1, 1, alpha * 0.90)
                    )
                }
            }

            // 2. Textured Ground Taps
            for (localIdx, tap) in group.taps.enumerated() {
                let gIdx = groupTapStart + localIdx
                if !isNoInput && judgment.consumedTapIndices.contains(gIdx) { continue }
                let z = zForTime(Double(tap.timeMs))
                if z < zMin || z > zMax { continue }
                let cx = TrackGeometry6K.laneCenterX(lane: tap.lane) + z * slopeX
                appendTexturedFlatQuad(
                    to: &tapVerts,
                    minX: cx - 0.46, maxX: cx + 0.46, y: 0.025 + z * slopeY,
                    zNear: z + 0.16, zFar: z - 0.16,
                    color: SIMD4<Float>(1, 1, 1, 0.98)
                )
            }

            // 3. Playable & Void Arcs (Shadows + Held Vertical Light Curtain + 3D Prism + Radiant Cap & Sparkles + 6-Face ArcTaps)
            for (localArcIdx, arc) in group.arcs.enumerated() {
                let gArcIdx = groupArcStart + localArcIdx
                let zStart = zForTime(Double(arc.startTimeMs))
                let zEnd = zForTime(Double(arc.endTimeMs))
                if max(zStart, zEnd) < zMin || min(zStart, zEnd) > zMax { continue }

                let trackState: ArcTrackingVisualState = isNoInput
                    ? .idle
                    : (judgment.arcVisualStates[gArcIdx] ?? .idle)
                let color = TrackGeometry6K.arcColorRGBA(arc.color, isVoid: arc.isVoid, trackingState: trackState)
                let segments = arc.isZeroLength ? 1 : max(2, min(18, (arc.endTimeMs - arc.startTimeMs) / 55))

                // Height indicator vertical stem
                if !arc.isVoid && !arc.isZeroLength && zStart >= zMin && zStart <= 0.05 && arc.startY > 0.05 {
                    let startW = TrackGeometry6K.arcWorldXY(affX: arc.startX, affY: arc.startY)
                    appendVerticalQuad(
                        to: &heightStemVerts,
                        minX: startW.x - 0.020, maxX: startW.x + 0.020,
                        minY: 0.02, maxY: startW.y,
                        z: zStart,
                        color: SIMD4<Float>(color.x, color.y, color.z, 0.72)
                    )
                }

                // Active Arc Contact Cap + Held Vertical Light Curtain + Blinding Additive Flare & Orbiting Sparkles
                if !arc.isVoid && !arc.isZeroLength && Double(arc.startTimeMs) <= nowMs && nowMs <= Double(arc.endTimeMs) {
                    let capPos = arc.position(at: nowMs)
                    let capW = TrackGeometry6K.arcWorldXY(affX: capPos.x, affY: capPos.y)
                    let isHeld = (trackState == .active)

                    // Translucent vertical light curtain + crisp downward cursor triangle on critical line
                    if isHeld {
                        let curtainHalfW: Float = 0.22
                        let topCol = SIMD4<Float>(color.x, color.y, color.z, 0.36)
                        let botCol = SIMD4<Float>(color.x, color.y, color.z, 0.12)
                        let c0 = TrackVertex(position: [capW.x - curtainHalfW, 0.015, 0.0], texCoord: [0, 1], color: botCol)
                        let c1 = TrackVertex(position: [capW.x + curtainHalfW, 0.015, 0.0], texCoord: [1, 1], color: botCol)
                        let c2 = TrackVertex(position: [capW.x - curtainHalfW, capW.y, 0.0], texCoord: [0, 0], color: topCol)
                        let c3 = TrackVertex(position: [capW.x + curtainHalfW, capW.y, 0.0], texCoord: [1, 0], color: topCol)
                        solidAuxVerts.append(contentsOf: [c0, c1, c2, c2, c1, c3])

                        // Crisp downward-pointing colored cursor triangle right above the critical line (vulcanus.mp4 01:35/01:43)
                        let triCol = SIMD4<Float>(min(1, color.x + 0.12), min(1, color.y + 0.12), min(1, color.z + 0.12), 0.94)
                        let tTip = TrackVertex(position: [capW.x, 0.03, 0.025], texCoord: [0.5, 1], color: triCol)
                        let tL = TrackVertex(position: [capW.x - 0.14, 0.24, 0.025], texCoord: [0, 0], color: triCol)
                        let tR = TrackVertex(position: [capW.x + 0.14, 0.24, 0.025], texCoord: [1, 0], color: triCol)
                        solidAuxVerts.append(contentsOf: [tTip, tL, tR])
                    }

                    // Faceted `arc_cap.png`
                    let capRadius: Float = isHeld ? 0.24 : 0.18
                    appendVerticalQuad(
                        to: &arcCapSolidVerts,
                        minX: capW.x - capRadius, maxX: capW.x + capRadius,
                        minY: capW.y - capRadius, maxY: capW.y + capRadius,
                        z: 0.018,
                        color: SIMD4<Float>(color.x, color.y, color.z, isHeld ? 0.95 : 0.78)
                    )

                    // Blazing X-shaped lens flare (`particle_arc.png`) + imploding 5-particle `particle_arc.plist` vortex!
                    if isHeld {
                        let pulse: Float = 0.92 + 0.14 * sin(timeSec * 40.0)
                        let flareR: Float = 0.72 * pulse
                        appendRotatedVerticalQuad(
                            to: &arcSparkleAdditiveVerts,
                            center: SIMD3<Float>(capW.x, capW.y, 0.036),
                            halfSize: flareR,
                            angleRad: sin(timeSec * 6.0) * 0.08,
                            color: SIMD4<Float>(min(1, color.x + 0.55), min(1, color.y + 0.55), min(1, color.z + 0.55), 0.98)
                        )
                        appendVerticalQuad(
                            to: &arcCapAdditiveVerts,
                            minX: capW.x - 0.52 * pulse, maxX: capW.x + 0.52 * pulse,
                            minY: capW.y - 0.52 * pulse, maxY: capW.y + 0.52 * pulse,
                            z: 0.032,
                            color: SIMD4<Float>(min(1, color.x + 0.35), min(1, color.y + 0.35), min(1, color.z + 0.35), 0.85)
                        )
                        // Authentic `particle_arc.plist`: 5 particles shrinking from large (188) to tight (23) while rotating rapidly
                        for pIdx in 0..<5 {
                            let phase = (timeSec * 2.04 + Float(pIdx) * 0.20).truncatingRemainder(dividingBy: 1.0)
                            let radius = (1.0 - phase) * 0.22
                            let orbitAngle = Float(pIdx) * 1.2566 - timeSec * 4.5
                            let px = capW.x + cos(orbitAngle) * radius
                            let py = capW.y + sin(orbitAngle) * radius
                            let size = (0.48 * (1.0 - phase) + 0.07)
                            let spin = phase * 6.283 + Float(pIdx) * 0.7
                            appendRotatedVerticalQuad(
                                to: &arcSparkleAdditiveVerts,
                                center: SIMD3<Float>(px, py, 0.040),
                                halfSize: size,
                                angleRad: spin,
                                color: SIMD4<Float>(0.78 + 0.22 * color.x, 0.52 + 0.38 * color.y, 0.88 + 0.12 * color.z, 0.72 * (1.0 - phase * 0.45))
                            )
                        }
                    }
                }

                // Sleek Void Arc (Trace) Start Diamond Cap (vulcanus.mp4 01:30 / 01:56 / 02:50)
                if arc.isVoid && zStart >= zMin && zStart <= zMax {
                    let startW = TrackGeometry6K.arcWorldXY(affX: arc.startX, affY: arc.startY)
                    let dR: Float = 0.095
                    let dCol = SIMD4<Float>(0.68, 0.64, 0.78, 0.88)
                    let dTop = TrackVertex(position: [startW.x, startW.y + dR, zStart], texCoord: [0.5, 0], color: dCol)
                    let dBot = TrackVertex(position: [startW.x, startW.y - dR, zStart], texCoord: [0.5, 1], color: dCol)
                    let dLeft = TrackVertex(position: [startW.x - dR * 0.85, startW.y, zStart], texCoord: [0, 0.5], color: dCol)
                    let dRight = TrackVertex(position: [startW.x + dR * 0.85, startW.y, zStart], texCoord: [1, 0.5], color: dCol)
                    solidAuxVerts.append(contentsOf: [dTop, dLeft, dRight, dBot, dRight, dLeft])
                }

                // Cumulative world-space arc-length UV tiling (`vCursor`) keeps `arc_body.png` diagonal ridge crisp & unstretched
                var vCursor: Float = 0.0
                for s in 0..<segments {
                    let p0 = Double(s) / Double(segments)
                    let p1 = Double(s + 1) / Double(segments)
                    let t0 = Double(arc.startTimeMs) + Double(arc.endTimeMs - arc.startTimeMs) * p0
                    let t1 = Double(arc.startTimeMs) + Double(arc.endTimeMs - arc.startTimeMs) * p1
                    let segZ0 = zForTime(t0)
                    let segZ1 = zForTime(t1)
                    let pos0 = arc.position(at: t0)
                    let pos1 = arc.position(at: t1)
                    let w0 = TrackGeometry6K.arcWorldXY(affX: pos0.x, affY: pos0.y)
                    let w1 = TrackGeometry6K.arcWorldXY(affX: pos1.x, affY: pos1.y)
                    let segArcLen = sqrt(
                        (w1.x - w0.x) * (w1.x - w0.x)
                            + (w1.y - w0.y) * (w1.y - w0.y)
                            + (segZ1 - segZ0) * (segZ1 - segZ0)
                    )
                    let segV0 = vCursor
                    let segV1 = vCursor + segArcLen * 0.48
                    vCursor = segV1

                    if max(segZ0, segZ1) < zMin || min(segZ0, segZ1) > zMax { continue }

                    if arc.isVoid {
                        appendRibbonSegment(
                            to: &solidAuxVerts,
                            a: SIMD3<Float>(w0.x, w0.y, segZ0),
                            b: SIMD3<Float>(w1.x, w1.y, segZ1),
                            halfWidth: 0.028,
                            color: color
                        )
                    } else {
                        // Ground shadow ribbon projected onto y = 0.009
                        appendRibbonSegment(
                            to: &solidAuxVerts,
                            a: SIMD3<Float>(w0.x, 0.009, segZ0),
                            b: SIMD3<Float>(w1.x, 0.009, segZ1),
                            halfWidth: 0.15,
                            color: SIMD4<Float>(0.12, 0.13, 0.18, 0.36 * trkAlpha)
                        )
                        // Subtle translucent vertical drop veil beneath elevated arcs for 3D sculptural depth
                        if max(w0.y, w1.y) > 0.14 {
                            let veilTopA: Float = (trackState == .active) ? 0.17 : 0.09
                            let veilTopCol = SIMD4<Float>(color.x, color.y, color.z, veilTopA * trkAlpha)
                            let veilBotCol = SIMD4<Float>(color.x, color.y, color.z, 0.0)
                            let v0 = TrackVertex(position: [w0.x, 0.015, segZ0], texCoord: [0, 1], color: veilBotCol)
                            let v1 = TrackVertex(position: [w1.x, 0.015, segZ1], texCoord: [1, 1], color: veilBotCol)
                            let v2 = TrackVertex(position: [w0.x, w0.y, segZ0], texCoord: [0, 0], color: veilTopCol)
                            let v3 = TrackVertex(position: [w1.x, w1.y, segZ1], texCoord: [1, 0], color: veilTopCol)
                            solidAuxVerts.append(contentsOf: [v0, v1, v2, v2, v1, v3])
                        }
                        // 3D Prism Arc textured with arc-length-uniform UV (`repeatVSampler`)
                        if trackState == .active {
                            appendPrismArcSegment(
                                to: &arcBodyHiVerts,
                                a: SIMD3<Float>(w0.x, w0.y, segZ0),
                                b: SIMD3<Float>(w1.x, w1.y, segZ1),
                                halfWidth: 0.19,
                                height: 0.13,
                                v0: segV0,
                                v1: segV1,
                                color: color
                            )
                        } else {
                            appendPrismArcSegment(
                                to: &arcBodyVerts,
                                a: SIMD3<Float>(w0.x, w0.y, segZ0),
                                b: SIMD3<Float>(w1.x, w1.y, segZ1),
                                halfWidth: 0.18,
                                height: 0.125,
                                v0: segV0,
                                v1: segV1,
                                color: color
                            )
                        }
                    }
                }

                // 6-Face Textured 3D Box ArcTaps + Crisp Ground Shadow on Track (`y = 0.011`)
                let hasCustomSfx = arc.hitSound.lowercased() != "none" && !arc.hitSound.isEmpty
                for (subIdx, at) in arc.arcTaps.enumerated() {
                    let key = (Int64(gArcIdx) << 20) | Int64(subIdx)
                    if !isNoInput && judgment.consumedArcTapKeys.contains(key) { continue }
                    let z = zForTime(Double(at.timeMs))
                    if z < zMin || z > zMax { continue }
                    let pos = arc.position(at: Double(at.timeMs))
                    let w = TrackGeometry6K.arcWorldXY(affX: pos.x, affY: pos.y)

                    // Ground shadow bar directly below floating ArcTap for effortless depth reading
                    appendTexturedFlatQuad(
                        to: &solidAuxVerts,
                        minX: w.x - 0.38, maxX: w.x + 0.38, y: 0.011,
                        zNear: z + 0.055, zFar: z - 0.055,
                        color: SIMD4<Float>(0.12, 0.13, 0.18, 0.34 * trkAlpha)
                    )

                    if hasCustomSfx {
                        appendSixFaceArcTapCube(to: &arcTapSfxBoxVerts, center: SIMD3<Float>(w.x, w.y, z))
                    } else {
                        appendSixFaceArcTapCube(to: &arcTapBoxVerts, center: SIMD3<Float>(w.x, w.y, z))
                    }
                }
            }
        }

        // Simultaneous Double-Hit Tie Lines (天地双押连线)
        for conn in cachedConnections where !hidden.contains(conn.timingGroupID) {
            guard let integrator = transport.timingEngine.integrator(for: conn.timingGroupID) else { continue }
            let nowFP = integrator.floorPosition(at: nowMs)
            let z = -Float(integrator.floorPosition(at: Double(conn.timeMs)) - nowFP) * zScale
            if z < zMin || z > 0.15 { continue }
            appendLine3D(
                to: &solidAuxVerts,
                a: SIMD3<Float>(conn.worldAX, conn.worldAY, z),
                b: SIMD3<Float>(conn.worldBX, conn.worldBY, z),
                thickness: 0.022,
                color: SIMD4<Float>(0.92, 0.96, 1.0, 0.78)
            )
        }

        // Draw Solid Shadows, Arc Curtains & Tie Lines
        if !solidAuxVerts.isEmpty {
            encoder.setRenderPipelineState(solidPipeline)
            encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)
            submitVertices(encoder: encoder, verts: solidAuxVerts)
        }

        // Draw Standard Alpha-Blended Textured Note Layers
        encoder.setRenderPipelineState(texturedPipeline)
        encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)
        drawBatch(encoder: encoder, verts: holdNormalVerts, texture: holdTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: holdHiVerts, texture: holdHighlightTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: tapVerts, texture: tapNoteTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: heightStemVerts, texture: heightIndicatorTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: arcBodyVerts, texture: arcBodyTexture, sampler: repeatVSampler)
        drawBatch(encoder: encoder, verts: arcBodyHiVerts, texture: arcBodyHighlightTexture, sampler: repeatVSampler)
        drawBatch(encoder: encoder, verts: arcTapBoxVerts, texture: arcTapBoxTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: arcTapSfxBoxVerts, texture: arcTapSfxBoxTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: arcCapSolidVerts, texture: arcCapTexture, sampler: clampSampler)

        // Build Ease-Out 4×4 Touch Shockwave Ring (`touch_effect.png`), Additive Crystal Shatter (`note_*.png`),
        // Critical Line Horizontal Hit Flash, Impact X-Flare & Judgment + EARLY/LATE Floating Badges
        var touchRingVerts: [TrackVertex] = []
        var particleAdditiveVerts: [TrackVertex] = []
        var impactXFlareAdditiveVerts: [TrackVertex] = []
        var critFlashAdditiveVerts: [TrackVertex] = []
        var pureBadgeVerts: [TrackVertex] = []
        var farBadgeVerts: [TrackVertex] = []
        var lostBadgeVerts: [TrackVertex] = []
        var earlyTagVerts: [TrackVertex] = []
        var lateTagVerts: [TrackVertex] = []

        for fx in judgment.activeHitEffects {
            let ageMs = Float(max(0.0, nowMs - fx.spawnChartTimeMs))
            let p = min(1.0, ageMs / 290.0)
            // Snappy ease-out curve matching Arcaea's hit shockwave expansion & floating badge motion
            let easeOut = 1.0 - pow(1.0 - p, 2.4)
            let fadeIn = min(1.0, p * 9.0)
            let fadeOut = pow(max(0.0, 1.0 - p), 1.45)
            let wx = Float(fx.worldX)
            let wy = Float(fx.worldY)

            if fx.grade != .lost && !fx.isContinuousTick {
                // 1. Ease-Out Expanding Circular Shockwave Ring (`img/touch_effect.png`: 4×4 sheet, 14 frames)
                if p < 0.92 {
                    let ringP = min(1.0, p / 0.92)
                    let ringEase = 1.0 - pow(1.0 - ringP, 2.0)
                    let ringFrame = min(13, max(0, Int(ringEase * 14.0)))
                    let rCol = Float(ringFrame % 4)
                    let rRow = Float(ringFrame / 4)
                    let ringHalf: Float = (fx.isSkyHit ? 0.72 : 0.68) * (0.76 + ringEase * 0.42)
                    let ringColor = (fx.grade == .far)
                        ? SIMD4<Float>(1.0, 0.82, 0.45, fadeOut * 0.92)
                        : SIMD4<Float>(0.88, 0.82, 0.98, fadeOut * 0.94)
                    appendVerticalQuadUV(
                        to: &touchRingVerts,
                        minX: wx - ringHalf, maxX: wx + ringHalf,
                        minY: wy - ringHalf, maxY: wy + ringHalf,
                        z: 0.042,
                        u0: rCol * 0.25, v0: (rRow + 1) * 0.25, u1: (rCol + 1) * 0.25, v1: rRow * 0.25,
                        color: ringColor
                    )
                }

                // 2. Ease-Out 4×4 Additive Crystal Shatter (`particle/note_light/conflict/colorless.png`)
                let frameIdx = min(15, max(0, Int(easeOut * 16.0)))
                let col = Float(frameIdx % 4)
                let row = Float(frameIdx / 4)
                let burstHalf: Float = (fx.grade == .shinyPure ? 0.94 : 0.80) * (0.86 + easeOut * 0.22)
                let tint: SIMD4<Float> = (fx.grade == .far)
                    ? SIMD4<Float>(1.0, 0.78, 0.32, fadeOut * 0.96)
                    : SIMD4<Float>(1.0, 0.94, 1.0, fadeOut * 0.98)
                appendVerticalQuadUV(
                    to: &particleAdditiveVerts,
                    minX: wx - burstHalf, maxX: wx + burstHalf,
                    minY: wy - burstHalf, maxY: wy + burstHalf,
                    z: 0.048,
                    u0: col * 0.25, v0: (row + 1) * 0.25, u1: (col + 1) * 0.25, v1: row * 0.25,
                    color: tint
                )

                // 3. Sharp Impact X-Flare (`particle_arc.png`) & Ground Critical-Line Horizontal Sweep Flash
                if p < 0.48 {
                    let fp = p / 0.48
                    let flareEase = 1.0 - pow(1.0 - fp, 2.2)
                    let flareFade = pow(1.0 - fp, 1.6)
                    let flareR: Float = 0.50 + flareEase * 0.48
                    let flareTint = fx.isSkyHit
                        ? SIMD4<Float>(0.96, 0.78, 1.0, flareFade * 0.98)
                        : SIMD4<Float>(0.85, 0.92, 1.0, flareFade * 0.98)
                    appendRotatedVerticalQuad(
                        to: &impactXFlareAdditiveVerts,
                        center: SIMD3<Float>(wx, wy, 0.052),
                        halfSize: flareR,
                        angleRad: 0.0,
                        color: flareTint
                    )

                    if !fx.isSkyHit {
                        // Horizontal laser flash sweeping along critical line at z = 0 (`vulcanus.mp4` 01:28/01:29)
                        let streakHalfW: Float = 0.42 + flareEase * 1.15
                        appendTexturedFlatQuad(
                            to: &critFlashAdditiveVerts,
                            minX: wx - streakHalfW, maxX: wx + streakHalfW, y: 0.019,
                            zNear: 0.095, zFar: -0.095,
                            color: SIMD4<Float>(0.94, 0.86, 1.0, flareFade * 0.88)
                        )
                    }
                }
            }

            // Ease-Out Floating Judgment Word Sprite (`◆ PURE ◆`, `FAR`, `LOST`)
            let floatY = wy + (fx.isSkyHit ? 0.30 : 0.26) + easeOut * 0.24
            let badgeW: Float = 0.34
            let badgeH: Float = 0.32
            let badgeAlpha = fadeIn * min(1.0, fadeOut * 1.45)
            switch fx.grade {
            case .shinyPure, .pure:
                appendVerticalQuad(
                    to: &pureBadgeVerts,
                    minX: wx - badgeW, maxX: wx + badgeW,
                    minY: floatY - badgeH, maxY: floatY + badgeH,
                    z: 0.065,
                    color: SIMD4<Float>(1, 1, 1, badgeAlpha)
                )
            case .far:
                appendVerticalQuad(
                    to: &farBadgeVerts,
                    minX: wx - badgeW, maxX: wx + badgeW,
                    minY: floatY - badgeH, maxY: floatY + badgeH,
                    z: 0.065,
                    color: SIMD4<Float>(1, 1, 1, badgeAlpha)
                )
            case .lost:
                appendVerticalQuad(
                    to: &lostBadgeVerts,
                    minX: wx - badgeW, maxX: wx + badgeW,
                    minY: floatY - badgeH, maxY: floatY + badgeH,
                    z: 0.065,
                    color: SIMD4<Float>(1, 1, 1, badgeAlpha)
                )
            }

            // Crisp `EARLY` (cyan) / `LATE` (coral-red) Timing Bias Tag floating directly above non-Shiny Pure & Far badges
            if showEarlyLateHints && !fx.isContinuousTick && fx.bias != .exact && (fx.grade == .pure || fx.grade == .far) {
                let tagW: Float = 0.29
                let tagH: Float = 0.095
                let tagY = floatY + 0.26
                if fx.bias == .early {
                    appendVerticalQuad(
                        to: &earlyTagVerts,
                        minX: wx - tagW, maxX: wx + tagW,
                        minY: tagY - tagH, maxY: tagY + tagH,
                        z: 0.068,
                        color: SIMD4<Float>(1, 1, 1, badgeAlpha)
                    )
                } else {
                    appendVerticalQuad(
                        to: &lateTagVerts,
                        minX: wx - tagW, maxX: wx + tagW,
                        minY: tagY - tagH, maxY: tagY + tagH,
                        z: 0.068,
                        color: SIMD4<Float>(1, 1, 1, badgeAlpha)
                    )
                }
            }
        }

        // Draw Expanding Circular Shockwave Rings (`touch_effect.png`) in crisp standard Alpha
        if let ringTex = touchEffectSheetTexture, !touchRingVerts.isEmpty {
            encoder.setRenderPipelineState(texturedPipeline)
            encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)
            drawBatch(encoder: encoder, verts: touchRingVerts, texture: ringTex, sampler: clampSampler)
        }

        // Draw Additive Glow VFX Pass (`sourceAlpha + one` -> blazing X-flares, crit-line flashes, imploding vortex & shatter!)
        encoder.setRenderPipelineState(additiveTexturedPipeline)
        encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)
        drawBatch(encoder: encoder, verts: critFlashAdditiveVerts, texture: criticalLineTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: arcCapAdditiveVerts, texture: burstFlareTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: arcSparkleAdditiveVerts, texture: arcHoldParticleTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: impactXFlareAdditiveVerts, texture: arcHoldParticleTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: particleAdditiveVerts, texture: hitParticleSheetTexture, sampler: clampSampler)

        // Draw Crisp Judgment Word Badges, EARLY/LATE Hints & Optional Debris Overlay in Standard Alpha Mode
        encoder.setRenderPipelineState(texturedPipeline)
        encoder.setVertexBytes(&uniforms, length: MemoryLayout<FrameUniforms>.stride, index: 1)
        drawBatch(encoder: encoder, verts: pureBadgeVerts, texture: hitPureBadgeTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: farBadgeVerts, texture: hitFarBadgeTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: lostBadgeVerts, texture: hitLostBadgeTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: earlyTagVerts, texture: earlyTagTexture, sampler: clampSampler)
        drawBatch(encoder: encoder, verts: lateTagVerts, texture: lateTagTexture, sampler: clampSampler)

        let debris = Float(snapshot.scene.arcahvDebrisIntensity)
        if debris > 0.01, let debTex = debrisTexture {
            var debVerts: [TrackVertex] = []
            appendVerticalQuad(
                to: &debVerts,
                minX: -4.2, maxX: 4.2,
                minY: -0.5, maxY: 3.6,
                z: -3.0,
                color: SIMD4<Float>(1, 1, 1, debris * 0.80)
            )
            drawBatch(encoder: encoder, verts: debVerts, texture: debTex, sampler: clampSampler)
        }
    }

    // MARK: - Batch Draw & Geometry Helpers

    private func drawBatch(
        encoder: MTLRenderCommandEncoder,
        verts: [TrackVertex],
        texture: MTLTexture,
        sampler: MTLSamplerState
    ) {
        guard !verts.isEmpty else { return }
        encoder.setFragmentTexture(texture, index: 0)
        encoder.setFragmentSamplerState(sampler, index: 0)
        submitVertices(encoder: encoder, verts: verts)
    }

    private func submitVertices(encoder: MTLRenderCommandEncoder, verts: [TrackVertex]) {
        guard !verts.isEmpty else { return }
        let byteLength = verts.count * MemoryLayout<TrackVertex>.stride
        if byteLength <= 4096 {
            verts.withUnsafeBufferPointer { buf in
                if let base = buf.baseAddress {
                    encoder.setVertexBytes(base, length: byteLength, index: 0)
                    encoder.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: verts.count)
                }
            }
        } else {
            verts.withUnsafeBytes { rawBuf in
                guard let base = rawBuf.baseAddress,
                      let mtlBuf = device.makeBuffer(bytes: base, length: byteLength, options: .storageModeShared) else {
                    return
                }
                encoder.setVertexBuffer(mtlBuf, offset: 0, index: 0)
                encoder.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: verts.count)
            }
        }
    }

    private func appendScreenQuad(
        to verts: inout [TrackVertex],
        minX: Float, maxX: Float,
        minY: Float, maxY: Float,
        color: SIMD4<Float>
    ) {
        let p0 = TrackVertex(position: [minX, minY, 0], texCoord: [0, 1], color: color)
        let p1 = TrackVertex(position: [maxX, minY, 0], texCoord: [1, 1], color: color)
        let p2 = TrackVertex(position: [minX, maxY, 0], texCoord: [0, 0], color: color)
        let p3 = TrackVertex(position: [maxX, maxY, 0], texCoord: [1, 0], color: color)
        verts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
    }

    private func appendTexturedFlatQuad(
        to verts: inout [TrackVertex],
        minX: Float, maxX: Float, y: Float,
        zNear: Float, zFar: Float,
        color: SIMD4<Float>
    ) {
        let p0 = TrackVertex(position: [minX, y, zFar], texCoord: [0, 0], color: color)
        let p1 = TrackVertex(position: [maxX, y, zFar], texCoord: [1, 0], color: color)
        let p2 = TrackVertex(position: [minX, y, zNear], texCoord: [0, 1], color: color)
        let p3 = TrackVertex(position: [maxX, y, zNear], texCoord: [1, 1], color: color)
        verts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
    }

    private func appendVerticalQuad(
        to verts: inout [TrackVertex],
        minX: Float, maxX: Float,
        minY: Float, maxY: Float,
        z: Float,
        color: SIMD4<Float>
    ) {
        appendVerticalQuadUV(
            to: &verts,
            minX: minX, maxX: maxX, minY: minY, maxY: maxY, z: z,
            u0: 0, v0: 1, u1: 1, v1: 0,
            color: color
        )
    }

    private func appendVerticalQuadUV(
        to verts: inout [TrackVertex],
        minX: Float, maxX: Float,
        minY: Float, maxY: Float,
        z: Float,
        u0: Float, v0: Float, u1: Float, v1: Float,
        color: SIMD4<Float>
    ) {
        let p0 = TrackVertex(position: [minX, minY, z], texCoord: [u0, v0], color: color)
        let p1 = TrackVertex(position: [maxX, minY, z], texCoord: [u1, v0], color: color)
        let p2 = TrackVertex(position: [minX, maxY, z], texCoord: [u0, v1], color: color)
        let p3 = TrackVertex(position: [maxX, maxY, z], texCoord: [u1, v1], color: color)
        verts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
    }

    private func appendRotatedVerticalQuad(
        to verts: inout [TrackVertex],
        center: SIMD3<Float>,
        halfSize: Float,
        angleRad: Float,
        color: SIMD4<Float>
    ) {
        let c = cos(angleRad)
        let s = sin(angleRad)
        let dx0 = (-halfSize * c + halfSize * s)
        let dy0 = (-halfSize * s - halfSize * c)
        let dx1 = ( halfSize * c + halfSize * s)
        let dy1 = ( halfSize * s - halfSize * c)
        let dx2 = (-halfSize * c - halfSize * s)
        let dy2 = (-halfSize * s + halfSize * c)
        let dx3 = ( halfSize * c - halfSize * s)
        let dy3 = ( halfSize * s + halfSize * c)
        let p0 = TrackVertex(position: [center.x + dx0, center.y + dy0, center.z], texCoord: [0, 1], color: color)
        let p1 = TrackVertex(position: [center.x + dx1, center.y + dy1, center.z], texCoord: [1, 1], color: color)
        let p2 = TrackVertex(position: [center.x + dx2, center.y + dy2, center.z], texCoord: [0, 0], color: color)
        let p3 = TrackVertex(position: [center.x + dx3, center.y + dy3, center.z], texCoord: [1, 0], color: color)
        verts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
    }

    private func appendRibbonSegment(
        to verts: inout [TrackVertex],
        a: SIMD3<Float>, b: SIMD3<Float>,
        halfWidth: Float,
        color: SIMD4<Float>
    ) {
        let aL = TrackVertex(position: [a.x - halfWidth, a.y, a.z], texCoord: [0, 0], color: color)
        let aR = TrackVertex(position: [a.x + halfWidth, a.y, a.z], texCoord: [1, 0], color: color)
        let bL = TrackVertex(position: [b.x - halfWidth, b.y, b.z], texCoord: [0, 1], color: color)
        let bR = TrackVertex(position: [b.x + halfWidth, b.y, b.z], texCoord: [1, 1], color: color)
        verts.append(contentsOf: [aL, aR, bL, bL, aR, bR])
    }

    private func appendPrismArcSegment(
        to verts: inout [TrackVertex],
        a: SIMD3<Float>, b: SIMD3<Float>,
        halfWidth: Float, height: Float,
        v0: Float, v1: Float,
        color: SIMD4<Float>
    ) {
        let ridgeColor = SIMD4<Float>(min(1.0, color.x + 0.16), min(1.0, color.y + 0.16), min(1.0, color.z + 0.16), color.w)
        let sideColor = SIMD4<Float>(color.x * 0.85, color.y * 0.85, color.z * 0.85, color.w * 0.90)

        let aTop = TrackVertex(position: [a.x, a.y + height, a.z], texCoord: [0.5, v0], color: ridgeColor)
        let bTop = TrackVertex(position: [b.x, b.y + height, b.z], texCoord: [0.5, v1], color: ridgeColor)
        let aL = TrackVertex(position: [a.x - halfWidth, a.y - height * 0.3, a.z], texCoord: [0, v0], color: sideColor)
        let bL = TrackVertex(position: [b.x - halfWidth, b.y - height * 0.3, b.z], texCoord: [0, v1], color: sideColor)
        let aR = TrackVertex(position: [a.x + halfWidth, a.y - height * 0.3, a.z], texCoord: [1, v0], color: sideColor)
        let bR = TrackVertex(position: [b.x + halfWidth, b.y - height * 0.3, b.z], texCoord: [1, v1], color: sideColor)

        verts.append(contentsOf: [aL, aTop, bL, bL, aTop, bTop])
        verts.append(contentsOf: [aTop, aR, bTop, bTop, aR, bR])
    }

    private func appendSixFaceArcTapCube(to verts: inout [TrackVertex], center: SIMD3<Float>) {
        let hw: Float = 0.42
        let hh: Float = 0.068
        let hd: Float = 0.14
        let topTint = SIMD4<Float>(1.0, 1.0, 1.0, 0.98)
        let frontTint = SIMD4<Float>(0.88, 0.92, 0.98, 0.98)
        let sideTint = SIMD4<Float>(0.76, 0.80, 0.88, 0.96)

        appendTexturedFlatQuad(to: &verts, minX: center.x - hw, maxX: center.x + hw, y: center.y + hh, zNear: center.z + hd, zFar: center.z - hd, color: topTint)
        appendTexturedFlatQuad(to: &verts, minX: center.x - hw, maxX: center.x + hw, y: center.y - hh, zNear: center.z - hd, zFar: center.z + hd, color: sideTint)
        appendVerticalQuad(to: &verts, minX: center.x - hw, maxX: center.x + hw, minY: center.y - hh, maxY: center.y + hh, z: center.z + hd, color: frontTint)
        appendVerticalQuad(to: &verts, minX: center.x + hw, maxX: center.x - hw, minY: center.y - hh, maxY: center.y + hh, z: center.z - hd, color: sideTint)

        let l0 = TrackVertex(position: [center.x - hw, center.y - hh, center.z - hd], texCoord: [0, 1], color: sideTint)
        let l1 = TrackVertex(position: [center.x - hw, center.y - hh, center.z + hd], texCoord: [1, 1], color: sideTint)
        let l2 = TrackVertex(position: [center.x - hw, center.y + hh, center.z - hd], texCoord: [0, 0], color: sideTint)
        let l3 = TrackVertex(position: [center.x - hw, center.y + hh, center.z + hd], texCoord: [1, 0], color: sideTint)
        verts.append(contentsOf: [l0, l1, l2, l2, l1, l3])

        let r0 = TrackVertex(position: [center.x + hw, center.y - hh, center.z + hd], texCoord: [0, 1], color: sideTint)
        let r1 = TrackVertex(position: [center.x + hw, center.y - hh, center.z - hd], texCoord: [1, 1], color: sideTint)
        let r2 = TrackVertex(position: [center.x + hw, center.y + hh, center.z + hd], texCoord: [0, 0], color: sideTint)
        let r3 = TrackVertex(position: [center.x + hw, center.y + hh, center.z - hd], texCoord: [1, 0], color: sideTint)
        verts.append(contentsOf: [r0, r1, r2, r2, r1, r3])
    }

    private func appendLine3D(
        to verts: inout [TrackVertex],
        a: SIMD3<Float>, b: SIMD3<Float>,
        thickness: Float,
        color: SIMD4<Float>
    ) {
        let delta = b - a
        let len = simd_length(SIMD2<Float>(delta.x, delta.y))
        guard len > 1e-4 else { return }
        let nx = (-delta.y / len) * thickness
        let ny = (delta.x / len) * thickness
        let p0 = TrackVertex(position: [a.x - nx, a.y - ny, a.z], texCoord: [0, 0], color: color)
        let p1 = TrackVertex(position: [a.x + nx, a.y + ny, a.z], texCoord: [1, 0], color: color)
        let p2 = TrackVertex(position: [b.x - nx, b.y - ny, b.z], texCoord: [0, 1], color: color)
        let p3 = TrackVertex(position: [b.x + nx, b.y + ny, b.z], texCoord: [1, 1], color: color)
        verts.append(contentsOf: [p0, p1, p2, p2, p1, p3])
    }

    private static func loadTexture(device: MTLDevice, url: URL?) -> MTLTexture? {
        guard let url else { return nil }
        let loader = MTKTextureLoader(device: device)
        return try? loader.newTexture(URL: url, options: [.SRGB: false])
    }

    private static func makeSolidTexture(device: MTLDevice, rgba: [UInt8]) -> MTLTexture? {
        let desc = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba8Unorm, width: 1, height: 1, mipmapped: false)
        guard let tex = device.makeTexture(descriptor: desc) else { return nil }
        tex.replace(region: MTLRegionMake2D(0, 0, 1, 1), mipmapLevel: 0, withBytes: rgba, bytesPerRow: 4)
        return tex
    }
}
#endif
