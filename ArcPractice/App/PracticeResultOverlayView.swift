import SwiftUI
import ChartCore
import LibraryManager
#if canImport(UIKit)
import UIKit
#endif

/// End-of-chart Clear Banner (`PURE MEMORY` / `FULL RECALL` / `TRACK COMPLETE`)
/// directly modeled after Arcaea's frosted glass diamond & diagonal stripe banner.
public struct TrackClearBannerView: View {
    public let stats: JudgmentStats
    public let skin: ResolvedGameplaySkin?

    @State private var appeared = false

    public init(stats: JudgmentStats, skin: ResolvedGameplaySkin?) {
        self.stats = stats
        self.skin = skin
    }

    private var bannerTitle: String {
        if stats.isPureMemory { return "PURE MEMORY" }
        if stats.isFullRecall { return "FULL RECALL" }
        return "TRACK COMPLETE"
    }

    private var bannerArtworkURL: URL? {
        guard let skin else { return nil }
        if stats.isPureMemory { return skin.clearPureBannerURL }
        if stats.isFullRecall { return skin.clearFullBannerURL }
        return skin.clearNormalBannerURL
    }

    private var accentColor: Color {
        if stats.isPureMemory { return Color(red: 0.30, green: 0.85, blue: 0.96) }
        if stats.isFullRecall { return Color(red: 0.78, green: 0.44, blue: 0.96) }
        return Color(red: 0.56, green: 0.52, blue: 0.82)
    }

    public var body: some View {
        ZStack {
            // Central rotated frosted diamond
            RoundedRectangle(cornerRadius: 6)
                .fill(
                    LinearGradient(
                        colors: [
                            Color.white.opacity(0.68),
                            accentColor.opacity(0.32),
                            Color(red: 0.24, green: 0.20, blue: 0.36).opacity(0.62)
                        ],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    )
                )
                .frame(width: 196, height: 196)
                .rotationEffect(.degrees(45))
                .overlay(
                    RoundedRectangle(cornerRadius: 6)
                        .stroke(Color.white.opacity(0.75), lineWidth: 1.5)
                        .rotationEffect(.degrees(45))
                )
                .shadow(color: accentColor.opacity(0.55), radius: 22)
                .scaleEffect(appeared ? 1.0 : 0.72)

            // Full-width translucent band with diagonal hazard stripe rails
            VStack(spacing: 0) {
                hazardStripeBar
                ZStack {
                    LinearGradient(
                        colors: [
                            Color.white.opacity(0.08),
                            Color.white.opacity(0.80),
                            Color.white.opacity(0.86),
                            Color.white.opacity(0.08)
                        ],
                        startPoint: .leading,
                        endPoint: .trailing
                    )
                    .frame(height: 92)

                    bannerTitleContent
                }
                hazardStripeBar
            }
            .scaleEffect(x: 1.0, y: appeared ? 1.0 : 0.15)
        }
        .opacity(appeared ? 1.0 : 0.0)
        .onAppear {
            withAnimation(.spring(response: 0.36, dampingFraction: 0.78)) {
                appeared = true
            }
        }
    }

    @ViewBuilder
    private var bannerTitleContent: some View {
        #if canImport(UIKit)
        if let url = bannerArtworkURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .aspectRatio(contentMode: .fit)
                .frame(height: 54)
                .shadow(color: Color.white.opacity(0.7), radius: 8)
        } else {
            fallbackBannerText
        }
        #else
        fallbackBannerText
        #endif
    }

    private var fallbackBannerText: some View {
        Text(bannerTitle)
            .font(AppTypography.comboFont(size: 40))
            .tracking(8)
            .foregroundStyle(Color(red: 0.22, green: 0.20, blue: 0.34))
            .shadow(color: .white.opacity(0.9), radius: 6)
    }

    private var hazardStripeBar: some View {
        Canvas { context, size in
            let stripeW: CGFloat = 14
            var x: CGFloat = -size.height
            while x < size.width + size.height {
                var path = Path()
                path.move(to: CGPoint(x: x, y: size.height))
                path.addLine(to: CGPoint(x: x + size.height, y: 0))
                path.addLine(to: CGPoint(x: x + size.height + stripeW * 0.55, y: 0))
                path.addLine(to: CGPoint(x: x + stripeW * 0.55, y: size.height))
                path.closeSubpath()
                context.fill(path, with: .color(Color(red: 0.28, green: 0.20, blue: 0.42).opacity(0.80)))
                x += stripeW
            }
        }
        .frame(height: 9)
        .background(Color.white.opacity(0.65))
    }
}

/// Authentic Arcaea-styled Result Summary overlay with official `img/grade/*.png` emblem,
/// apostrophe-formatted score (`10'001'542`), song jacket, and practice offset analytics.
public struct PracticeResultOverlayView: View {
    public let song: SongEntry
    public let difficultyText: String
    public let difficultyColor: Color
    public let jacketURL: URL?
    public let stats: JudgmentStats
    public let speedRateText: String
    public let isAutoPlay: Bool
    public let skin: ResolvedGameplaySkin?
    public let gradeImageURL: URL?
    public let onRetry: () -> Void
    public let onBack: () -> Void

    @State private var gradeSlammed = false

    public init(
        song: SongEntry,
        difficultyText: String,
        difficultyColor: Color,
        jacketURL: URL?,
        stats: JudgmentStats,
        speedRateText: String,
        isAutoPlay: Bool,
        skin: ResolvedGameplaySkin?,
        gradeImageURL: URL?,
        onRetry: @escaping () -> Void,
        onBack: @escaping () -> Void
    ) {
        self.song = song
        self.difficultyText = difficultyText
        self.difficultyColor = difficultyColor
        self.jacketURL = jacketURL
        self.stats = stats
        self.speedRateText = speedRateText
        self.isAutoPlay = isAutoPlay
        self.skin = skin
        self.gradeImageURL = gradeImageURL
        self.onRetry = onRetry
        self.onBack = onBack
    }

    private var gradeText: String {
        let s = stats.score
        if s >= 9_900_000 { return "EX+" }
        if s >= 9_800_000 { return "EX" }
        if s >= 9_500_000 { return "AA" }
        if s >= 9_200_000 { return "A" }
        if s >= 8_900_000 { return "B" }
        if s >= 8_600_000 { return "C" }
        return "D"
    }

    private var clearBannerURL: URL? {
        guard let skin else { return nil }
        if stats.isPureMemory { return skin.clearPureBannerURL }
        if stats.isFullRecall { return skin.clearFullBannerURL }
        return skin.clearNormalBannerURL
    }

    private var clearStatusText: String {
        if stats.isPureMemory { return "PURE MEMORY" }
        if stats.isFullRecall { return "FULL RECALL" }
        return "TRACK COMPLETE"
    }

    public var body: some View {
        ZStack {
            // Frosted light-violet translucent backdrop over gameplay canvas
            LinearGradient(
                colors: [
                    Color(red: 0.14, green: 0.11, blue: 0.22).opacity(0.86),
                    Color(red: 0.24, green: 0.20, blue: 0.34).opacity(0.82),
                    Color(red: 0.12, green: 0.10, blue: 0.18).opacity(0.90)
                ],
                startPoint: .topLeading,
                endPoint: .bottomTrailing
            )
            .ignoresSafeArea()

            VStack(spacing: 14) {
                // Header: Song Title & Artist
                VStack(spacing: 3) {
                    Text(song.displayTitle)
                        .font(AppTypography.titleFont(size: 26))
                        .foregroundStyle(.white)
                    HStack(spacing: 8) {
                        Text(song.artist)
                            .font(.subheadline)
                            .foregroundStyle(.white.opacity(0.80))
                        Text("· \(speedRateText)\(isAutoPlay ? " · AUTO" : "")")
                            .font(.caption.monospacedDigit().bold())
                            .padding(.horizontal, 8)
                            .padding(.vertical, 2)
                            .background(Color.white.opacity(0.16), in: Capsule())
                            .foregroundStyle(.cyan)
                    }
                }
                .padding(.top, 10)

                // Center Result Card: Left Jacket + Right Score / Grade / Telemetry
                HStack(spacing: 22) {
                    // Left: Jacket + Difficulty + Max Recall
                    VStack(spacing: 8) {
                        HStack(spacing: 8) {
                            Text(difficultyText)
                                .font(.caption.bold())
                                .padding(.horizontal, 10)
                                .padding(.vertical, 4)
                                .background(difficultyColor.opacity(0.28), in: Capsule())
                                .overlay(Capsule().stroke(difficultyColor, lineWidth: 1))
                                .foregroundStyle(.white)
                            Text("MAX RECALL \(stats.maxCombo)")
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(.white.opacity(0.82))
                        }

                        resultJacketView
                    }

                    // Right: Clear Banner, Apostrophe Score, Grade Diamond & Breakdown
                    VStack(spacing: 10) {
                        clearStatusHeader

                        // Apostrophe-formatted Score (`10'001'542`)
                        Text(formatResultScore(stats.score))
                            .font(AppTypography.scoreFont(size: 36))
                            .foregroundStyle(.white)
                            .tracking(2)
                            .padding(.horizontal, 24)
                            .padding(.vertical, 6)
                            .background(
                                Color(red: 0.28, green: 0.22, blue: 0.42).opacity(0.76),
                                in: RoundedRectangle(cornerRadius: 6)
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: 6)
                                    .stroke(Color.white.opacity(0.32), lineWidth: 1)
                            )

                        HStack(spacing: 20) {
                            // Grade Emblem inside Diamond
                            gradeDiamondView

                            // Detailed Practice Breakdown (PURE/Shiny, FAR Early/Late, LOST, Mean Offset)
                            VStack(alignment: .leading, spacing: 5) {
                                telemetryRow(label: "PURE", value: "\(stats.pureCount) (+\(stats.shinyPureCount))", color: Color(red: 0.42, green: 0.88, blue: 0.98))
                                telemetryRow(label: "FAR", value: "\(stats.farCount) (E:\(stats.farEarlyCount) L:\(stats.farLateCount))", color: .orange)
                                telemetryRow(label: "LOST", value: "\(stats.lostCount)", color: .pink)
                                if stats.tapSampleCount > 0 {
                                    telemetryRow(label: "AVG OFFSET", value: String(format: "%+.2f ms", stats.meanTapOffsetMs), color: .yellow)
                                }
                            }
                            .padding(10)
                            .background(Color.black.opacity(0.35), in: RoundedRectangle(cornerRadius: 10))
                        }
                    }
                }
                .padding(.horizontal, 24)

                Spacer()

                // Bottom Action Strip: Back & Retry
                HStack {
                    Button(action: onBack) {
                        Label("返回选曲", systemImage: "chevron.left")
                            .font(.headline)
                            .padding(.horizontal, 28)
                            .padding(.vertical, 11)
                            .background(Color.white.opacity(0.16), in: Capsule())
                            .overlay(Capsule().stroke(Color.white.opacity(0.45), lineWidth: 1))
                            .foregroundStyle(.white)
                    }

                    Spacer()

                    Button(action: onRetry) {
                        Label("再练一次", systemImage: "arrow.counterclockwise")
                            .font(.headline)
                            .padding(.horizontal, 28)
                            .padding(.vertical, 11)
                            .background(
                                LinearGradient(
                                    colors: [Color(red: 0.42, green: 0.32, blue: 0.80), Color(red: 0.28, green: 0.66, blue: 0.88)],
                                    startPoint: .leading,
                                    endPoint: .trailing
                                ),
                                in: Capsule()
                            )
                            .overlay(Capsule().stroke(Color.white.opacity(0.55), lineWidth: 1))
                            .foregroundStyle(.white)
                    }
                }
                .padding(.horizontal, 30)
                .padding(.bottom, 16)
            }
        }
        .onAppear {
            withAnimation(.spring(response: 0.40, dampingFraction: 0.72)) {
                gradeSlammed = true
            }
        }
    }

    @ViewBuilder
    private var resultJacketView: some View {
        #if canImport(UIKit)
        if let url = jacketURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .aspectRatio(contentMode: .fill)
                .frame(width: 172, height: 172)
                .clipShape(RoundedRectangle(cornerRadius: 6))
                .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.white.opacity(0.65), lineWidth: 1.5))
                .shadow(color: .black.opacity(0.55), radius: 12, y: 6)
        } else {
            placeholderJacket
        }
        #else
        placeholderJacket
        #endif
    }

    private var placeholderJacket: some View {
        RoundedRectangle(cornerRadius: 6)
            .fill(Color.purple.opacity(0.35))
            .frame(width: 172, height: 172)
            .overlay(Image(systemName: "music.note").font(.largeTitle).foregroundStyle(.white.opacity(0.75)))
    }

    @ViewBuilder
    private var clearStatusHeader: some View {
        #if canImport(UIKit)
        if let url = clearBannerURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .aspectRatio(contentMode: .fit)
                .frame(height: 36)
        } else {
            Text(clearStatusText)
                .font(AppTypography.comboFont(size: 24))
                .tracking(4)
                .foregroundStyle(.cyan)
        }
        #else
        Text(clearStatusText)
            .font(AppTypography.comboFont(size: 24))
            .tracking(4)
            .foregroundStyle(.cyan)
        #endif
    }

    private var gradeDiamondView: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 6)
                .fill(Color.white.opacity(0.14))
                .frame(width: 78, height: 78)
                .rotationEffect(.degrees(45))
                .overlay(
                    RoundedRectangle(cornerRadius: 6)
                        .stroke(Color.white.opacity(0.52), lineWidth: 1.5)
                        .rotationEffect(.degrees(45))
                )

            #if canImport(UIKit)
            if let gURL = gradeImageURL, let uiImg = UIImage(contentsOfFile: gURL.path) {
                Image(uiImage: uiImg)
                    .resizable()
                    .aspectRatio(contentMode: .fit)
                    .frame(width: 86, height: 48)
                    .shadow(color: .cyan.opacity(0.6), radius: 8)
            } else {
                Text(gradeText)
                    .font(AppTypography.scoreFont(size: 32))
                    .foregroundStyle(.white)
            }
            #else
            Text(gradeText)
                .font(AppTypography.scoreFont(size: 32))
                .foregroundStyle(.white)
            #endif
        }
        .frame(width: 112, height: 112)
        .scaleEffect(gradeSlammed ? 1.0 : 1.45)
        .opacity(gradeSlammed ? 1.0 : 0.0)
    }

    private func telemetryRow(label: String, value: String, color: Color) -> some View {
        HStack {
            Text(label)
                .font(.system(size: 11, weight: .bold, design: .monospaced))
                .foregroundStyle(color)
                .frame(width: 76, alignment: .leading)
            Text(value)
                .font(.system(size: 12, weight: .semibold, design: .monospaced))
                .foregroundStyle(.white)
        }
    }

    /// Formats score with authentic Arcaea apostrophe thousands separators (`10'001'542`).
    private func formatResultScore(_ s: Int) -> String {
        let raw = String(format: "%08d", max(0, s))
        let chars = Array(raw)
        let n = chars.count
        var out = ""
        for (i, ch) in chars.enumerated() {
            let fromRight = n - i
            if i > 0 && fromRight % 3 == 0 {
                out.append("'")
            }
            out.append(ch)
        }
        return out
    }
}
