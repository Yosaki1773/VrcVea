using System;
using System.Collections.Generic;
using System.IO;
using Affdata.Core.Chart;
using Affdata.Core.Geometry;
using ArcPractice.Chart;
using NUnit.Framework;
using UnityEngine;

namespace ArcPractice.Tests
{
    public sealed class ChartCoreTests
    {
        private static string WorkspaceRoot
            => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));

        private static string WorkspacePath(string relativePath)
            => Path.Combine(WorkspaceRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        [Test]
        public void ParseArcahvChart_TimingsNegativeBpmAndSceneControls()
        {
            string path = WorkspacePath("arcahv.aff");
            if (!File.Exists(path))
                Assert.Ignore($"arcahv.aff not present at {path}");

            var doc = new AffParser(new AffParserOptions(strictMode: true)).ParseFile(path);
            Assert.AreEqual(-1256, doc.Header.AudioOffsetMs);
            Assert.AreEqual(1, doc.TimingGroups.Count);
            Assert.AreEqual(194, doc.BaseTimingGroup.Timings.Count);
            Assert.AreEqual(190, doc.AllTaps.Count);
            Assert.AreEqual(60, doc.AllHolds.Count);
            Assert.AreEqual(705, doc.AllArcs.Count);
            Assert.AreEqual(227, doc.TotalArcTapCount);
            Assert.AreEqual(152, doc.AllSceneControls.Count);
            Assert.IsFalse(doc.UsesSixKeyLanes);

            // BeatLineGenerator integration via Affdata.Core
            var beatLines = new List<int>(BeatLineGenerator.Generate(doc.ToBaseBeatLineTimings(), doc.MaxTimeMs));
            Assert.Greater(beatLines.Count, 50);

            // Positive jump at 1251ms (57300 BPM for 5ms) then negative BPM (-191) at 1256ms
            var engine = new ChartTimingEngine(doc);
            double fp1251 = engine.FloorPositionAt(1251.0);
            double fp1256 = engine.FloorPositionAt(1256.0);
            double fp1413 = engine.FloorPositionAt(1413.0);
            Assert.Greater(fp1256 - fp1251, 280.0);
            Assert.Less(fp1413, fp1256, "Negative BPM must move floor position backward");

            // Negative query time during 3s lead-in
            double fpNeg = engine.FloorPositionAt(-3000.0);
            Assert.AreEqual(-191.0 * 3.0, fpNeg, 1e-6);

            // State replay on arcahv scenecontrols
            var replayer = new ChartStateReplayer(doc, engine);
            var s1 = replayer.Evaluate(1881.0, isScrubbing: true);
            Assert.IsTrue(s1.JudgmentSuspended);
            Assert.AreEqual(0.5, s1.Scene.ArcahvDistortIntensity, 0.01);
            Assert.AreEqual(0.5, s1.Scene.ArcahvDebrisIntensity, 0.01);

            var s2 = replayer.Evaluate(2600.0, isScrubbing: true);
            Assert.AreEqual(0.0, s2.Scene.ArcahvDistortIntensity, 1e-6);
            // Exact AffdataEdit RedlineAlphaAt oscillates between 200/255 (~0.784) and 255/255 (1.0)
            Assert.GreaterOrEqual(s2.Scene.RedlinePulseIntensity, 200.0 / 255.0 - 1e-5);
            Assert.LessOrEqual(s2.Scene.RedlinePulseIntensity, 1.0 + 1e-6);
        }

        [Test]
        public void ParseTestifyChart_SixKeyReplaySortingAndTimeline()
        {
            string path = WorkspacePath("testify.aff");
            if (!File.Exists(path))
                Assert.Ignore($"testify.aff not present at {path}");

            var doc = new AffParser(new AffParserOptions(strictMode: true)).ParseFile(path);
            Assert.AreEqual(0, doc.Header.AudioOffsetMs);
            Assert.AreEqual(2, doc.TimingGroups.Count);
            Assert.AreEqual(554, doc.AllTaps.Count);
            Assert.AreEqual(123, doc.AllHolds.Count);
            Assert.AreEqual(1056, doc.AllArcs.Count);
            Assert.AreEqual(383, doc.TotalArcTapCount);
            Assert.AreEqual(8, doc.AllSceneControls.Count);
            Assert.IsTrue(doc.UsesSixKeyLanes);

            // Ensure taps are strictly non-decreasing after parse sorting (file has 7 out-of-order taps)
            var baseTaps = doc.BaseTimingGroup.Taps;
            for (int i = 1; i < baseTaps.Count; i++)
                Assert.LessOrEqual(baseTaps[i - 1].TimeMs, baseTaps[i].TimeMs);

            var replayer = new ChartStateReplayer(doc);

            var before6K = replayer.Evaluate(50000.0, isScrubbing: true);
            Assert.AreEqual(0.0, before6K.Scene.EnwidenLanesProgress, 1e-6);
            Assert.IsFalse(before6K.Scene.IsSixKeyActive);

            var midOpen = replayer.Evaluate(87471.5, isScrubbing: true);
            Assert.AreEqual(0.5, midOpen.Scene.EnwidenLanesProgress, 0.01);
            Assert.AreEqual(0.5, midOpen.Scene.EnwidenCameraProgress, 0.01);
            Assert.IsTrue(midOpen.Scene.IsSixKeyActive);

            var inside6K = replayer.Evaluate(90251.0, isScrubbing: true);
            Assert.AreEqual(1.0, inside6K.Scene.EnwidenLanesProgress, 1e-6);
            Assert.AreEqual(1.0, inside6K.Scene.EnwidenCameraProgress, 1e-6);

            var backTo4K = replayer.Evaluate(110000.0, isScrubbing: true);
            Assert.AreEqual(0.0, backTo4K.Scene.EnwidenLanesProgress, 1e-6);
            Assert.AreEqual(0.0, backTo4K.Scene.EnwidenCameraProgress, 1e-6);

            var second6K = replayer.Evaluate(160000.0, isScrubbing: true);
            Assert.AreEqual(1.0, second6K.Scene.EnwidenLanesProgress, 1e-6);

            var scrubbedBack = replayer.Evaluate(10000.0, isScrubbing: true);
            Assert.AreEqual(0.0, scrubbedBack.Scene.EnwidenLanesProgress, 1e-6);

            // Every outer 6K tap must fall inside active enwidenLanes
            for (int i = 0; i < baseTaps.Count; i++)
            {
                if (baseTaps[i].IsExtraSixKeyLane)
                    Assert.GreaterOrEqual(replayer.Evaluate(baseTaps[i].TimeMs).Scene.EnwidenLanesProgress, 0.99);
            }

            var timeline = TimelineBuilder.Build(doc, bucketCount: 160);
            Assert.AreEqual(2, timeline.SixKeyIntervals.Count);
            Assert.AreEqual(87303, timeline.SixKeyIntervals[0].StartTimeMs);
            Assert.AreEqual(103482, timeline.SixKeyIntervals[0].EndTimeMs);
            Assert.AreEqual(157078, timeline.SixKeyIntervals[1].StartTimeMs);
        }

        [Test]
        public void ParseAll35PackCharts_AndVerifyTargetedGimmicks()
        {
            string[] packNames = { "- Absolute Nihil", "- Rotaeno" };
            var parser = new AffParser(new AffParserOptions(strictMode: true));
            int checkedCount = 0;

            for (int p = 0; p < packNames.Length; p++)
            {
                string packDir = WorkspacePath(packNames[p]);
                if (!Directory.Exists(packDir)) continue;

                foreach (string affPath in Directory.EnumerateFiles(packDir, "*.aff", SearchOption.AllDirectories))
                {
                    var doc = parser.ParseFile(affPath);
                    var engine = new ChartTimingEngine(doc);
                    var replayer = new ChartStateReplayer(doc, engine);
                    var timeline = TimelineBuilder.Build(doc, bucketCount: 160);

                    Assert.Greater(timeline.DurationMs, 0, affPath);

                    var leadIn = replayer.Evaluate(-3000.0, isScrubbing: true);
                    Assert.IsTrue(leadIn.JudgmentSuspended);
                    Assert.IsFalse(double.IsNaN(leadIn.BaseBpm));

                    var mid = replayer.Evaluate(doc.MaxTimeMs * 0.5, isScrubbing: true);
                    double fpMid = engine.FloorPositionAt(mid.TimeMs);
                    Assert.IsFalse(double.IsNaN(fpMid) || double.IsInfinity(fpMid), affPath);

                    checkedCount++;
                }
            }

            if (checkedCount == 0)
                Assert.Ignore("Local pack directories (- Absolute Nihil / - Rotaeno) not present.");

            Assert.AreEqual(35, checkedCount, "Expected 17 (- Absolute Nihil) + 18 (- Rotaeno) = 35 pack AFF files.");

            // Targeted regression 1: nihil_alterego/4.aff (11 timing groups, noinput, lead-in hidegroup, TG#9 vibration)
            string ae4Path = WorkspacePath("- Absolute Nihil/nihil_alterego/4.aff");
            var aeDoc = parser.ParseFile(ae4Path);
            Assert.AreEqual(11, aeDoc.TimingGroups.Count);
            Assert.IsTrue(aeDoc.TimingGroups[7].Attributes.NoInput);
            Assert.IsTrue(aeDoc.TimingGroups[8].Attributes.NoInput);

            var aeReplayer = new ChartStateReplayer(aeDoc);
            CollectionAssert.AreEquivalent(new[] { 1, 2, 5, 6, 8 }, aeReplayer.Evaluate(-1500.0, true).Scene.HiddenTimingGroupIds);
            CollectionAssert.AreEquivalent(new[] { 2, 5, 6, 8 }, aeReplayer.Evaluate(13800.0, true).Scene.HiddenTimingGroupIds);
            CollectionAssert.AreEquivalent(new[] { 3, 4, 8 }, aeReplayer.Evaluate(83350.0, true).Scene.HiddenTimingGroupIds);
            CollectionAssert.AreEquivalent(new[] { 3, 4, 7 }, aeReplayer.Evaluate(95000.0, true).Scene.HiddenTimingGroupIds);

            var aeEngine = new ChartTimingEngine(aeDoc);
            Assert.Less(aeEngine.FloorPositionAt(107006.0, 9), aeEngine.FloorPositionAt(106967.0, 9));
            Assert.Greater(aeEngine.FloorPositionAt(107044.0, 9), aeEngine.FloorPositionAt(107006.0, 9));
            Assert.Less(aeEngine.FloorPositionAt(110000.0, 9), aeEngine.FloorPositionAt(108000.0, 9));

            // Targeted regression 2: rotaeno_vulcanus/2.aff (9999999 BPM jump + 0 BPM stop + hidegroup + color 2 green arc)
            string vul2Path = WorkspacePath("- Rotaeno/rotaeno_vulcanus/2.aff");
            var vDoc = parser.ParseFile(vul2Path);
            var vEngine = new ChartTimingEngine(vDoc);
            var vReplayer = new ChartStateReplayer(vDoc, vEngine);
            Assert.Greater(vEngine.FloorPositionAt(98492.0) - vEngine.FloorPositionAt(98490.0), 19999.0);
            Assert.AreEqual(vEngine.FloorPositionAt(98500.0), vEngine.FloorPositionAt(98550.0), 1e-9);
            CollectionAssert.IsEmpty(vReplayer.Evaluate(50000.0).Scene.HiddenTimingGroupIds);
            CollectionAssert.AreEquivalent(new[] { 1 }, vReplayer.Evaluate(98490.0).Scene.HiddenTimingGroupIds);

            // Targeted regression 3: rotaeno_mvurbd/2.aff (lead-in hidegroup & 112456ms group swap)
            string mv2Path = WorkspacePath("- Rotaeno/rotaeno_mvurbd/2.aff");
            var mvDoc = parser.ParseFile(mv2Path);
            var mvReplayer = new ChartStateReplayer(mvDoc);
            CollectionAssert.AreEquivalent(new[] { 1 }, mvReplayer.Evaluate(-2000.0).Scene.HiddenTimingGroupIds);
            CollectionAssert.AreEquivalent(new[] { 1 }, mvReplayer.Evaluate(112455.0).Scene.HiddenTimingGroupIds);
            CollectionAssert.AreEquivalent(new[] { 2 }, mvReplayer.Evaluate(112456.0).Scene.HiddenTimingGroupIds);

            // Targeted regression 4: rotaeno_invertedworld/4.aff (57 timing events & color 2 green arcs)
            string iw4Path = WorkspacePath("- Rotaeno/rotaeno_invertedworld/4.aff");
            var iwDoc = parser.ParseFile(iw4Path);
            Assert.AreEqual(57, iwDoc.BaseTimingGroup.Timings.Count);
            bool hasGreenArc = false;
            for (int i = 0; i < iwDoc.BaseTimingGroup.Arcs.Count; i++)
                if (iwDoc.BaseTimingGroup.Arcs[i].Color == 2) { hasGreenArc = true; break; }
            Assert.IsTrue(hasGreenArc);
        }

        [Test]
        public void CameraReplayAndReset_RestoresExactState()
        {
            const string aff = @"AudioOffset:0
-
timing(0,120.00,4.00);
camera(1000,100.00,-50.00,200.00,10.00,20.00,30.00,l,1000);
camera(2500,-40.00,0.00,0.00,0.00,0.00,-15.00,s,1000);
camera(4000,0.00,0.00,0.00,0.00,0.00,0.00,reset,500);
scenecontrol(1500,trackhide);
scenecontrol(3000,trackshow);
";
            var doc = new AffParser().Parse(aff);
            var replayer = new ChartStateReplayer(doc);

            var midFirst = replayer.Evaluate(1500.0, isScrubbing: true);
            Assert.AreEqual(50.0, midFirst.Camera.MoveX, 1e-6);
            Assert.AreEqual(-25.0, midFirst.Camera.MoveY, 1e-6);
            Assert.AreEqual(15.0, midFirst.Camera.RotZ, 1e-6);
            Assert.IsFalse(midFirst.Camera.IsReset);

            var afterSecond = replayer.Evaluate(3600.0, isScrubbing: true);
            Assert.AreEqual(60.0, afterSecond.Camera.MoveX, 1e-6);
            Assert.AreEqual(15.0, afterSecond.Camera.RotZ, 1e-6);
            Assert.IsFalse(afterSecond.Camera.IsReset);
            // Exact AffdataEdit ArcSceneControlManager stepped-quadratic trackshow fade at 60%: 0.6^2 = 0.36 -> (int)(255*0.36)/255
            Assert.AreEqual((int)(255 * 0.36) / 255.0, afterSecond.Scene.TrackAlpha, 0.02);

            // Exact AffdataEdit ArcSceneControlManager BackgroundDarken active during trackhide (t = 2000ms)
            var duringHide = replayer.Evaluate(2000.0, isScrubbing: true);
            Assert.Greater(duringHide.Scene.BackgroundDarkenAlpha, 0.9);

            // Exact AffdataEdit CameraTimeline: reset immediately discards earlier transforms & restores IsReset = true
            var midReset = replayer.Evaluate(4250.0, isScrubbing: true);
            Assert.AreEqual(0.0, midReset.Camera.MoveX, 1e-6);
            Assert.IsTrue(midReset.Camera.IsReset);

            var afterReset = replayer.Evaluate(4600.0, isScrubbing: true);
            Assert.AreEqual(CameraTransformState.Zero, afterReset.Camera);
            Assert.AreEqual(1.0, afterReset.Scene.TrackAlpha, 1e-6);
        }

        [Test]
        public void PlaybackSpeedConfig_ThreeSecondLeadInAndOffsetScaling()
        {
            var cfg = new PlaybackSpeedConfig(rateCenti: 100, preservePitch: true, scrollFollowsRate: false, baseScrollSpeed: 5.0);
            Assert.IsTrue(cfg.IsNativeOriginalSpeed);
            Assert.AreEqual("1.00×", cfg.FormattedRate);

            cfg.Step(-25); // 0.75x
            Assert.AreEqual(75, cfg.RateCenti);
            Assert.IsFalse(cfg.IsNativeOriginalSpeed);
            Assert.AreEqual(5.0 / 0.75, cfg.EffectiveScrollSpeed, 1e-6);
            Assert.AreEqual(7750.0, cfg.LeadInStartChartTimeMs(10000.0), 1e-6);
            Assert.AreEqual(30, cfg.ComputeEffectiveDeviceOffsetMs(30.0, 10.0)); // round(40 * 0.75) = 30

            cfg.Step(1); // 0.76x
            Assert.AreEqual(76, cfg.RateCenti);
            Assert.AreEqual("0.76×", cfg.FormattedRate);

            cfg.ScrollFollowsRate = true;
            Assert.AreEqual(5.0, cfg.EffectiveScrollSpeed, 1e-6);
        }

        [Test]
        public void MultiTouchJudgmentEngine_ArbitrationRedArcAndSilentContinuousTicks()
        {
            const string aff = @"AudioOffset:0
-
timing(0,120.00,4.00);
(1000,1);
(1500,2);
(2000,3);
arc(3000,4000,0.00,0.00,s,0.50,0.50,0,none,false);
arc(3000,4000,1.00,1.00,s,0.50,0.50,1,none,false);
";
            var doc = new AffParser().Parse(aff);
            var judge = new JudgmentEngine(doc);
            judge.Reset(0.0);

            // 1. Tap 1 @ 1010ms (+10ms -> Shiny Pure)
            var r1 = judge.Update(
                1010.0, 1.01, 1.0, false, false,
                new[] { new TouchContactSample(1, groundLane: 1, skyWorldX: ChartWorldCoordinates.LaneToWorldX(1), skyWorldY: 0.1, isNewTouchDown: true) });
            Assert.AreEqual(1, r1.Stats.ShinyPureCount);
            Assert.AreEqual(1, r1.Stats.Combo);
            Assert.AreEqual(1, r1.SoundTriggers.Count);
            Assert.AreEqual(JudgedSoundTrigger.Tap, r1.SoundTriggers[0]);

            // 2. Tap 2 @ 1570ms (+70ms -> Far Late)
            var r2 = judge.Update(
                1570.0, 1.57, 1.0, false, false,
                new[] { new TouchContactSample(2, groundLane: 2, skyWorldX: ChartWorldCoordinates.LaneToWorldX(2), skyWorldY: 0.1, isNewTouchDown: true) });
            Assert.AreEqual(1, r2.Stats.FarLateCount);
            Assert.AreEqual(2, r2.Stats.Combo);
            Assert.AreEqual(40.0, r2.Stats.MeanTapOffsetMs, 1e-6);

            // 3. Tap 3 unhit past +100ms window -> Lost & combo reset (exact Arc-mobile 0x10073ba68)
            var r3 = judge.Update(2105.0, 2.105, 1.0, false, false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(1, r3.Stats.LostCount);
            Assert.AreEqual(0, r3.Stats.Combo);

            // 4. Separate blue (0, x=0.0) and red (1, x=1.0) arcs:
            // Touching blue with finger 9 locks finger 9 to blue and emits ArcSound once;
            // dragging that SAME finger 9 onto red (distance >= 2.00) triggers Red-Arc conflict!
            double blueWx = ChartWorldCoordinates.ArcXToWorld(0.0);
            double redWx = ChartWorldCoordinates.ArcXToWorld(1.0);
            double arcWy = ChartWorldCoordinates.ArcYToWorld(0.5);
            var r4 = judge.Update(
                3050.0, 3.05, 1.0, false, false,
                new[] { new TouchContactSample(9, groundLane: null, skyWorldX: blueWx, skyWorldY: arcWy, isNewTouchDown: true) });
            Assert.AreEqual(ArcTrackingVisualState.Active, r4.ArcVisualStates[0]);
            Assert.AreEqual(ArcTrackingVisualState.Idle, r4.ArcVisualStates[1]);
            Assert.AreEqual(1, r4.SoundTriggers.Count, "Arc head touch must emit single ArcSound once.");
            Assert.AreEqual(JudgedSoundTrigger.SkyTap, r4.SoundTriggers[0]);

            // Dragging same finger 9 onto red arc without lifting -> RedConflict on red arc
            var rConflict = judge.Update(
                3120.0, 3.12, 1.0, false, false,
                new[] { new TouchContactSample(9, groundLane: null, skyWorldX: redWx, skyWorldY: arcWy, isNewTouchDown: false) });
            Assert.AreEqual(ArcTrackingVisualState.RedConflict, rConflict.ArcVisualStates[1]);

            // Moving finger 9 back to blue arc at 3300ms while holding must remain strictly silent
            var r5 = judge.Update(
                3300.0, 3.30, 1.0, false, false,
                new[] { new TouchContactSample(9, groundLane: null, skyWorldX: blueWx, skyWorldY: arcWy, isNewTouchDown: false) });
            Assert.AreEqual(ArcTrackingVisualState.Active, r5.ArcVisualStates[0]);
            Assert.AreEqual(0, r5.SoundTriggers.Count, "Continuous Arc ticks after head must be strictly silent.");
        }

        [Test]
        public void OfficialArcaeaTimingWindows_ChartTimeSpeedInvarianceAndArcRules()
        {
            const string aff = @"AudioOffset:0
-
timing(0,120.00,4.00);
(1000,1);
(2000,2);
(3000,3);
(4000,4);
arc(5000,6000,0.00,0.00,s,0.00,0.00,0,none,false);
arc(6200,7200,0.00,0.00,s,0.00,0.00,0,none,false);
arc(8000,9000,0.50,0.50,s,0.50,0.50,0,none,false);
arc(8000,9000,0.50,0.50,s,0.50,0.50,1,none,false);
arc(10000,11000,0.50,0.50,s,0.50,0.50,3,none,false);
";
            var doc = new AffParser().Parse(aff);
            var judge = new JudgmentEngine(doc);
            judge.Reset(0.0);

            // 1. At 0.50x slow speed, chart-time windows remain ±25/±50/±100/-120..+100 (NOT shrunk to ±12.5/±50!)
            // Tap 1 @ 1000ms: -130ms (< -120ms) is ignored
            var tooEarly = judge.Update(
                870.0, 1.74, 0.5, false, false,
                new[] { new TouchContactSample(1, groundLane: 1, skyWorldX: ChartWorldCoordinates.LaneToWorldX(1), skyWorldY: 0.1, isNewTouchDown: true) });
            Assert.AreEqual(0, tooEarly.Stats.LostCount);
            Assert.AreEqual(0, tooEarly.ConsumedTapIndices.Count);

            // Tap 1 @ 1000ms: -110ms (-120..-101ms) triggers Early Lost silently at 0.50x
            var earlyLost = judge.Update(
                890.0, 1.78, 0.5, false, false,
                new[] { new TouchContactSample(2, groundLane: 1, skyWorldX: ChartWorldCoordinates.LaneToWorldX(1), skyWorldY: 0.1, isNewTouchDown: true) });
            Assert.AreEqual(1, earlyLost.Stats.LostCount);
            Assert.AreEqual(0, earlyLost.Stats.Combo);
            Assert.AreEqual(0, earlyLost.SoundTriggers.Count);
            CollectionAssert.Contains(earlyLost.ConsumedTapIndices, 0);

            // Tap 2 @ 2000ms at 0.50x: -20ms chart time is STILL Shiny Pure (not Pure Early!)
            var slowShiny = judge.Update(
                1980.0, 3.96, 0.5, false, false,
                new[] { new TouchContactSample(3, groundLane: 2, skyWorldX: ChartWorldCoordinates.LaneToWorldX(2), skyWorldY: 0.1, isNewTouchDown: true) });
            Assert.AreEqual(1, slowShiny.Stats.ShinyPureCount);
            Assert.AreEqual(1, slowShiny.Stats.Combo);

            // Tap 3 @ 3000ms at 2.00x fast speed: -150ms chart time is IGNORED (does not falsely hit at 2.00x!)
            var fastTooEarly = judge.Update(
                2850.0, 1.425, 2.0, false, false,
                new[] { new TouchContactSample(4, groundLane: 3, skyWorldX: ChartWorldCoordinates.LaneToWorldX(3), skyWorldY: 0.1, isNewTouchDown: true) });
            CollectionAssert.DoesNotContain(fastTooEarly.ConsumedTapIndices, 2);

            // Tap 3 @ 3000ms at 2.00x: -40ms -> Pure Early
            var fastPureEarly = judge.Update(
                2960.0, 1.48, 2.0, false, false,
                new[] { new TouchContactSample(5, groundLane: 3, skyWorldX: ChartWorldCoordinates.LaneToWorldX(3), skyWorldY: 0.1, isNewTouchDown: true) });
            Assert.AreEqual(1, fastPureEarly.Stats.PureEarlyCount);
            Assert.AreEqual(2, fastPureEarly.Stats.Combo);

            // Tap 4 @ 4000ms: expires overdue at > +100ms chart time (exact Arc-mobile 0x10073ba68)
            var stillAlive = judge.Update(4095.0, 4.095, 1.0, false, false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(1, stillAlive.Stats.LostCount);
            var overdueLost = judge.Update(4105.0, 4.105, 1.0, false, false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(2, overdueLost.Stats.LostCount);
            CollectionAssert.Contains(overdueLost.ConsumedTapIndices, 3);

            // 2. Low Arc Y-clamping (touchY = 0.0 clamped to 1.0 catches y = 0.0 arc @ worldY = 1.0)
            //    + Mid-arc lift triggers lockout -> immediate re-grab turns RedConflict!
            double leftArcWx = ChartWorldCoordinates.ArcXToWorld(0.0);
            var arcGrab = judge.Update(
                5100.0, 5.10, 1.0, false, false,
                new[] { new TouchContactSample(10, groundLane: 1, skyWorldX: leftArcWx, skyWorldY: -0.5, isNewTouchDown: true) });
            Assert.AreEqual(ArcTrackingVisualState.Active, arcGrab.ArcVisualStates[0]);

            // Lift finger 10 mid-arc at 5300ms
            judge.Update(5300.0, 5.30, 1.0, false, false, Array.Empty<TouchContactSample>());
            // Immediately re-grab with finger 11 at 5400ms (within min(4*250, 1000) = 1000ms lockout) -> RedConflict!
            var regrabMidArc = judge.Update(
                5400.0, 5.40, 1.0, false, false,
                new[] { new TouchContactSample(11, groundLane: 1, skyWorldX: leftArcWx, skyWorldY: 1.0, isNewTouchDown: true) });
            Assert.AreEqual(ArcTrackingVisualState.RedConflict, regrabMidArc.ArcVisualStates[0]);

            // 3. After Arc 0 ends (> 6000ms, no successor), LogicColor lockout resets -> Arc 1 @ 6200ms grabs cleanly!
            judge.Update(6050.0, 6.05, 1.0, false, false, Array.Empty<TouchContactSample>());
            var nextArcGrab = judge.Update(
                6250.0, 6.25, 1.0, false, false,
                new[] { new TouchContactSample(12, groundLane: 1, skyWorldX: leftArcWx, skyWorldY: 1.0, isNewTouchDown: true) });
            Assert.AreEqual(ArcTrackingVisualState.Active, nextArcGrab.ArcVisualStates[1]);
            judge.Update(7250.0, 7.25, 1.0, false, false, Array.Empty<TouchContactSample>());

            // 4. Cross-Arc Unlock: Blue (arc 2) and Red (arc 3) overlap at (0.5, 0.5) (dist < 2.00) ->
            //    ONE single finger holds BOTH without RedConflict!
            double midWx = ChartWorldCoordinates.ArcXToWorld(0.5);
            double midWy = ChartWorldCoordinates.ArcYToWorld(0.5);
            var crossHold = judge.Update(
                8100.0, 8.10, 1.0, false, false,
                new[] { new TouchContactSample(20, groundLane: null, skyWorldX: midWx, skyWorldY: midWy, isNewTouchDown: true) });
            Assert.AreEqual(ArcTrackingVisualState.Active, crossHold.ArcVisualStates[2]);
            Assert.AreEqual(ArcTrackingVisualState.Active, crossHold.ArcVisualStates[3]);

            // 5. Gray Arc (color 3, arc 4) never locks or turns red even when touched with already-used finger
            var grayHold = judge.Update(
                10100.0, 10.10, 1.0, false, false,
                new[] { new TouchContactSample(20, groundLane: null, skyWorldX: midWx, skyWorldY: midWy, isNewTouchDown: false) });
            Assert.AreEqual(ArcTrackingVisualState.Active, grayHold.ArcVisualStates[4]);
        }

        [Test]
        public void HoldArcAndSlamHeadHitSounds_MatchAffdataEditBehavior()
        {
            const string aff = @"AudioOffset:0
-
timing(0,120.00,4.00);
hold(1000,2000,1);
arc(3000,4000,0.00,0.50,s,1.00,1.00,0,none,false);
arc(4000,4000,0.50,1.00,s,1.00,1.00,0,none,false);
";
            var doc = new AffParser().Parse(aff);
            var judge = new JudgmentEngine(doc);
            judge.Reset(0.0);

            // Hold head at 1000ms -> plays TapSound ONCE
            var hHead = judge.Update(1000.0, 1.0, 1.0, isAutoPlay: true, judgmentSuspended: false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(1, hHead.SoundTriggers.Count);
            Assert.AreEqual(JudgedSoundTrigger.Tap, hHead.SoundTriggers[0]);

            // Hold mid ticks at 1250ms & 1500ms -> combo ticks up, strictly silent
            var hMid = judge.Update(1500.0, 1.5, 1.0, isAutoPlay: true, judgmentSuspended: false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(0, hMid.SoundTriggers.Count);
            Assert.GreaterOrEqual(hMid.Stats.Combo, 2);

            // Solid Arc head just after 3000ms -> plays ArcSound (SkyTap) ONCE
            var aHead = judge.Update(3010.0, 3.01, 1.0, isAutoPlay: true, judgmentSuspended: false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(1, aHead.SoundTriggers.Count);
            Assert.AreEqual(JudgedSoundTrigger.SkyTap, aHead.SoundTriggers[0]);

            // Solid Arc mid ticks at 3500ms -> strictly silent
            var aMid = judge.Update(3500.0, 3.50, 1.0, isAutoPlay: true, judgmentSuspended: false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(0, aMid.SoundTriggers.Count);

            // Zero-length Slam Arc at 4000ms -> plays ArcSound AND emits InstantArcContacts pulse
            var slam = judge.Update(4005.0, 4.005, 1.0, isAutoPlay: true, judgmentSuspended: false, Array.Empty<TouchContactSample>());
            Assert.AreEqual(1, slam.SoundTriggers.Count);
            Assert.AreEqual(JudgedSoundTrigger.SkyTap, slam.SoundTriggers[0]);
            Assert.AreEqual(1, slam.InstantArcContacts.Count);
            Assert.AreEqual(0, slam.InstantArcContacts[0].ColorId);
        }

        [Test]
        public void ArcEasing_MatchesAffdataCoreArcCurve()
        {
            foreach (ArcEasing easing in Enum.GetValues(typeof(ArcEasing)))
            {
                var curveType = easing.ToAffdataCurveType();
                for (int step = 0; step <= 10; step++)
                {
                    float t = step / 10f;
                    var (x, y) = easing.Interpolate(0.1, 0.9, 0.2, 0.8, t);
                    float refX = ArcCurve.X(0.1f, 0.9f, t, curveType);
                    float refY = ArcCurve.Y(0.2f, 0.8f, t, curveType);
                    Assert.AreEqual(refX, (float)x, 1e-5f, $"Mismatch X for {easing} at t={t}");
                    Assert.AreEqual(refY, (float)y, 1e-5f, $"Mismatch Y for {easing} at t={t}");
                }
            }
        }

        [Test]
        public void BaseBpmNormalization_MatchesAffdataEditScrollSpeed()
        {
            string aff = "AudioOffset:0\n-\ntiming(0,212.00,4.00);\ntiming(10000,106.00,4.00);\n(1000,1);\n";
            var doc = new AffParser().Parse(aff);
            var engine = new ChartTimingEngine(doc);

            // BaseBpm resolves to first positive timing BPM (212.0)
            Assert.AreEqual(212.0, engine.BaseBpm, 1e-6);

            var speed = new PlaybackSpeedConfig(100, baseScrollSpeed: 4.5);
            // At BPM == BaseBpm (212), speed 4.5 equals 4.5 * 30 = 135 world units/sec (NOT 212/100 * 135 = 286.2!)
            Assert.AreEqual(135.0, engine.WorldUnitsPerSecondAt(500.0, speed), 1e-6);
            Assert.AreEqual(135.0, engine.WorldForwardDistance(1000.0, 0.0, speed), 1e-6);
            // At half BPM (106), world speed halves to 67.5 world units/sec
            Assert.AreEqual(67.5, engine.WorldUnitsPerSecondAt(10500.0, speed), 1e-6);
        }
    }
}
