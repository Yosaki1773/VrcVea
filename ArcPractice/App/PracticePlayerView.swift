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
    let showEarlyLateHints: Bool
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
        renderer?.showEarlyLateHints = showEarlyLateHints
        renderer?.applyGameplaySkin(gameplaySkin)
        renderer?.onFrameSampled = onFrameSampled
        context.coordinator.renderer = renderer
        context.coordinator.appliedSkin = gameplaySkin
        return view
    }

    func updateUIView(_ uiView: InteractiveMetalTrackView, context: Context) {
        context.coordinator.renderer?.transport = transport
        context.coordinator.renderer?.speedConfig = speedConfig
        context.coordinator.renderer?.showEarlyLateHints = showEarlyLateHints
        if context.coordinator.appliedSkin != gameplaySkin {
            context.coordinator.renderer?.applyGameplaySkin(gameplaySkin)
            context.coordinator.appliedSkin = gameplaySkin
        }
    }
}
#endif

/// Angled chamfered HUD card matching Arcaea's top-left Pause & top-right Score/Song geometry.
private struct ChamferedCornerShape: Shape {
    let cutBottomLeft: CGFloat
    let cutBottomRight: CGFloat

    func path(in rect: CGRect) -> Path {
        var p = Path()
        p.move(to: CGPoint(x: rect.minX, y: rect.minY))
        p.addLine(to: CGPoint(x: rect.maxX, y: rect.minY))
        p.addLine(to: CGPoint(x: rect.maxX, y: rect.maxY - cutBottomRight))
        p.addLine(to: CGPoint(x: rect.maxX - cutBottomRight, y: rect.maxY))
        p.addLine(to: CGPoint(x: rect.minX + cutBottomLeft, y: rect.maxY))
        p.addLine(to: CGPoint(x: rect.minX, y: rect.maxY - cutBottomLeft))
        p.closeSubpath()
        return p
    }
}

/// Full-screen chart practice player featuring:
/// - 120Hz Interactive Metal 2.5D chart canvas with Additive Glow, dual-layer backgrounds,
///   1:1 steep perspective, full-screen-width `Sky Input` line & `skylabel.png`
/// - Authentic Arcaea 3-zone HUD:
///   1. Center-track giant translucent `GeosansLight` Combo + glowing PM/FR dots
///   2. Top-right angled Score (`03087583`), glowing progress bar, difficulty label & song jacket/title/artist
///   3. Top-left angled `PAUSE ||` button + vertical Recollection Rate gauge (0–100)
/// - Adjustable-opacity practice control drawer with 1,536-bin waveform, draggable A/B handles,
///   0.01× speed control, Signalsmith double-precision cache & separated audio/judge offset calibration
public struct PracticePlayerView: View {
    @EnvironmentObject private var env: AppEnvironment
    @EnvironmentObject private var preferences: PracticePreferencesStore
    @EnvironmentObject private var themeOverrides: ThemeOverrideManager
    @EnvironmentObject private var skinManager: AssetSkinManager
    @Environment(\.dismiss) private var dismiss

    public let song: SongEntry
    public let ratingClass: Int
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
    @State private var comboPopScale: CGFloat = 1.0
    @State private var loopRange = LoopRange()
    @State private var showClearBanner = false
    @State private var showResultOverlay = false
    @State private var hasTriggeredEndSequence = false
    @State private var shutterVisible = true
    @State private var shutterClosed = false
    @State private var shutterShowSongLoadCard = true
    @State private var errorMessage: String?

    public init(song: SongEntry, ratingClass: Int = 2, chartFileURL: URL, audioFileURL: URL) {
        self.song = song
        self.ratingClass = ratingClass
        self.chartFileURL = chartFileURL
        self.audioFileURL = audioFileURL
    }

    private var songProgress: Double {
        let dur = Double(max(1, document?.maxTimeMs ?? 1))
        return min(max(currentTimeMs / dur, 0.0), 1.0)
    }

    /// Visual-only Recollection Rate (`0...100`) for authentic left gauge feedback (never fails in practice mode).
    private var practiceRecollectionRate: Double {
        let total = max(1, stats.totalObjects)
        let gain = Double(stats.pureCount) * (100.0 / Double(max(40, total / 2)))
            + Double(stats.farCount) * (50.0 / Double(max(40, total / 2)))
        let loss = Double(stats.lostCount) * 2.0
        return min(100.0, max(0.0, gain - loss))
    }

    private var isLightSideUI: Bool {
        guard let skin = activeSkin else { return true }
        return !skin.side.isDarkTrackStyle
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
                    showEarlyLateHints: preferences.showEarlyLateHints,
                    onFrameSampled: { frameOut in
                        DispatchQueue.main.async {
                            self.currentTimeMs = frameOut.clockSample.chartTimeMs
                            self.leadInRemainingSec = frameOut.clockSample.leadInRemainingSec
                            self.isSixKeyActive = frameOut.visualSnapshot.scene.isSixKeyActive
                            self.stats = frameOut.judgment.stats
                            self.isPlaying = (frameOut.clockSample.phase == .playing || frameOut.clockSample.leadInRemainingSec > 0)
                            self.checkEndOfChartSequence(chartTimeMs: frameOut.clockSample.chartTimeMs)
                        }
                    }
                )
                .ignoresSafeArea()
            }
            #endif

            // 1. Center-Track Giant Translucent Combo + PM/FR Dots (positioned right below Sky Input line)
            centerTrackComboOverlay
                .allowsHitTesting(false)

            // 2. 3.0s Absolute Wall-Clock Lead-In Countdown Badge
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

            // 3. Top-Left Pause + Recollection Gauge & Top-Right Score / Song Header
            VStack(spacing: 0) {
                HStack(alignment: .top) {
                    topLeftPauseAndGauge
                    Spacer()
                    topRightScoreAndSongHeader
                }
                .padding(.top, 0)

                Spacer()

                // Floating Practice Drawer Toggle & Optional Panel
                if !isPanelVisible {
                    HStack {
                        Spacer()
                        Button {
                            withAnimation(.easeInOut(duration: 0.2)) {
                                isPanelVisible = true
                            }
                        } label: {
                            Label("练习面板", systemImage: "slider.horizontal.3")
                                .font(.caption.bold())
                                .padding(.horizontal, 12)
                                .padding(.vertical, 7)
                                .background(Color.black.opacity(0.62), in: Capsule())
                                .foregroundStyle(.white)
                        }
                        .opacity(preferences.entryButtonOpacity)
                        .padding(.trailing, 16)
                        .padding(.bottom, 10)
                    }
                } else {
                    practiceControlPanel
                        .opacity(preferences.panelOpacity)
                        .padding(.horizontal, 14)
                        .padding(.bottom, 8)
                }
            }

            if isCachingAudio && !shutterVisible {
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

            // 4. Authentic End-of-Chart Track Clear Banner (`PURE MEMORY` / `FULL RECALL` / `TRACK COMPLETE`)
            if showClearBanner && !showResultOverlay {
                TrackClearBannerView(stats: stats, skin: activeSkin)
                    .allowsHitTesting(false)
            }

            // 5. Authentic Result Summary Screen Overlay (with `img/grade/*.png` & practice offset stats)
            if showResultOverlay {
                PracticeResultOverlayView(
                    song: song,
                    difficultyText: difficultyBannerText(),
                    difficultyColor: difficultyTintColor(),
                    jacketURL: skinManager.resolveSongJacketURL(in: chartFileURL.deletingLastPathComponent()),
                    stats: stats,
                    speedRateText: preferences.speedConfig.formattedRate,
                    isAutoPlay: preferences.autoPlayEnabled,
                    skin: activeSkin,
                    gradeImageURL: skinManager.resolveGradeImageURL(forScore: stats.score),
                    onRetry: {
                        resetEndSequenceAndReplay()
                    },
                    onBack: {
                        dismiss()
                    }
                )
                .transition(.opacity)
            }

            // 6. Authentic Interlocking Dual-Door Shutter Transition (`shutter_l.png` + `shutter_r.png` + SFX)
            if shutterVisible {
                ShutterTransitionOverlayView(
                    isClosed: shutterClosed,
                    showSongLoadCard: shutterShowSongLoadCard,
                    song: song,
                    difficulty: song.difficulties.first(where: { $0.ratingClass == ratingClass }),
                    jacketURL: skinManager.resolveSongJacketURL(in: chartFileURL.deletingLastPathComponent()),
                    skin: activeSkin,
                    isCachingAudio: isCachingAudio,
                    cacheProgress: cacheProgress
                )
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

    // MARK: - Authentic Arcaea 3-Zone Gameplay HUD

    private var centerTrackComboOverlay: some View {
        VStack(spacing: 6) {
            if stats.combo >= 2 {
                Text("\(stats.combo)")
                    .font(AppTypography.comboFont(size: 74))
                    .foregroundStyle(
                        isLightSideUI
                            ? Color(red: 0.42, green: 0.30, blue: 0.48).opacity(0.72)
                            : Color.white.opacity(0.72)
                    )
                    .shadow(color: Color.white.opacity(isLightSideUI ? 0.55 : 0.25), radius: 5)
                    .scaleEffect(comboPopScale)
                    .onChange(of: stats.combo) { newCombo in
                        guard newCombo >= 2 else { return }
                        comboPopScale = 1.11
                        withAnimation(.spring(response: 0.14, dampingFraction: 0.62)) {
                            comboPopScale = 1.0
                        }
                    }

                // Authentic PM / FR dual indicator dots directly beneath combo count (`dot_pm.png` / `dot_fr.png`)
                HStack(spacing: 8) {
                    pmDotIndicator
                    frDotIndicator
                }
            }
        }
        .offset(y: 42)
    }

    @ViewBuilder
    private var pmDotIndicator: some View {
        #if canImport(UIKit)
        if let url = activeSkin?.pmDotURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .frame(width: 9, height: 9)
                .opacity(stats.isPureMemory ? 1.0 : 0.22)
        } else {
            Circle()
                .fill(stats.isPureMemory ? Color(red: 0.34, green: 0.86, blue: 0.96) : Color.gray.opacity(0.28))
                .frame(width: 7, height: 7)
        }
        #else
        Circle()
            .fill(stats.isPureMemory ? Color(red: 0.34, green: 0.86, blue: 0.96) : Color.gray.opacity(0.28))
            .frame(width: 7, height: 7)
        #endif
    }

    @ViewBuilder
    private var frDotIndicator: some View {
        #if canImport(UIKit)
        if let url = activeSkin?.frDotURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .frame(width: 9, height: 9)
                .opacity(stats.isFullRecall ? 1.0 : 0.22)
        } else {
            Circle()
                .fill(stats.isFullRecall ? Color(red: 0.78, green: 0.46, blue: 0.96) : Color.gray.opacity(0.28))
                .frame(width: 7, height: 7)
        }
        #else
        Circle()
            .fill(stats.isFullRecall ? Color(red: 0.78, green: 0.46, blue: 0.96) : Color.gray.opacity(0.28))
            .frame(width: 7, height: 7)
        #endif
    }

    private var topLeftPauseAndGauge: some View {
        HStack(alignment: .top, spacing: 8) {
            // Vertical Recollection Gauge (0...100)
            VStack(spacing: 2) {
                Text("\(Int(practiceRecollectionRate))")
                    .font(AppTypography.scoreFont(size: 11))
                    .foregroundStyle(.white)
                    .shadow(color: .black.opacity(0.8), radius: 2)

                // Authentic Textured Vertical Recollection Gauge (`hp_bar_overflow.png` + `hp_bar_course_grid.png` + `hp_bar_grade.png`)
                recollectionGaugeBar
                    .frame(width: 18, height: 224)
            }
            .padding(.leading, 8)
            .padding(.top, 6)
            .allowsHitTesting(false)

            // Angled PAUSE / Back / Panel Controls
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 0) {
                    Button {
                        togglePlayPause()
                    } label: {
                        VStack(spacing: 2) {
                            Text("PAUSE")
                                .font(.system(size: 8, weight: .bold, design: .monospaced))
                                .foregroundStyle(.white.opacity(0.75))
                            Image(systemName: isPlaying ? "pause.fill" : "play.fill")
                                .font(.system(size: 16, weight: .bold))
                                .foregroundStyle(.white)
                        }
                        .frame(width: 58, height: 46)
                        .background {
                            pauseButtonBackground
                                .clipShape(ChamferedCornerShape(cutBottomLeft: 0, cutBottomRight: 14))
                        }
                        .overlay(
                            ChamferedCornerShape(cutBottomLeft: 0, cutBottomRight: 14)
                                .stroke(Color.white.opacity(0.28), lineWidth: 1)
                        )
                    }
                    .opacity(preferences.entryButtonOpacity)

                    Button {
                        dismiss()
                    } label: {
                        Image(systemName: "xmark")
                            .font(.caption.bold())
                            .foregroundStyle(.white.opacity(0.85))
                            .frame(width: 30, height: 30)
                            .background(Color.black.opacity(0.45), in: Circle())
                    }
                    .padding(.leading, 6)
                    .opacity(preferences.entryButtonOpacity)
                }

                // Compact live practice telemetry badge (PURE / FAR / LOST / Mean Offset)
                HStack(spacing: 6) {
                    Text("P \(stats.pureCount)(+\(stats.shinyPureCount))")
                        .foregroundStyle(.cyan)
                    Text("F \(stats.farCount)")
                        .foregroundStyle(.orange)
                    Text("L \(stats.lostCount)")
                        .foregroundStyle(.pink)
                    if stats.tapSampleCount > 0 {
                        Text(String(format: "%+.1fms", stats.meanTapOffsetMs))
                            .foregroundStyle(.yellow)
                    }
                    if isSixKeyActive {
                        Text("6K")
                            .padding(.horizontal, 4)
                            .background(Color.purple.opacity(0.8), in: Capsule())
                            .foregroundStyle(.white)
                    }
                }
                .font(.system(size: 10, weight: .semibold, design: .monospaced))
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(Color.black.opacity(0.48), in: Capsule())
                .allowsHitTesting(false)
            }
        }
    }

    @ViewBuilder
    private var pauseButtonBackground: some View {
        #if canImport(UIKit)
        if let url = activeSkin?.pauseBackingURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .aspectRatio(contentMode: .fill)
                .overlay(Color(red: 0.14, green: 0.10, blue: 0.22).opacity(0.58))
        } else {
            Color(red: 0.16, green: 0.13, blue: 0.24).opacity(0.76)
        }
        #else
        Color(red: 0.16, green: 0.13, blue: 0.24).opacity(0.76)
        #endif
    }

    @ViewBuilder
    private var recollectionGaugeBar: some View {
        let ratio = min(1.0, max(0.0, practiceRecollectionRate / 100.0))
        let isClearZone = practiceRecollectionRate >= 70.0
        GeometryReader { geo in
            let fullH = geo.size.height
            let fillH = max(3.0, fullH * CGFloat(ratio))

            ZStack(alignment: .bottom) {
                // Dark translucent gauge housing
                RoundedRectangle(cornerRadius: 2)
                    .fill(Color(red: 0.08, green: 0.06, blue: 0.12).opacity(0.76))

                // Authentic `hp_bar_overflow.png` / `hp_bar_overflow_clear.png` masked from bottom up
                hpBarFillContent(isClearZone: isClearZone)
                    .frame(width: geo.size.width - 4, height: fullH - 4)
                    .mask(alignment: .bottom) {
                        Rectangle()
                            .frame(height: max(3.0, fillH - 4))
                    }
                    .padding(2)

                // Authentic diagonal diamond hatch lattice (`hp_bar_course_grid.png`)
                #if canImport(UIKit)
                if let gridURL = activeSkin?.hpBarGridURL, let gridImg = UIImage(contentsOfFile: gridURL.path) {
                    Image(uiImage: gridImg)
                        .resizable()
                        .frame(width: geo.size.width - 4, height: fullH - 4)
                        .opacity(0.32)
                        .padding(2)
                }
                if let gradeURL = activeSkin?.hpBarGradeOverlayURL, let gradeImg = UIImage(contentsOfFile: gradeURL.path) {
                    Image(uiImage: gradeImg)
                        .resizable()
                        .frame(width: geo.size.width - 2, height: fullH - 2)
                        .opacity(0.45)
                        .padding(1)
                }
                #endif

                // Crisp 70% Clear threshold marker line
                Rectangle()
                    .fill(Color.white.opacity(0.92))
                    .frame(width: geo.size.width, height: 1.5)
                    .offset(y: -(fullH * 0.70))
            }
            .overlay(
                RoundedRectangle(cornerRadius: 2)
                    .stroke(
                        isClearZone ? Color(red: 0.96, green: 0.36, blue: 0.56).opacity(0.85) : Color.white.opacity(0.55),
                        lineWidth: 1.2
                    )
            )
        }
    }

    @ViewBuilder
    private func hpBarFillContent(isClearZone: Bool) -> some View {
        #if canImport(UIKit)
        let targetURL = isClearZone ? (activeSkin?.hpBarClearFillURL ?? activeSkin?.hpBarFillURL) : activeSkin?.hpBarFillURL
        if let url = targetURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
        } else {
            LinearGradient(
                colors: [
                    Color(red: 0.94, green: 0.16, blue: 0.34),
                    Color(red: 0.58, green: 0.38, blue: 0.72),
                    Color(red: 0.24, green: 0.80, blue: 0.92)
                ],
                startPoint: .top,
                endPoint: .bottom
            )
        }
        #else
        LinearGradient(
            colors: [
                Color(red: 0.94, green: 0.16, blue: 0.34),
                Color(red: 0.58, green: 0.38, blue: 0.72),
                Color(red: 0.24, green: 0.80, blue: 0.92)
            ],
            startPoint: .top,
            endPoint: .bottom
        )
        #endif
    }

    private var topRightScoreAndSongHeader: some View {
        VStack(alignment: .trailing, spacing: 0) {
            // Upper Angled Score & Song Progress Plate
            VStack(alignment: .trailing, spacing: 2) {
                HStack(spacing: 6) {
                    Text("SCORE")
                        .font(.system(size: 9, weight: .semibold, design: .monospaced))
                        .foregroundStyle(.white.opacity(0.75))
                    Spacer()
                    if isPanelVisible {
                        Button {
                            withAnimation(.easeInOut(duration: 0.2)) {
                                isPanelVisible = false
                            }
                        } label: {
                            Text("收起面板")
                                .font(.system(size: 10, weight: .semibold))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Color.white.opacity(0.16), in: Capsule())
                                .foregroundStyle(.white)
                        }
                        .opacity(preferences.entryButtonOpacity)
                    }
                }

                Text(formatAuthenticScore(stats.score))
                    .font(AppTypography.scoreFont(size: 27))
                    .foregroundStyle(.white)
                    .tracking(1.0)

                // Thin glowing song progress bar right under score
                GeometryReader { barGeo in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.22))
                        Capsule()
                            .fill(Color.white)
                            .frame(width: max(2, barGeo.size.width * CGFloat(songProgress)))
                            .shadow(color: .white.opacity(0.8), radius: 3)
                    }
                }
                .frame(height: 3)
                .padding(.top, 2)
            }
            .padding(.leading, 22)
            .padding(.trailing, 12)
            .padding(.vertical, 7)
            .frame(width: 224)
            .background(
                LinearGradient(
                    colors: [
                        Color(red: 0.20, green: 0.16, blue: 0.30).opacity(0.84),
                        Color(red: 0.12, green: 0.10, blue: 0.20).opacity(0.78)
                    ],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                ),
                in: ChamferedCornerShape(cutBottomLeft: 20, cutBottomRight: 0)
            )
            .overlay(
                ChamferedCornerShape(cutBottomLeft: 20, cutBottomRight: 0)
                    .stroke(Color.white.opacity(0.28), lineWidth: 1)
            )

            // Lower Song Jacket + Difficulty + Title / Artist Strip
            HStack(spacing: 8) {
                jacketThumbnail
                VStack(alignment: .trailing, spacing: 2) {
                    Text(difficultyBannerText())
                        .font(.system(size: 11, weight: .bold))
                        .foregroundStyle(difficultyTintColor())
                    Text(song.displayTitle)
                        .font(AppTypography.titleFont(size: 13))
                        .foregroundStyle(.white)
                        .lineLimit(1)
                    Text(song.artist)
                        .font(.system(size: 10))
                        .foregroundStyle(.white.opacity(0.75))
                        .lineLimit(1)
                }
            }
            .padding(.leading, 12)
            .padding(.trailing, 10)
            .padding(.vertical, 5)
            .background(
                Color(red: 0.15, green: 0.11, blue: 0.23).opacity(0.68),
                in: ChamferedCornerShape(cutBottomLeft: 14, cutBottomRight: 0)
            )
            .allowsHitTesting(false)
        }
    }

    @ViewBuilder
    private var jacketThumbnail: some View {
        let dir = chartFileURL.deletingLastPathComponent()
        #if canImport(UIKit)
        if let jacketURL = skinManager.resolveSongJacketURL(in: dir),
           let uiImg = UIImage(contentsOfFile: jacketURL.path) {
            Image(uiImage: uiImg)
                .resizable()
                .aspectRatio(contentMode: .fill)
                .frame(width: 40, height: 40)
                .clipShape(RoundedRectangle(cornerRadius: 4))
                .overlay(RoundedRectangle(cornerRadius: 4).stroke(Color.white.opacity(0.45), lineWidth: 1))
        } else {
            RoundedRectangle(cornerRadius: 4)
                .fill(Color.purple.opacity(0.4))
                .frame(width: 40, height: 40)
        }
        #else
        RoundedRectangle(cornerRadius: 4)
            .fill(Color.purple.opacity(0.4))
            .frame(width: 40, height: 40)
        #endif
    }

    // MARK: - Practice Control Drawer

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
                    resetEndSequenceAndReplay()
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
                        hasTriggeredEndSequence = false
                        showClearBanner = false
                        showResultOverlay = false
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

                Toggle("早/晚提示", isOn: $preferences.showEarlyLateHints)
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
        let songDir = chartFileURL.deletingLastPathComponent()
        let skin = skinManager.resolveGameplaySkin(
            for: song,
            songDirectory: songDir,
            themeOverrides: themeOverrides
        )
        self.activeSkin = skin

        // Slam interlocking dual-door opening shutter closed with authentic `shutter_close.wav`
        self.shutterShowSongLoadCard = true
        self.shutterVisible = true
        ShutterAudioPlayer.shared.play(url: skin.shutterCloseAudioURL)
        withAnimation(.easeOut(duration: 0.28)) {
            self.shutterClosed = true
        }
        let shutterStartHost = CACurrentMediaTime()

        do {
            let doc = try AFFParser(options: AFFParserOptions(strictMode: false)).parse(fileURL: chartFileURL)
            let tl = TimelineBuilder.build(from: doc, bucketCount: 160)

            #if canImport(AVFoundation)
            let backend = AVAudioPlaybackBackend(preloadDefaultSFX: true)
            if let tapWav = skin.tapAudioURL {
                try? backend.preloadHitSound(.tap, fileURL: tapWav)
            }
            if let arcWav = skin.arcAudioURL {
                try? backend.preloadHitSound(.skyTap, fileURL: arcWav)
            }
            if let pureWav = skin.trackPureAudioURL {
                try? backend.preloadHitSound(.custom("__sys_track_pure"), fileURL: pureWav)
            }
            if let clearWav = skin.trackClearAudioURL {
                try? backend.preloadHitSound(.custom("__sys_track_clear"), fileURL: clearWav)
            }
            if let gradeWav = skin.gradeAppearAudioURL {
                try? backend.preloadHitSound(.custom("__sys_grade_appear"), fileURL: gradeWav)
            }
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

            // Hold song-load card briefly so jacket & credits remain legible before opening doors (`vulcanus.mp4` 00:00–00:04)
            let elapsed = CACurrentMediaTime() - shutterStartHost
            if elapsed < 1.35 {
                try? await Task.sleep(nanoseconds: UInt64((1.35 - elapsed) * 1_000_000_000))
            }
            ShutterAudioPlayer.shared.play(url: skin.shutterOpenAudioURL)
            withAnimation(.easeInOut(duration: 0.42)) {
                self.shutterClosed = false
            }
            try? await Task.sleep(nanoseconds: 450_000_000)
            self.shutterVisible = false
        } catch {
            self.shutterClosed = false
            self.shutterVisible = false
            self.errorMessage = error.localizedDescription
        }
    }

    private func checkEndOfChartSequence(chartTimeMs: Double) {
        guard !hasTriggeredEndSequence,
              !loopRange.isEnabled,
              let doc = document,
              doc.maxTimeMs > 0,
              chartTimeMs >= Double(doc.maxTimeMs) + 950.0 else {
            return
        }
        hasTriggeredEndSequence = true
        withAnimation(.easeOut(duration: 0.25)) {
            showClearBanner = true
        }
        if stats.isPureMemory || stats.isFullRecall {
            transport?.backend.playHitSound(.custom("__sys_track_pure"))
        } else {
            transport?.backend.playHitSound(.custom("__sys_track_clear"))
        }

        Task { @MainActor in
            // 1. Let `PURE MEMORY` / `FULL RECALL` / `TRACK COMPLETE` banner breathe (`vulcanus.mp4` 02:56–02:58)
            try? await Task.sleep(nanoseconds: 1_850_000_000)
            guard self.hasTriggeredEndSequence else { return }

            // 2. Slam clean dual-door shutter closed (`vulcanus.mp4` 02:59) + `shutter_close.wav`
            self.shutterShowSongLoadCard = false
            self.shutterVisible = true
            ShutterAudioPlayer.shared.play(url: self.activeSkin?.shutterCloseAudioURL)
            withAnimation(.easeOut(duration: 0.28)) {
                self.shutterClosed = true
            }

            // 3. Swap gameplay canvas -> Result screen cleanly behind closed doors
            try? await Task.sleep(nanoseconds: 380_000_000)
            guard self.hasTriggeredEndSequence else { return }
            self.showClearBanner = false
            self.showResultOverlay = true

            // 4. Open shutter + play `shutter_open.wav` & `grade_appear.wav` (`vulcanus.mp4` 03:00–03:01)
            try? await Task.sleep(nanoseconds: 140_000_000)
            guard self.hasTriggeredEndSequence else { return }
            ShutterAudioPlayer.shared.play(url: self.activeSkin?.shutterOpenAudioURL)
            withAnimation(.easeInOut(duration: 0.42)) {
                self.shutterClosed = false
            }
            self.transport?.backend.playHitSound(.custom("__sys_grade_appear"))

            try? await Task.sleep(nanoseconds: 450_000_000)
            self.shutterVisible = false
        }
    }

    private func resetEndSequenceAndReplay() {
        hasTriggeredEndSequence = false
        showClearBanner = false
        showResultOverlay = false
        shutterClosed = false
        shutterVisible = false
        transport?.replay(atHostTime: CACurrentMediaTime())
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

    /// Authentic 8-digit score format without separators (`03087583`).
    private func formatAuthenticScore(_ s: Int) -> String {
        String(format: "%08d", max(0, s))
    }

    private func difficultyBannerText() -> String {
        let name: String
        switch ratingClass {
        case 0: name = "Past"
        case 1: name = "Present"
        case 2: name = "Future"
        case 3: name = "Beyond"
        case 4: name = "Eternal"
        default: name = "Chart"
        }
        if let diff = song.difficulties.first(where: { $0.ratingClass == ratingClass }), diff.rating > 0 {
            return "\(name) \(diff.rating)\(diff.ratingPlus ? "+" : "")"
        }
        return name
    }

    private func difficultyTintColor() -> Color {
        switch ratingClass {
        case 0: return Color(red: 0.35, green: 0.82, blue: 0.98)
        case 1: return Color(red: 0.48, green: 0.88, blue: 0.50)
        case 2: return Color(red: 0.80, green: 0.56, blue: 0.98)
        case 3: return Color(red: 0.96, green: 0.34, blue: 0.44)
        case 4: return Color(red: 0.72, green: 0.66, blue: 1.0)
        default: return .white
        }
    }
}
