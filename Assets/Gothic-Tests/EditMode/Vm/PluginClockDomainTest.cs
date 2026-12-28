using Gothic.Core.Domain.Vm;
using NUnit.Framework;

namespace Gothic.Tests.EditMode.Vm
{
    /// <summary>
    /// New Balance's clock: its two script functions in turn, each once a second, stopped when they keep failing.
    /// </summary>
    public class PluginClockDomainTest
    {
        [Test]
        public void NextFunction_AlternatesStartingWithTheCycle()
        {
            var clock = new PluginClockDomain();

            Assert.AreEqual(PluginClockDomain.CycleFunction, clock.NextFunction());
            Assert.AreEqual(PluginClockDomain.GetTimeFunction, clock.NextFunction());
            Assert.AreEqual(PluginClockDomain.CycleFunction, clock.NextFunction());
        }

        [Test]
        public void GetDelay_IsShortUntilThePrologueStarted()
        {
            Assert.AreEqual(0.016f, PluginClockDomain.GetDelay(0));
            Assert.AreEqual(0.5f, PluginClockDomain.GetDelay(1));
        }

        [Test]
        public void IsStopped_OnlyAfterFailuresInARow()
        {
            var clock = new PluginClockDomain();

            for (var i = 0; i < 4; i++)
                clock.ReportResult(false);
            clock.ReportResult(true);
            for (var i = 0; i < 4; i++)
                clock.ReportResult(false);
            Assert.IsFalse(clock.IsStopped);

            clock.ReportResult(false);
            Assert.IsTrue(clock.IsStopped);
        }
    }
}
