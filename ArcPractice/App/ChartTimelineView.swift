import SwiftUI
import ChartCore
import AudioSyncEngine

/// Native SwiftUI Canvas chart & waveform timeline:
/// - Displays 1,536-bin symmetric music waveform (cyan played / muted slate unplayed, aligned by `AudioOffset`)
///   layered with 6K expanded spans and BPM/zero-stop markers.
/// - Upper 28% band hosts draggable `A` (gold) and `B` (violet) loop boundary handles (enforcing `>= 1000ms` span).
/// - Lower 72% band scrubs the playhead smoothly while suspending judgment and restoring `camera/scenecontrol` state.
public struct ChartTimelineView: View {
    public let timeline: ChartTimelineModel
    public let waveformPeaks: [Float]
    public let currentTimeMs: Double
    public let loopRange: LoopRange
    public let onScrubChanged: (Double) -> Void
    public let onScrubEnded: (Double) -> Void
    public let onLoopMarkerChanged: (_ isStart: Bool, _ timeMs: Double) -> Void

    private enum DragMode {
        case none
        case playhead
        case markerA
        case markerB
    }

    @State private var dragMode: DragMode = .none

    public init(
        timeline: ChartTimelineModel,
        waveformPeaks: [Float] = [],
        currentTimeMs: Double,
        loopRange: LoopRange,
        onScrubChanged: @escaping (Double) -> Void,
        onScrubEnded: @escaping (Double) -> Void,
        onLoopMarkerChanged: @escaping (_ isStart: Bool, _ timeMs: Double) -> Void
    ) {
        self.timeline = timeline
        self.waveformPeaks = waveformPeaks
        self.currentTimeMs = currentTimeMs
        self.loopRange = loopRange
        self.onScrubChanged = onScrubChanged
        self.onScrubEnded = onScrubEnded
        self.onLoopMarkerChanged = onLoopMarkerChanged
    }

    public var body: some View {
        GeometryReader { geo in
            let padX: CGFloat = 16.0
            let trackW = max(1.0, geo.size.width - padX * 2.0)
            let height = max(1.0, geo.size.height)
            let duration = Double(max(1000, timeline.durationMs))

            Canvas { context, size in
                let bgRect = CGRect(origin: .zero, size: size)
                context.fill(
                    Path(roundedRect: bgRect, cornerRadius: 10),
                    with: .color(Color(red: 0.08, green: 0.06, blue: 0.12).opacity(0.75))
                )

                // 1. 6K expanded regions highlight
                for span in timeline.sixKeyIntervals {
                    let x0 = xPosition(for: Double(span.startTimeMs), padX: padX, trackW: trackW, duration: duration)
                    let x1 = xPosition(for: Double(span.endTimeMs), padX: padX, trackW: trackW, duration: duration)
                    let rect = CGRect(x: x0, y: 6, width: max(2, x1 - x0), height: size.height - 20)
                    context.fill(Path(rect), with: .color(Color.purple.opacity(0.24)))
                }

                // 2. A-B Loop region fill
                let xA = xPosition(for: loopRange.startMs, padX: padX, trackW: trackW, duration: duration)
                let xB = xPosition(for: loopRange.endMs, padX: padX, trackW: trackW, duration: duration)
                if xB > xA {
                    let abRect = CGRect(x: xA, y: 8, width: xB - xA, height: size.height - 22)
                    context.fill(
                        Path(abRect),
                        with: .color(Color.cyan.opacity(loopRange.isEnabled ? 0.25 : 0.10))
                    )
                }

                let cursorX = xPosition(for: currentTimeMs, padX: padX, trackW: trackW, duration: duration)
                let waveCenterY = (size.height - 14) * 0.52

                // 3. 1,536-bin Symmetric Audio Waveform (falls back to note density histogram while loading)
                if !waveformPeaks.isEmpty {
                    let step = max(1, waveformPeaks.count / Int(max(120, trackW)))
                    var i = 0
                    while i < waveformPeaks.count {
                        let frac = CGFloat(i) / CGFloat(max(1, waveformPeaks.count - 1))
                        let xx = padX + frac * trackW
                        let amp = CGFloat(waveformPeaks[i]) * (size.height - 28) * 0.44
                        var bar = Path()
                        bar.move(to: CGPoint(x: xx, y: waveCenterY - max(1.0, amp)))
                        bar.addLine(to: CGPoint(x: xx, y: waveCenterY + max(1.0, amp)))
                        let col = xx <= cursorX
                            ? Color(red: 0.45, green: 0.84, blue: 0.93)
                            : Color(red: 0.46, green: 0.42, blue: 0.51).opacity(0.75)
                        context.stroke(bar, with: .color(col), lineWidth: 1.3)
                        i += step
                    }
                } else {
                    let bucketCount = max(1, timeline.buckets.count)
                    let barWidth = trackW / CGFloat(bucketCount)
                    let maxW = Double(max(1, timeline.maxBucketWeight))
                    for bucket in timeline.buckets {
                        let ratio = Double(bucket.totalWeight) / maxW
                        let barH = CGFloat(ratio) * (size.height - 24) * 0.72
                        let x = padX + CGFloat(bucket.index) * barWidth
                        let rect = CGRect(x: x, y: size.height - 14 - barH, width: max(1, barWidth - 0.5), height: barH)
                        let color: Color = bucket.hasSixKeyNotes ? .pink.opacity(0.82) : .white.opacity(0.55)
                        context.fill(Path(rect), with: .color(color))
                    }
                }

                // 4. Special BPM markers (Negative / Zero Stop / Extreme Jump)
                for marker in timeline.bpmMarkers where marker.isNegative || marker.isZeroStop || marker.isExtremeJump {
                    let mx = xPosition(for: Double(marker.timeMs), padX: padX, trackW: trackW, duration: duration)
                    let tickColor: Color = marker.isNegative ? .orange : (marker.isZeroStop ? .yellow : .red)
                    var tick = Path()
                    tick.move(to: CGPoint(x: mx, y: 2))
                    tick.addLine(to: CGPoint(x: mx, y: 10))
                    context.stroke(tick, with: .color(tickColor), lineWidth: 1.5)
                }

                // 5. Draggable A (gold) & B (violet) segment handles in upper 28% band
                let goldColor = Color(red: 0.96, green: 0.83, blue: 0.49)
                let violetColor = Color(red: 0.85, green: 0.55, blue: 0.98)

                var lineA = Path()
                lineA.move(to: CGPoint(x: xA, y: 4))
                lineA.addLine(to: CGPoint(x: xA, y: size.height - 14))
                context.stroke(lineA, with: .color(goldColor), lineWidth: 2.0)
                context.draw(Text("A").font(.caption2.bold()).foregroundColor(goldColor), at: CGPoint(x: xA + 7, y: 11))

                var lineB = Path()
                lineB.move(to: CGPoint(x: xB, y: 4))
                lineB.addLine(to: CGPoint(x: xB, y: size.height - 14))
                context.stroke(lineB, with: .color(violetColor), lineWidth: 2.0)
                context.draw(Text("B").font(.caption2.bold()).foregroundColor(violetColor), at: CGPoint(x: xB - 7, y: 11))

                // 6. Current Playhead Cursor
                var head = Path()
                head.move(to: CGPoint(x: cursorX, y: 4))
                head.addLine(to: CGPoint(x: cursorX, y: size.height - 14))
                context.stroke(head, with: .color(dragMode != .none ? .yellow : .white), lineWidth: 2.4)
                let dotRect = CGRect(x: cursorX - 4, y: waveCenterY - 4, width: 8, height: 8)
                context.fill(Path(ellipseIn: dotRect), with: .color(.white))
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in
                        if dragMode == .none {
                            let inTopHandleBand = value.startLocation.y < height * 0.28
                            let hitThreshold: CGFloat = 24.0
                            let distA = abs(value.startLocation.x - xPosition(for: loopRange.startMs, padX: padX, trackW: trackW, duration: duration))
                            let distB = abs(value.startLocation.x - xPosition(for: loopRange.endMs, padX: padX, trackW: trackW, duration: duration))
                            if inTopHandleBand && distA <= hitThreshold && distA <= distB {
                                dragMode = .markerA
                            } else if inTopHandleBand && distB <= hitThreshold {
                                dragMode = .markerB
                            } else {
                                dragMode = .playhead
                            }
                        }

                        let rawT = timeMilliseconds(for: value.location.x, padX: padX, trackW: trackW, duration: duration)
                        switch dragMode {
                        case .markerA:
                            let clampedA = max(0.0, min(rawT, loopRange.endMs - 1000.0))
                            onLoopMarkerChanged(true, clampedA)
                            onScrubChanged(clampedA)
                        case .markerB:
                            let clampedB = min(duration, max(rawT, loopRange.startMs + 1000.0))
                            onLoopMarkerChanged(false, clampedB)
                            onScrubChanged(clampedB)
                        case .playhead, .none:
                            onScrubChanged(rawT)
                        }
                    }
                    .onEnded { value in
                        let rawT = timeMilliseconds(for: value.location.x, padX: padX, trackW: trackW, duration: duration)
                        let finalT: Double
                        switch dragMode {
                        case .markerA:
                            finalT = max(0.0, min(rawT, loopRange.endMs - 1000.0))
                        case .markerB:
                            finalT = min(duration, max(rawT, loopRange.startMs + 1000.0))
                        case .playhead, .none:
                            finalT = rawT
                        }
                        dragMode = .none
                        onScrubEnded(finalT)
                    }
            )
        }
        .frame(height: 68)
    }

    private func xPosition(for tMs: Double, padX: CGFloat, trackW: CGFloat, duration: Double) -> CGFloat {
        padX + CGFloat(min(max(tMs / duration, 0.0), 1.0)) * trackW
    }

    private func timeMilliseconds(for x: CGFloat, padX: CGFloat, trackW: CGFloat, duration: Double) -> Double {
        let norm = min(max(Double((x - padX) / trackW), 0.0), 1.0)
        return norm * duration
    }
}
