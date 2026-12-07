using SpaceAutomationSandbox.Construction;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Thrust with a load (#207): the holds filled to a share of their capacity.</summary>
public sealed class LoadedThrustTests
{
    [Fact]
    public void A_fuller_hold_weighs_more_and_accelerates_less()
    {
        var s = TestData.StarterShip().ComputeStats(TestData.Catalog());
        Assert.True(s.CargoCapacityKg > 0 && s.TotalThrustN > 0);
        Assert.Equal(s.TotalMassKg, s.LoadedMassKg(0));
        Assert.Equal(s.MaxAccelerationMps2, s.AccelerationMps2(s.TotalThrustN, 0), 9);
        Assert.Equal(s.TotalMassKg + s.CargoCapacityKg / 2, s.LoadedMassKg(0.5), 6);
        Assert.Equal(s.TotalThrustN / (s.TotalMassKg + s.CargoCapacityKg), s.AccelerationMps2(s.TotalThrustN, 1), 9);
        Assert.Equal(s.LoadedMassKg(1), s.LoadedMassKg(3)); // never more than full
        var last = double.MaxValue;
        foreach (var load in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            var a = s.AccelerationMps2(s.TotalThrustN, load);
            Assert.True(a < last);
            last = a;
        }
        Assert.True(last > SectorState.SurfaceGravityMps2(BodyKind.Planet)); // the starter ship lifts off from Home fully loaded
    }
}
