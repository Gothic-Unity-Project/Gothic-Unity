using Gothic.Core.Domain.Vm;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Vm
{
    /// <summary>
    /// The theme name the zone music hook gets: The Chronicles Of Myrtana's scripts check its first part ("VIL_",
    /// "SWP_") - the zone's last part, like KmLib picks the zone's music.
    /// </summary>
    public class ZoneMusicThemeNameTest
    {
        [Test]
        public void ToThemeName_TakesTheZonesLastPart()
        {
            Assert.AreEqual("VIL_DAY_STD", VmEngineCallDomain.ToThemeName("SILBACH_VIL", true));
            Assert.AreEqual("CIT_NGT_STD", VmEngineCallDomain.ToThemeName("ARCHOLOS_CIT", false));
            Assert.AreEqual("DEF_DAY_STD", VmEngineCallDomain.ToThemeName("DEFAULT_DEF", true));
        }

        [Test]
        public void ToThemeName_WithoutUnderscoreIsTheWholeName()
        {
            Assert.AreEqual("SWP_DAY_STD", VmEngineCallDomain.ToThemeName("swp", true));
        }
    }
}
