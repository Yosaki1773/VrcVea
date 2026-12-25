using Affdata.Core.Chart;
using Affdata.Core.Geometry;
using NUnit.Framework;
using UnityEngine;

namespace ArcPractice.Tests
{
    public sealed class AffdataCoreSmokeTests
    {
        [Test]
        public void Coordinates_MatchOriginalOneHundredthScale()
        {
            Assert.AreEqual(4.25f, ArcCoordinates.LaneWidth, 1e-5f);
            Assert.AreEqual(1.0f, ArcCoordinates.ArcY0, 1e-5f);
            Assert.AreEqual(5.5f, ArcCoordinates.ArcY1, 1e-5f);
            Assert.AreEqual(0f, ArcCoordinates.ArcXToWorld(0.5f), 1e-5f);
            Assert.AreEqual(1.0f, ArcCoordinates.ArcYToWorld(0f), 1e-5f);
            Assert.AreEqual(5.5f, ArcCoordinates.ArcYToWorld(1f), 1e-5f);
        }

        [Test]
        public void ArcColors_HasFourDefaultEntriesAndFallback()
        {
            Assert.AreEqual(4, ArcColors.NormalHigh.Count);
            Assert.AreEqual(4, ArcColors.NormalLow.Count);
            var (high, low) = ArcColors.GetColor(ArcColors.GreenId, ArcColors.NormalHigh, ArcColors.NormalLow);
            Assert.AreNotEqual(Color.black, high);
            Assert.AreNotEqual(Color.black, low);
        }
    }
}
