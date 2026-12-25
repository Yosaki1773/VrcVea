import SwiftUI
import LibraryManager
#if canImport(AVFoundation)
import AVFoundation
#endif
#if canImport(UIKit)
import UIKit
#endif

/// Lightweight overlapping UI/transition audio player for instant `song_confirm.wav`,
/// `shutter_close.wav`, and `shutter_open.wav` playback even before the chart engine finishes loading.
@MainActor
public final class ShutterAudioPlayer {
    public static let shared = ShutterAudioPlayer()
    #if canImport(AVFoundation)
    private var activePlayers: [AVAudioPlayer] = []
    #endif

    private init() {}

    public func play(url: URL?, volume: Float = 0.92) {
        #if canImport(AVFoundation)
        guard let url else { return }
        activePlayers.removeAll { !$0.isPlaying }
        if let player = try? AVAudioPlayer(contentsOf: url) {
            player.volume = volume
            player.prepareToPlay()
            player.play()
            activePlayers.append(player)
        }
        #endif
    }
}

public enum ShutterOverlayMode: Equatable {
    case hidden
    /// Opening song-load shutter showing jacket, Music/Illustration/Note Design credits, song title & optional cache progress.
    case songLoadClosed
    /// Clean dual-door shutter without song card (used for PURE MEMORY -> Result screen transition).
    case plainClosed
}

/// Authentic Arcaea interlocking dual-door Shutter transition (`img/shutter_l.png` + `img/shutter_r.png`)
/// reproducing both the `00:00–00:04` song-load splash and `02:59` result screen wipe from `vulcanus.mp4`.
public struct ShutterTransitionOverlayView: View {
    public let isClosed: Bool
    public let showSongLoadCard: Bool
    public let song: SongEntry
    public let difficulty: DifficultyEntry?
    public let jacketURL: URL?
    public let skin: ResolvedGameplaySkin?
    public let isCachingAudio: Bool
    public let cacheProgress: Double

    public init(
        isClosed: Bool,
        showSongLoadCard: Bool,
        song: SongEntry,
        difficulty: DifficultyEntry?,
        jacketURL: URL?,
        skin: ResolvedGameplaySkin?,
        isCachingAudio: Bool,
        cacheProgress: Double
    ) {
        self.isClosed = isClosed
        self.showSongLoadCard = showSongLoadCard
        self.song = song
        self.difficulty = difficulty
        self.jacketURL = jacketURL
        self.skin = skin
        self.isCachingAudio = isCachingAudio
        self.cacheProgress = cacheProgress
    }

    public var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            // Original shutter assets are 1216×965 (left) and 425×965 (right) which interlock cleanly across full width
            let leftDoorW = max(w * 0.96, h * (1216.0 / 965.0))
            let rightDoorW = max(w * 0.36, h * (425.0 / 965.0))

            ZStack {
                // Left Frosted Silver-White Chevron Door (`img/shutter_l.png`)
                leftShutterDoor(width: leftDoorW, height: h)
                    .frame(width: leftDoorW, height: h)
                    .position(
                        x: isClosed ? (leftDoorW * 0.5 - max(0, leftDoorW - w * 0.94)) : (-leftDoorW * 0.62),
                        y: h * 0.5
                    )

                // Right Deep-Purple V-Notch Gate (`img/shutter_r.png`)
                rightShutterDoor(width: rightDoorW, height: h)
                    .frame(width: rightDoorW, height: h)
                    .position(
                        x: isClosed ? (w - rightDoorW * 0.5) : (w + rightDoorW * 0.65),
                        y: h * 0.5
                    )

                // Opening Song-Load Center Band (`songload_shadow.png` + Jacket + Credits + Title)
                if showSongLoadCard {
                    songLoadContent(screenWidth: w, screenHeight: h)
                        .opacity(isClosed ? 1.0 : 0.0)
                        .scaleEffect(isClosed ? 1.0 : 0.96)
                }
            }
            .ignoresSafeArea()
        }
        .ignoresSafeArea()
        .allowsHitTesting(isClosed)
    }

    @ViewBuilder
    private func leftShutterDoor(width: CGFloat, height: CGFloat) -> some View {
        #if canImport(UIKit)
        if let url = skin?.shutterLeftURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .frame(width: width, height: height)
        } else {
            fallbackLeftDoor
        }
        #else
        fallbackLeftDoor
        #endif
    }

    @ViewBuilder
    private func rightShutterDoor(width: CGFloat, height: CGFloat) -> some View {
        #if canImport(UIKit)
        if let url = skin?.shutterRightURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .frame(width: width, height: height)
        } else {
            fallbackRightDoor
        }
        #else
        fallbackRightDoor
        #endif
    }

    private var fallbackLeftDoor: some View {
        ShutterLeftChevronShape()
            .fill(
                LinearGradient(
                    colors: [
                        Color(red: 0.92, green: 0.92, blue: 0.95),
                        Color(red: 0.84, green: 0.84, blue: 0.88)
                    ],
                    startPoint: .topLeading,
                    endPoint: .bottomTrailing
                )
            )
            .shadow(color: .black.opacity(0.28), radius: 10, x: 4)
    }

    private var fallbackRightDoor: some View {
        ShutterRightNotchShape()
            .fill(
                LinearGradient(
                    colors: [
                        Color(red: 0.25, green: 0.20, blue: 0.34),
                        Color(red: 0.17, green: 0.14, blue: 0.25)
                    ],
                    startPoint: .top,
                    endPoint: .bottom
                )
            )
            .overlay(
                ShutterRightNotchShape()
                    .stroke(Color(red: 0.44, green: 0.36, blue: 0.56), lineWidth: 3)
            )
    }

    private func songLoadContent(screenWidth: CGFloat, screenHeight: CGFloat) -> some View {
        let jacketSide = min(210.0, screenHeight * 0.46)
        let bandHeight = min(330.0, screenHeight * 0.68)

        return ZStack {
            // Subtle translucent chevron band behind jacket & credits (`img/songload_shadow.png`)
            songLoadBandBackground(width: screenWidth * 0.92, height: bandHeight)

            VStack(spacing: 14) {
                HStack(alignment: .center, spacing: 20) {
                    // Left Credits Block (right-aligned next to jacket, matching vulcanus.mp4 00:00)
                    VStack(alignment: .trailing, spacing: 14) {
                        creditBlock(label: "Music", value: song.artist)
                        if let ill = difficulty?.jacketDesigner, !ill.isEmpty {
                            creditBlock(label: "Illustration", value: ill)
                        }
                        if let chartDes = difficulty?.chartDesigner, !chartDes.isEmpty {
                            creditBlock(label: "Note Design", value: chartDes)
                        }
                    }
                    .frame(width: min(220.0, screenWidth * 0.28), alignment: .trailing)

                    // Center Square Song Jacket with soft drop shadow
                    ZStack {
                        #if canImport(UIKit)
                        if let shURL = skin?.jacketShadowURL, let shImg = UIImage(contentsOfFile: shURL.path) {
                            Image(uiImage: shImg)
                                .resizable()
                                .frame(width: jacketSide + 18, height: jacketSide + 18)
                                .opacity(0.65)
                        }
                        if let jURL = jacketURL, let uiImg = UIImage(contentsOfFile: jURL.path) {
                            Image(uiImage: uiImg)
                                .resizable()
                                .aspectRatio(contentMode: .fill)
                                .frame(width: jacketSide, height: jacketSide)
                                .clipShape(RoundedRectangle(cornerRadius: 2))
                                .shadow(color: .black.opacity(0.35), radius: 10, y: 4)
                        } else {
                            RoundedRectangle(cornerRadius: 4)
                                .fill(Color(red: 0.32, green: 0.28, blue: 0.44))
                                .frame(width: jacketSide, height: jacketSide)
                                .overlay(Image(systemName: "music.note").font(.largeTitle).foregroundStyle(.white.opacity(0.8)))
                        }
                        #else
                        RoundedRectangle(cornerRadius: 4)
                            .fill(Color(red: 0.32, green: 0.28, blue: 0.44))
                            .frame(width: jacketSide, height: jacketSide)
                        #endif
                    }

                    // Balancing right spacer so jacket remains centered cleanly inside the left shutter
                    Color.clear
                        .frame(width: min(220.0, screenWidth * 0.28), height: 1)
                }

                // Centered Large Song Title directly below the jacket
                Text(song.displayTitle)
                    .font(AppTypography.titleFont(size: 32))
                    .foregroundStyle(.white)
                    .shadow(color: Color(red: 0.14, green: 0.12, blue: 0.20).opacity(0.75), radius: 6, y: 2)
                    .lineLimit(1)

                // Slim integrated cache progress bar when generating Signalsmith speed-shifted audio
                if isCachingAudio {
                    VStack(spacing: 4) {
                        ProgressView(value: cacheProgress)
                            .tint(Color(red: 0.34, green: 0.80, blue: 0.96))
                            .frame(width: 240)
                        Text("正在生成 Signalsmith 双精度变速音频 \(Int(cacheProgress * 100))%")
                            .font(.system(size: 11, weight: .medium, design: .monospaced))
                            .foregroundStyle(.white.opacity(0.90))
                            .shadow(color: .black.opacity(0.6), radius: 3)
                    }
                    .padding(.top, 2)
                }
            }
            .offset(x: -screenWidth * 0.04)
        }
    }

    @ViewBuilder
    private func songLoadBandBackground(width: CGFloat, height: CGFloat) -> some View {
        #if canImport(UIKit)
        if let url = skin?.songLoadShadowURL, let uiImg = UIImage(contentsOfFile: url.path) {
            Image(uiImage: uiImg)
                .resizable()
                .frame(width: width, height: height)
                .opacity(0.86)
                .offset(x: -width * 0.04)
        } else {
            Rectangle()
                .fill(Color(red: 0.48, green: 0.46, blue: 0.54).opacity(0.45))
                .frame(width: width, height: height)
        }
        #else
        Rectangle()
            .fill(Color(red: 0.48, green: 0.46, blue: 0.54).opacity(0.45))
            .frame(width: width, height: height)
        #endif
    }

    private func creditBlock(label: String, value: String) -> some View {
        VStack(alignment: .trailing, spacing: 2) {
            Text(label)
                .font(.system(size: 10, weight: .medium))
                .foregroundStyle(.white.opacity(0.76))
                .shadow(color: .black.opacity(0.45), radius: 2)
            Text(value)
                .font(AppTypography.titleFont(size: 14))
                .foregroundStyle(.white)
                .shadow(color: .black.opacity(0.55), radius: 3)
                .lineLimit(1)
        }
    }
}

private struct ShutterLeftChevronShape: Shape {
    func path(in rect: CGRect) -> Path {
        var p = Path()
        let tipCut = rect.width * 0.22
        p.move(to: CGPoint(x: rect.minX, y: rect.minY))
        p.addLine(to: CGPoint(x: rect.maxX - tipCut, y: rect.minY))
        p.addLine(to: CGPoint(x: rect.maxX, y: rect.midY))
        p.addLine(to: CGPoint(x: rect.maxX - tipCut, y: rect.maxY))
        p.addLine(to: CGPoint(x: rect.minX, y: rect.maxY))
        p.closeSubpath()
        return p
    }
}

private struct ShutterRightNotchShape: Shape {
    func path(in rect: CGRect) -> Path {
        var p = Path()
        let notchDepth = rect.width * 0.62
        p.move(to: CGPoint(x: rect.minX, y: rect.minY))
        p.addLine(to: CGPoint(x: rect.maxX, y: rect.minY))
        p.addLine(to: CGPoint(x: rect.maxX, y: rect.maxY))
        p.addLine(to: CGPoint(x: rect.minX, y: rect.maxY))
        p.addLine(to: CGPoint(x: rect.minX + notchDepth, y: rect.midY))
        p.closeSubpath()
        return p
    }
}
