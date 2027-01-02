using Colors.Domain.Entities.Production;

namespace Colors.UnitTests.Production;

/// <summary>A preset on the machine (specification section 19.80).</summary>
public class ExtruderSetupTests
{
    private static ExtruderPreset Preset() => new()
    {
        Id = 3, Name = "Standard", Pressure = 120m, AverageHeat = 185.5m, Speed = 42m, TensionSpeed = 18m,
    };

    [Fact]
    public void Keeps_the_figures_it_was_set_with_when_the_preset_is_corrected()
    {
        var preset = Preset();
        var setup = new ExtruderSetup();
        setup.Use(preset);
        Assert.True(setup.Runs(preset));

        preset.Name = "Everyday";
        Assert.True(setup.Runs(preset));

        preset.TensionSpeed = 19m;
        Assert.False(setup.Runs(preset));
        Assert.Equal(18m, setup.TensionSpeed);
    }
}
