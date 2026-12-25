import XCTest
@testable import ChartCore

final class ChartCoreTests: XCTestCase {
    private func workspaceChartURL(_ fileName: String) -> URL {
        // Resolves relative to ArcPractice/Packages/ChartCore/Tests/ChartCoreTests/ChartCoreTests.swift
        let thisFile = URL(fileURLWithPath: #filePath)
        return thisFile
            .deletingLastPathComponent() // ChartCoreTests
            .deletingLastPathComponent() // Tests
            .deletingLastPathComponent() // ChartCore
            .deletingLastPathComponent() // Packages
            .deletingLastPathComponent() // ArcPractice
            .deletingLastPathComponent() // Practice workspace root
            .appendingPathComponent(fileName)
    }

    func testParseArcahvChart() throws {
        let url = workspaceChartURL("arcahv.aff")
        try XCTSkipUnless(FileManager.default.fileExists(atPath: url.path), "arcahv.aff not present")

        let doc = try AFFParser(options: AFFParserOptions(strictMode: true)).parse(fileURL: url)
        XCTAssertEqual(doc.header.audioOffsetMs, -1256)
        XCTAssertEqual(doc.timingGroups.count, 1)
        XCTAssertEqual(doc.baseTimingGroup.timings.count, 194)
        XCTAssertEqual(doc.allTaps.count, 190)
        XCTAssertEqual(doc.allHolds.count, 60)
        XCTAssertEqual(doc.allArcs.count, 705)
        XCTAssertEqual(doc.totalArcTapCount, 227)
        XCTAssertEqual(doc.allSceneControls.count, 152)
        XCTAssertFalse(doc.usesSixKeyLanes)

        // Timing integration: positive jump at 1251ms (57300 BPM for 5ms) then negative BPM (-191) at 1256ms
        let engine = ChartTimingEngine(document: doc)
        let fp1251 = engine.floorPosition(at: 1251.0)
        let fp1256 = engine.floorPosition(at: 1256.0)
        let fp1413 = engine.floorPosition(at: 1413.0)
        XCTAssertGreaterThan(fp1256 - fp1251, 280.0)
        XCTAssertLessThan(fp1413, fp1256, "Negative BPM must move floor position backward")

        // Negative query time during 3s lead-in
        let fpNeg = engine.floorPosition(at: -3000.0)
        XCTAssertEqual(fpNeg, -191.0 * 3.0, accuracy: 1e-6)

        // State replay on arcahv scenecontrols
        let replayer = ChartStateReplayer(document: doc, timingEngine: engine)
        let s1 = replayer.evaluate(at: 1881.0, isScrubbing: true) // midway through 1256 -> +1.25s distort & debris
        XCTAssertTrue(s1.judgmentSuspended)
        XCTAssertEqual(s1.scene.arcahvDistortIntensity, 0.5, accuracy: 0.01)
        XCTAssertEqual(s1.scene.arcahvDebrisIntensity, 0.5, accuracy: 0.01)

        let s2 = replayer.evaluate(at: 2600.0, isScrubbing: true) // after distort reset at 2513 (0.01s) and redline pulse
        XCTAssertEqual(s2.scene.arcahvDistortIntensity, 0.0, accuracy: 1e-6)
        XCTAssertGreaterThan(s2.scene.redlinePulseIntensity, 0.9)
    }

    func testParseTestifyChartAndSixKeyStateReplay() throws {
        let url = workspaceChartURL("testify.aff")
        try XCTSkipUnless(FileManager.default.fileExists(atPath: url.path), "testify.aff not present")

        let doc = try AFFParser(options: AFFParserOptions(strictMode: true)).parse(fileURL: url)
        XCTAssertEqual(doc.header.audioOffsetMs, 0)
        XCTAssertEqual(doc.timingGroups.count, 2)
        XCTAssertEqual(doc.allTaps.count, 554)
        XCTAssertEqual(doc.allHolds.count, 123)
        XCTAssertEqual(doc.allArcs.count, 1056)
        XCTAssertEqual(doc.totalArcTapCount, 383)
        XCTAssertEqual(doc.allSceneControls.count, 8)
        XCTAssertTrue(doc.usesSixKeyLanes)

        // Ensure taps are strictly non-decreasing after parse sorting (file has 7 out-of-order taps)
        let tapTimes = doc.baseTimingGroup.taps.map(\.timeMs)
        XCTAssertEqual(tapTimes, tapTimes.sorted())

        // Verify 6K state replay across both enwiden segments and backward scrubbing
        let replayer = ChartStateReplayer(document: doc)

        let before6K = replayer.evaluate(at: 50000.0, isScrubbing: true)
        XCTAssertEqual(before6K.scene.enwidenLanesProgress, 0.0, accuracy: 1e-6)
        XCTAssertFalse(before6K.scene.isSixKeyActive)

        let midOpen = replayer.evaluate(at: 87471.5, isScrubbing: true)
        XCTAssertEqual(midOpen.scene.enwidenLanesProgress, 0.5, accuracy: 0.01)
        XCTAssertEqual(midOpen.scene.enwidenCameraProgress, 0.5, accuracy: 0.01)
        XCTAssertTrue(midOpen.scene.isSixKeyActive)

        let inside6K = replayer.evaluate(at: 90251.0, isScrubbing: true)
        XCTAssertEqual(inside6K.scene.enwidenLanesProgress, 1.0, accuracy: 1e-6)
        XCTAssertEqual(inside6K.scene.enwidenCameraProgress, 1.0, accuracy: 1e-6)

        let backTo4K = replayer.evaluate(at: 110000.0, isScrubbing: true)
        XCTAssertEqual(backTo4K.scene.enwidenLanesProgress, 0.0, accuracy: 1e-6)
        XCTAssertEqual(backTo4K.scene.enwidenCameraProgress, 0.0, accuracy: 1e-6)

        let second6K = replayer.evaluate(at: 160000.0, isScrubbing: true)
        XCTAssertEqual(second6K.scene.enwidenLanesProgress, 1.0, accuracy: 1e-6)

        // Scrubbing backward must cleanly restore pre-6K state
        let scrubbedBack = replayer.evaluate(at: 10000.0, isScrubbing: true)
        XCTAssertEqual(scrubbedBack.scene.enwidenLanesProgress, 0.0, accuracy: 1e-6)

        // Verify timeline 6K intervals
        let timeline = TimelineBuilder.build(from: doc, bucketCount: 160)
        XCTAssertEqual(timeline.sixKeyIntervals.count, 2)
        XCTAssertEqual(timeline.sixKeyIntervals[0].startTimeMs, 87303)
        XCTAssertEqual(timeline.sixKeyIntervals[0].endTimeMs, 103482)
        XCTAssertEqual(timeline.sixKeyIntervals[1].startTimeMs, 157078)
    }

    func testCameraReplayAndReset() throws {
        let aff = """
        AudioOffset:0
        -
        timing(0,120.00,4.00);
        camera(1000,100.00,-50.00,200.00,10.00,20.00,30.00,l,1000);
        camera(2500,-40.00,0.00,0.00,0.00,0.00,-15.00,s,1000);
        camera(4000,0.00,0.00,0.00,0.00,0.00,0.00,reset,500);
        scenecontrol(1500,trackhide);
        scenecontrol(3000,trackshow);
        """
        let doc = try AFFParser().parse(aff)
        let replayer = ChartStateReplayer(document: doc)

        let midFirst = replayer.evaluate(at: 1500.0, isScrubbing: true)
        XCTAssertEqual(midFirst.camera.moveX, 50.0, accuracy: 1e-6)
        XCTAssertEqual(midFirst.camera.moveY, -25.0, accuracy: 1e-6)
        XCTAssertEqual(midFirst.camera.rotZ, 15.0, accuracy: 1e-6)

        let afterSecond = replayer.evaluate(at: 3600.0, isScrubbing: true)
        XCTAssertEqual(afterSecond.camera.moveX, 60.0, accuracy: 1e-6)
        XCTAssertEqual(afterSecond.camera.rotZ, 15.0, accuracy: 1e-6)
        XCTAssertEqual(afterSecond.scene.trackAlpha, 0.6, accuracy: 1e-6)

        let midReset = replayer.evaluate(at: 4250.0, isScrubbing: true)
        XCTAssertEqual(midReset.camera.moveX, 30.0, accuracy: 1e-6)

        let afterReset = replayer.evaluate(at: 4600.0, isScrubbing: true)
        XCTAssertEqual(afterReset.camera, .zero)
        XCTAssertEqual(afterReset.scene.trackAlpha, 1.0, accuracy: 1e-6)
    }

    func testPlaybackSpeedAndThreeSecondLeadIn() {
        var cfg = PlaybackSpeedConfig(rateCenti: 100, preservePitch: true, scrollFollowsRate: false, baseScrollSpeed: 5.0)
        XCTAssertTrue(cfg.isNativeOriginalSpeed)
        XCTAssertEqual(cfg.formattedRate, "1.00×")

        cfg.step(by: -25) // 0.75x
        XCTAssertEqual(cfg.rateCenti, 75)
        XCTAssertFalse(cfg.isNativeOriginalSpeed)
        XCTAssertEqual(cfg.effectiveScrollSpeed, 5.0 / 0.75, accuracy: 1e-6)
        XCTAssertEqual(cfg.leadInStartChartTimeMs(segmentStartMs: 10000.0), 7750.0, accuracy: 1e-6)

        cfg.step(by: 1) // 0.76x
        XCTAssertEqual(cfg.rateCenti, 76)
        XCTAssertEqual(cfg.formattedRate, "0.76×")

        cfg.scrollFollowsRate = true
        XCTAssertEqual(cfg.effectiveScrollSpeed, 5.0, accuracy: 1e-6)
    }

    func testAbsoluteNihilAndRotaenoPacks() throws {
        let packNames = ["- Absolute Nihil", "- Rotaeno"]
        var checked = 0

        for packName in packNames {
            let packURL = workspaceChartURL(packName)
            guard FileManager.default.fileExists(atPath: packURL.path) else { continue }
            let enumerator = FileManager.default.enumerator(at: packURL, includingPropertiesForKeys: nil)
            while let fileURL = enumerator?.nextObject() as? URL {
                guard fileURL.pathExtension.lowercased() == "aff" else { continue }
                let doc = try AFFParser(options: AFFParserOptions(strictMode: true)).parse(fileURL: fileURL)
                let engine = ChartTimingEngine(document: doc)
                let replayer = ChartStateReplayer(document: doc, timingEngine: engine)
                let timeline = TimelineBuilder.build(from: doc, bucketCount: 160)
                XCTAssertGreaterThan(timeline.durationMs, 0)

                // Verify scrubbing across lead-in, midpoints, and end never crashes or produces NaN
                let leadIn = replayer.evaluate(at: -3000.0, isScrubbing: true)
                XCTAssertTrue(leadIn.judgmentSuspended)
                XCTAssertFalse(leadIn.baseBPM.isNaN)

                let mid = replayer.evaluate(at: Double(doc.maxTimeMs) * 0.5, isScrubbing: true)
                XCTAssertFalse(engine.floorPosition(at: mid.timeMs).isNaN)
                checked += 1
            }
        }

        try XCTSkipIf(checked == 0, "Pack directories not present")
        XCTAssertEqual(checked, 35)

        // Targeted regression: Alter Ego ETR hidegroup lead-in & mid-song toggle + noinput exclusion
        let alterEgo4 = workspaceChartURL("- Absolute Nihil/nihil_alterego/4.aff")
        let aeDoc = try AFFParser().parse(fileURL: alterEgo4)
        XCTAssertEqual(aeDoc.timingGroups.count, 11)
        XCTAssertTrue(aeDoc.timingGroups[7].attributes.noInput)
        XCTAssertTrue(aeDoc.timingGroups[8].attributes.noInput)
        let aeReplayer = ChartStateReplayer(document: aeDoc)
        let aeLeadIn = aeReplayer.evaluate(at: -1500.0, isScrubbing: true)
        XCTAssertEqual(aeLeadIn.scene.hiddenTimingGroupIDs, Set([1, 2, 5, 6, 8]))
        let aeAfterSwap = aeReplayer.evaluate(at: 95000.0, isScrubbing: true)
        XCTAssertTrue(aeAfterSwap.scene.hiddenTimingGroupIDs.contains(7))
        XCTAssertFalse(aeAfterSwap.scene.hiddenTimingGroupIDs.contains(8))

        // Targeted regression: Vulcanus FTR 9999999 BPM jump + 0 BPM stop constancy
        let vulcanus2 = workspaceChartURL("- Rotaeno/rotaeno_vulcanus/2.aff")
        let vDoc = try AFFParser().parse(fileURL: vulcanus2)
        let vEngine = ChartTimingEngine(document: vDoc)
        let fpBeforeJump = vEngine.floorPosition(at: 98490.0)
        let fpAfterJump = vEngine.floorPosition(at: 98492.0)
        XCTAssertGreaterThan(fpAfterJump - fpBeforeJump, 19999.0)
        XCTAssertEqual(vEngine.floorPosition(at: 98500.0), vEngine.floorPosition(at: 98550.0), accuracy: 1e-9)
    }

    func testMultiTouchJudgmentEngineArbitrationRedArcAndScoring() throws {
        let aff = """
        AudioOffset:0
        -
        timing(0,120.00,4.00);
        (1000,1);
        (1500,2);
        (2000,3);
        arc(3000,4000,0.50,0.50,s,0.50,0.50,0,none,false);
        arc(3000,4000,0.50,0.50,s,0.50,0.50,1,none,false);
        """
        let doc = try AFFParser().parse(aff)
        let judge = JudgmentEngine(document: doc)
        judge.reset(toChartTimeMs: 0.0)

        // 1. Tap 1 @ 1010ms (+10ms -> Shiny Pure)
        let r1 = judge.update(
            chartTimeMs: 1010.0,
            hostRealSec: 1.01,
            playbackRate: 1.0,
            isAutoPlay: false,
            judgmentSuspended: false,
            touches: [TouchContactSample(touchID: 1, groundLane: 1, skyWorldX: -1.5, skyWorldY: 0.1, isNewTouchDown: true)]
        )
        XCTAssertEqual(r1.stats.shinyPureCount, 1)
        XCTAssertEqual(r1.stats.combo, 1)

        // 2. Tap 2 @ 1570ms (+70ms -> Far Late)
        let r2 = judge.update(
            chartTimeMs: 1570.0,
            hostRealSec: 1.57,
            playbackRate: 1.0,
            isAutoPlay: false,
            judgmentSuspended: false,
            touches: [TouchContactSample(touchID: 2, groundLane: 2, skyWorldX: -0.5, skyWorldY: 0.1, isNewTouchDown: true)]
        )
        XCTAssertEqual(r2.stats.farLateCount, 1)
        XCTAssertEqual(r2.stats.combo, 2)
        XCTAssertEqual(r2.stats.meanTapOffsetMs, 40.0, accuracy: 1e-6) // (+10 + +70) / 2

        // 3. Tap 3 unhit past +100ms window -> Lost & combo reset
        let r3 = judge.update(
            chartTimeMs: 2150.0,
            hostRealSec: 2.15,
            playbackRate: 1.0,
            isAutoPlay: false,
            judgmentSuspended: false,
            touches: []
        )
        XCTAssertEqual(r3.stats.lostCount, 1)
        XCTAssertEqual(r3.stats.combo, 0)

        // 4. Overlapping blue (color 0) and red (color 1) arcs touched by ONE single finger -> Red-Arc conflict on second arc!
        let r4 = judge.update(
            chartTimeMs: 3200.0,
            hostRealSec: 3.20,
            playbackRate: 1.0,
            isAutoPlay: false,
            judgmentSuspended: false,
            touches: [TouchContactSample(touchID: 9, groundLane: nil, skyWorldX: 0.0, skyWorldY: 1.10, isNewTouchDown: true)]
        )
        XCTAssertEqual(r4.arcVisualStates[0], .active)
        XCTAssertEqual(r4.arcVisualStates[1], .redConflict)
        // Authentic Arcaea audio parity: continuous Arc ticks must NOT emit click/arcTick sound triggers
        XCTAssertFalse(r4.soundTriggers.contains(.arcTick))
    }
}
