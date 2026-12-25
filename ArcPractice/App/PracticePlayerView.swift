import SwiftUI
import QuartzCore
import ChartCore
import AudioSyncEngine
import LibraryManager
import TrackRenderer

#if canImport(MetalKit) && canImport(UIKit)
import MetalKit
import UIKit

struct MetalTrackViewRepresentable: UIViewRepresentable {
    let transport: PracticeTransportController
    let speedConfig: PlaybackSpeedConfig
    let gameplaySkin: ResolvedGameplaySkin
    let onFrameSampled: (PracticeFrameOutput) -> Void

    final class Coordinator {
        var renderer: MetalTrackRenderer?
        var appliedSkin: ResolvedGameplaySkin?
    }

    func makeCoordinator() -> Coordinator { Coordinator() }

    func makeUIView(context: Context) -> InteractiveMetalTrackView {
        let view = InteractiveMetalTrackView(frame: .zero, device: MTLCreateSystemDefaultDevice())
        let renderer = MetalTrackRenderer(mtkView: view)
        renderer?.transport = transport
        renderer?.speedConfig = speedConfig
        renderer?.applyGameplaySkin(gameplaySkin)
        renderer?.onFrameSampled = onFrameSampled
        context.coordinator.renderer = renderer
        context.coordinator.appliedSkin = gameplaySkin
        return view
    }

    func updateUIView(_ uiView: InteractiveMetalTrackView, context: Context) {
        context.coordinator.renderer?.transport = transport
        context.coordinator.renderer?.speedConfig = speedConfig
        if context.coordinator.appliedSkin != gameplaySkin {
            context.coordinator.renderer?.applyGameplaySkin(gameplaySkin)
            context.coordinator.appliedSkin = gameplaySkin
        }
    }
}
#endif

/// Full-screen chart practice player featuring:
/// - 120Hz Interactive Metal 2.5D chart canvas textured with authentic `assets` skins (Light / Conflict / Colorless)
/// - Native `tap.wav` / `arc.wav` + per-chart custom arc SFX (with synthesized zero-copyright fallback)
/// - Live Score (`00'000'000` in Exo typography), Combo (`GeosansLight`), PM/FR badge & Early/Late mean offset HUD
/// - 1,536-bin symmetric audio waveform timeline with upper-band draggable A/B loop markers
/// - Signalsmith double-precision 32-bit float speed cache, base-rate device offset calibration & opacity sliders
public struct PracticePlayerView: View {
    @EnvironmentObject private var env: AppEnvironment
    @EnvironmentObject private var preferences: PracticePreferencesStore
    @EnvironmentObject private var themeOverrides: ThemeOverrideManager
    @EnvironmentObject private var skinManager: AssetSkinManager
    @Environment(\.dismiss) private var dismiss

    public let song: SongEntry
    public let chartFileURL: URL
    public let audioFileURL: URL

    @State private var document: ChartDocument?
    @State private var timeline: ChartTimelineModel?
    @State private var waveformPeaks: [Float] = []
    @State private var transport: PracticeTransportController?
    @State private var activeSkin: ResolvedGameplaySkin?
    @State private var isPanelVisible = true
    @State private var isPlaying = false
    @State private var isCachingAudio = false
    @State private var cacheProgress: Double = 0.0
    @State private var currentTimeMs: Double = 0.0
    @State private var leadInRemainingSec: Double = 0.0
    @State private var isSixKeyActive: Bool = false
    @State private var stats = JudgmentStats()
    @State private var loopRange = LoopRange()
    @State private var errorMessage: String?

    public init(song: SongEntry, chartFileURL: URL, audioFileURL: URL) {
        self.song = song
        self.chartFileURL = chartFileURL
        self.audioFileURL = audioFileURL
    }

    public var body: some View {
        ZStack {
            Color.black.ignoresSafeArea()

            #if canImport(MetalKit) && canImport(UIKit)
            if let transport, let skin = activeSkin {
                MetalTrackViewRepresentable(
                    transport: transport,
                    speedConfig: preferences.speedConfig,
                    gameplaySkin: skin,
                    onFrameSampled: { frameOut in
                        DispatchQueue.main.async {
                            self.currentTimeMs = frameOut.clockSample.chartTimeMs
                            self.leadInRemainingSec = frameOut.clockSample.leadInRemainingSec
                            self.isSixKeyActive = frameOut.visualSnapshot.scene.isSixKeyActive
                            self.stats = frameOut.judgment.stats
                            self.isPlaying = (frameOut.clockSample.phase == .playing || frameOut.clockSample.leadInRemainingSec > 0)
                        }
                    }
                )
                .ignoresSafeArea()
            }
            #endif

            // 3.0s absolute wall-clock lead-in countdown badge
            if leadInRemainingSec > 0.01 {
                VStack(spacing: 6) {
                    Text(String(format: "%.1f", ceil(leadInRemainingSec * 10) / 10))
                        .font(AppTypography.scoreFont(size: 62))
                        .foregroundStyle(.white)
                    Text("预备阶段（绝对 3 秒）")
                        .font(.caption)
                        .foregroundStyle(.white.opacity(0.85))
                }
                .padding(24)
                .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 18))
                .allowsHitTesting(false)
            }

            VStack {
                // Top Bar + Live Gameplay & Offset Analyzer HUD
                HStack(alignment: .top) {
                    Button {
                        dismiss()
                    } label: {
                        Image(systemName: "chevron.left.circle.fill")
                            .font(.title2)
                            .foregroundStyle(.white)
                    }
                    .opacity(preferences.entryButtonOpacity)

                    Spacer()

                    gameplayHUD
                        .allowsHitTesting(false)

                    Spacer()

                    HStack(spacing: 8) {
                        if isSixKeyActive {
                            Text("6K")
                                .font(.caption.bold())
                                .padding(.horizontal, 8)
                                .padding(.vertical, 4)
                                .background(Color.purple.opacity(0.82), in: Capsule())
                        }

                        Button {
                            withAnimation(.easeInOut(duration: 0.2)) {
                                isPanelVisible.toggle()
                            }
                        } label: {
                            Label(isPanelVisible ? "收起面板" : "练习面板", systemImage: "slider.horizontal.3")
                                .font(.subheadline.bold())
                                .padding(.horizontal, 12)
                                .padding(.vertical, 8)
                                .background(Color.black.opacity(0.65), in: Capsule())
                                .foregroundStyle(.white)
                        }
                        .opacity(preferences.entryButtonOpacity)
                    }
                }
                .padding(.horizontal, 16)
                .padding(.top, 10)

                Spacer()

                if isPanelVisible {
                    practiceControlPanel
                        .opacity(preferences.panelOpacity)
                        .padding(.horizontal, 16)
                        .padding(.bottom, 10)
                }
            }

            if isCachingAudio {
                VStack(spacing: 10) {
                    ProgressView(value: cacheProgress)
                        .frame(width: 200)
                    Text("正在生成 Signalsmith 双精度变速缓存 \(Int(cacheProgress * 100))%")
                        .font(.caption)
                        .foregroundStyle(.white)
                }
                .padding(20)
                .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 14))
            }
        }
        .onLongPressGesture(minimumDuration: 1.0) {
            isPanelVisible = true
        }
        .task {
            await loadChartAudioSkinAndWaveform()
        }
        .alert("加载错误", isPresented: Binding(get: { errorMessage != nil }, set: { if !$0 { errorMessage = nil } })) {
            Button("确定", role: .cancel) {}
        } message: {
            Text(errorMessage ?? "")
        }
    }

    private var gameplayHUD: some View {
        VStack(spacing: 3) {
            HStack(spacing: 12) {
                Text(formatScore(stats.score))
                    .font(AppTypography.scoreFont(size: 25))
                    .foregroundStyle(.white)

                if stats.combo > 1 {
                    Text("\(stats.combo) COMBO")
                        .font(AppTypography.comboFont(size: 16))
                        .foregroundStyle(stats.isPureMemory ? .cyan : .white)
                }

                if stats.isPureMemory {
                    Text("PM")
                        .font(.caption2.bold())
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Color.cyan.opacity(0.85), in: Capsule())
                } else if stats.isFullRecall {
                    Text("FR")
                        .font(.caption2.bold())
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Color.purple.opacity(0.85), in: Capsule())
                }
            }

            HStack(spacing: 10) {
                Text("PURE \(stats.pureCount) (+\(stats.shinyPureCount))")
                    .foregroundStyle(.cyan)
                Text("FAR \(stats.farCount) (E\(stats.farEarlyCount)/L\(stats.farLateCount))")
                    .foregroundStyle(.orange)
                Text("LOST \(stats.lostCount)")
                    .foregroundStyle(.red.opacity(0.9))
                if stats.tapSampleCount > 0 {
                    Text(String(format: "均偏 %+.1fms", stats.meanTapOffsetMs))
                        .foregroundStyle(.yellow)
                }
            }
            .font(.system(size: 11, weight: .medium, design: .monospaced))
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 6)
        .background(Color.black.opacity(0.48), in: RoundedRectangle(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color.white.opacity(0.14), lineWidth: 1))
    }

    private var practiceControlPanel: some View {
        VStack(spacing: 8) {
            // Row 1: Transport, AutoPlay, A-B Loop & Separated Offsets
            HStack(spacing: 10) {
                Button {
                    togglePlayPause()
                } label: {
                    Label(isPlaying ? "暂停" : "播放", systemImage: isPlaying ? "pause.fill" : "play.fill")
                }
                .buttonStyle(.borderedProminent)

                Button {
                    transport?.replay(atHostTime: CACurrentMediaTime())
                } label: {
                    Label("重播", systemImage: "arrow.counterclockwise")
                }
                .buttonStyle(.bordered)

                Toggle("自动播放", isOn: Binding(
                    get: { preferences.autoPlayEnabled },
                    set: { newVal in
                        preferences.autoPlayEnabled = newVal
                        transport?.isAutoPlayEnabled = newVal
                    }
                ))
                .toggleStyle(.button)

                Button("设 A") {
                    loopRange.startMs = max(0, min(currentTimeMs, loopRange.endMs - 1000))
                    transport?.loopRange = loopRange
                }
                .buttonStyle(.bordered)

                Button("设 B") {
                    loopRange.endMs = max(loopRange.startMs + 1000, currentTimeMs)
                    transport?.loopRange = loopRange
                }
                .buttonStyle(.bordered)

                Toggle("片段循环", isOn: Binding(
                    get: { loopRange.isEnabled },
                    set: { val in
                        loopRange.isEnabled = val
                        transport?.loopRange = loopRange
                    }
                ))
                .toggleStyle(.button)

                Spacer()

                HStack(spacing: 4) {
                    Text("音偏\(preferences.userAudioOffsetBaseMs)ms")
                        .font(.caption2.monospacedDigit())
                    Stepper("", value: $preferences.userAudioOffsetBaseMs, in: -500...500, step: 5)
                        .labelsHidden()
                        .onChange(of: preferences.userAudioOffsetBaseMs) { _ in syncCalibration() }

                    Text("判偏\(preferences.judgeOffsetBaseMs)ms")
                        .font(.caption2.monospacedDigit())
                    Stepper("", value: $preferences.judgeOffsetBaseMs, in: -300...300, step: 5)
                        .labelsHidden()
                        .onChange(of: preferences.judgeOffsetBaseMs) { _ in syncCalibration() }
                }

                Text(formatTime(currentTimeMs))
                    .font(.system(.caption, design: .monospaced))
                    .foregroundStyle(.white.opacity(0.9))
            }

            // Row 2: Dual-layer Audio Waveform + Note Timeline with top-28% draggable A/B markers
            if let timeline {
                ChartTimelineView(
                    timeline: timeline,
                    waveformPeaks: waveformPeaks,
                    currentTimeMs: currentTimeMs,
                    loopRange: loopRange,
                    onScrubChanged: { targetMs in
                        _ = transport?.scrub(toChartTimeMs: targetMs)
                        currentTimeMs = targetMs
                    },
                    onScrubEnded: { targetMs in
                        transport?.endScrub(atChartTimeMs: targetMs, startLeadIn: false, atHostTime: CACurrentMediaTime())
                        currentTimeMs = targetMs
                    },
                    onLoopMarkerChanged: { isStart, markerMs in
                        if isStart {
                            loopRange.startMs = markerMs
                        } else {
                            loopRange.endMs = markerMs
                        }
                        transport?.loopRange = loopRange
                    }
                )
            }

            // Row 3: 0.01x Speed, Pitch, Scroll-follow, and Opacity sliders
            HStack(spacing: 12) {
                HStack(spacing: 6) {
                    Button("-0.01") { adjustSpeed(deltaCenti: -1) }
                        .buttonStyle(.bordered)
                    Text(preferences.speedConfig.formattedRate)
                        .font(.system(.subheadline, design: .monospaced).bold())
                        .frame(width: 56)
                    Button("+0.01") { adjustSpeed(deltaCenti: 1) }
                        .buttonStyle(.bordered)
                    Button("1.00×") { setSpeed(rateCenti: 100) }
                        .buttonStyle(.bordered)
                }

                Toggle("保原调", isOn: Binding(
                    get: { preferences.speedConfig.preservePitch },
                    set: { val in
                        preferences.speedConfig.preservePitch = val
                        Task { await reloadAudioForCurrentSpeed() }
                    }
                ))
                .toggleStyle(.button)

                Toggle("流速随倍速", isOn: Binding(
                    get: { preferences.speedConfig.scrollFollowsRate },
                    set: { val in
                        preferences.speedConfig.scrollFollowsRate = val
                        transport?.clock.updateSpeedConfig(preferences.speedConfig, atHostTime: CACurrentMediaTime())
                    }
                ))
                .toggleStyle(.button)

                Spacer()

                HStack(spacing: 8) {
                    Text("面板")
                        .font(.caption2)
                    Slider(value: $preferences.panelOpacity, in: 0.15...1.0)
                        .frame(width: 72)
                    Text("按钮")
                        .font(.caption2)
                    Slider(value: $preferences.entryButtonOpacity, in: 0.10...1.0)
                        .frame(width: 72)
                }
            }
        }
        .padding(12)
        .background(Color(red: 0.09, green: 0.10, blue: 0.14).opacity(0.92), in: RoundedRectangle(cornerRadius: 16))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(Color.white.opacity(0.15), lineWidth: 1))
    }

    // MARK: - Actions

    private func loadChartAudioSkinAndWaveform() async {
        do {
            let doc = try AFFParser(options: AFFParserOptions(strictMode: false)).parse(fileURL: chartFileURL)
            let tl = TimelineBuilder.build(from: doc, bucketCount: 160)
            let songDir = chartFileURL.deletingLastPathComponent()
            let skin = skinManager.resolveGameplaySkin(
                for: song,
                songDirectory: songDir,
                themeOverrides: themeOverrides
            )

            #if canImport(AVFoundation)
            let backend = AVAudioPlaybackBackend(preloadDefaultSFX: true)
            if let tapWav = skin.tapAudioURL {
                try? backend.preloadHitSound(.tap, fileURL: tapWav)
            }
            if let arcWav = skin.arcAudioURL {
                try? backend.preloadHitSound(.skyTap, fileURL: arcWav)
            }
            // Preload any chart-specific custom arc SFX (e.g. glass_wav / custom wav)
            let uniqueCustomSfx = Set(doc.allArcs.map(\.hitSound).filter { !$0.isEmpty && $0.lowercased() != "none" })
            for fxName in uniqueCustomSfx {
                if let customURL = skinManager.resolveCustomArcSFX(named: fxName, songDirectory: songDir) {
                    try? backend.preloadHitSound(.custom(fxName), fileURL: customURL)
                }
            }
            #else
            fatalError("AVFoundation required")
            #endif

            let ctrl = PracticeTransportController(
                document: doc,
                backend: backend,
                speedConfig: preferences.speedConfig,
                userAudioOffsetBaseMs: Double(preferences.userAudioOffsetBaseMs),
                judgeOffsetBaseMs: Double(preferences.judgeOffsetBaseMs)
            )
            ctrl.isAutoPlayEnabled = preferences.autoPlayEnabled
            self.document = doc
            self.timeline = tl
            self.activeSkin = skin
            self.transport = ctrl
            self.stats = ctrl.judgmentEngine.stats
            self.loopRange = LoopRange(startMs: 0, endMs: Double(max(1000, doc.maxTimeMs)), isEnabled: false)

            let waveURL = audioFileURL
            let maxMs = doc.maxTimeMs
            let affOff = doc.header.audioOffsetMs
            async let peaksTask = AudioWaveformExtractor.extractPeaks(
                audioURL: waveURL,
                chartDurationMs: maxMs,
                audioOffsetMs: affOff
            )
            await reloadAudioForCurrentSpeed()
            self.waveformPeaks = await peaksTask
        } catch {
            self.errorMessage = error.localizedDescription
        }
    }

    private func syncCalibration() {
        transport?.updateCalibration(
            userAudioOffsetBaseMs: Double(preferences.userAudioOffsetBaseMs),
            judgeOffsetBaseMs: Double(preferences.judgeOffsetBaseMs)
        )
    }

    private func reloadAudioForCurrentSpeed() async {
        guard let transport else { return }
        let speed = preferences.speedConfig
        isCachingAudio = !speed.isNativeOriginalSpeed
        cacheProgress = 0.0
        do {
            let resolved = try await env.audioCache.resolveAudio(
                sourceURL: audioFileURL,
                speedConfig: speed
            ) { progress in
                DispatchQueue.main.async {
                    self.cacheProgress = progress
                }
            }
            try transport.attachResolvedAudio(resolved, speedConfig: speed, atHostTime: CACurrentMediaTime())
            isCachingAudio = false
        } catch {
            isCachingAudio = false
            errorMessage = error.localizedDescription
        }
    }

    private func togglePlayPause() {
        guard let transport else { return }
        let now = CACurrentMediaTime()
        if isPlaying {
            transport.pause(atHostTime: now)
            isPlaying = false
        } else if currentTimeMs <= 0.0 {
            transport.startWithLeadIn(atSegmentStartMs: 0.0, atHostTime: now)
            isPlaying = true
        } else {
            try? transport.resume(atHostTime: now)
            isPlaying = true
        }
    }

    private func adjustSpeed(deltaCenti: Int) {
        var cfg = preferences.speedConfig
        cfg.step(by: deltaCenti)
        preferences.speedConfig = cfg
        Task { await reloadAudioForCurrentSpeed() }
    }

    private func setSpeed(rateCenti: Int) {
        var cfg = preferences.speedConfig
        cfg.setRateCenti(rateCenti)
        preferences.speedConfig = cfg
        Task { await reloadAudioForCurrentSpeed() }
    }

    private func formatTime(_ ms: Double) -> String {
        let clamped = max(0.0, ms) / 1000.0
        let mins = Int(clamped) / 60
        let secs = clamped.truncatingRemainder(dividingBy: 60.0)
        return String(format: "%02d:%05.2f", mins, secs)
    }

    private func formatScore(_ s: Int) -> String {
        let padded = String(format: "%08d", max(0, s))
        let a = padded.prefix(2)
        let b = padded.dropFirst(2).prefix(3)
        let c = padded.suffix(3)
        return "\(a)'\(b)'\(c)"
    }
}
