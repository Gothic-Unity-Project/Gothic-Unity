using System;
using Gothic.VR.Models;
using Gothic.VR.Services;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.VR
{
    /// <summary>
    /// Who sets the VR hero's speeds instead of his land speeds (VRHeroSpeedService.HeroSpeedOverride): every source
    /// has a place in the priority list, and water goes before a transformation whatever was set first.
    /// </summary>
    public class VRHeroSpeedServiceTest
    {
        [Test]
        public void EverySourceCanSetTheSpeeds()
        {
            foreach (VrHeroSpeedSource source in Enum.GetValues(typeof(VrHeroSpeedSource)))
            {
                var service = new VRHeroSpeedService();
                service.SetHeroSpeedOverride(VrHeroSpeedOverride.Fixed(source, 1f, 2f));

                Assert.AreEqual(source, service.HeroSpeedOverride?.Source, $"{source} has no place in the priority.");
            }
        }

        [Test]
        public void WaterGoesBeforeATransformation()
        {
            var service = new VRHeroSpeedService();
            service.SetHeroSpeedOverride(VrHeroSpeedOverride.Fixed(VrHeroSpeedSource.Transformation, 4.6f, 6.9f));
            service.SetHeroSpeedOverride(VrHeroSpeedOverride.ShareOfWalk(VrHeroSpeedSource.Water, 0.5f));
            Assert.AreEqual(VrHeroSpeedSource.Water, service.HeroSpeedOverride?.Source);

            service.ClearHeroSpeedOverride(VrHeroSpeedSource.Water);
            Assert.AreEqual(VrHeroSpeedSource.Transformation, service.HeroSpeedOverride?.Source);

            service.ClearHeroSpeedOverride(VrHeroSpeedSource.Transformation);
            Assert.IsNull(service.HeroSpeedOverride);
        }
    }
}
