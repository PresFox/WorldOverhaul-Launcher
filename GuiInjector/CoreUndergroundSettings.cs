using System.Globalization;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private static IEnumerable<CurrentField> CoreUndergroundFields()
    {
        bool Distance(string value, bool positive) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && double.IsFinite(number) && (positive ? number > 0 : number >= 0);

        return new[]
        {
            new CurrentField("UndergroundProfileCell", "Underground sampling grid (m)",
                Accept: value => Distance(value, true), DefaultValue: "1.0",
                Help: "Spacing between measurements of a building's underground shape. Smaller cells capture finer details but require more measurements."),
            new CurrentField("UndergroundCap", "Sampling height above building base (m)",
                Accept: value => Distance(value, false), DefaultValue: "0.5",
                Help: "Height above the building's base where downward measurements start when finding its underground shape."),
            new CurrentField("UndergroundTolerance", "Minimum depth before digging (m)",
                Accept: value => Distance(value, false), DefaultValue: "0.5",
                Help: "A sampled cell is dug only when its top surface lies more than this distance below the building's base."),
            new CurrentField("UndergroundWaterMargin", "Clearance above water level (m)",
                Accept: value => Distance(value, false), DefaultValue: "0.3",
                Help: "Rejects building placement if the planned pit floor would come closer than this distance to the water level."),
            new CurrentField("UndergroundDigSteps", "Excavation stages",
                Accept: value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int steps) && steps > 0,
                DefaultValue: "5", Help: "Number of steps in which the pit deepens during groundworks."),
            new CurrentField("UndergroundEdge", "Pit edge",
                Choices: ["tight", "clear"], Accept: value => value is "tight" or "clear",
                DefaultValue: "tight", SelectOnly: true,
                Help: "Tight keeps the pit inside the underground model's outline. Clear removes all ground inside the model, making the pit about 10 m wider.")
        };
    }
}
