using UnitsNet;

namespace Examples.ConversionsDemo;

/// <summary>Example consumer of UnitsNet.</summary>
public static class Conversions
{
    /// <summary>Converts a signed distance from metres to centimetres.</summary>
    /// <remarks>
    /// <code>
    /// 0 -- MetresToCentimetres() --> 0.0
    /// 1 -- MetresToCentimetres() --> 100.0
    /// -3 -- MetresToCentimetres() --> -300.0
    /// </code>
    /// </remarks>
    public static double MetresToCentimetres(int metres) => Length.FromMeters(metres).Centimeters;

    /// <summary>Converts a signed distance from kilometres to metres.</summary>
    /// <remarks>
    /// <code>
    /// 0 -- KilometresToMetres() --> 0.0
    /// 7 -- KilometresToMetres() --> 7000.0
    /// -2 -- KilometresToMetres() --> -2000.0
    /// </code>
    /// </remarks>
    public static double KilometresToMetres(int kilometres) => Length.FromKilometers(kilometres).Meters;

    /// <summary>Converts a signed duration from hours to minutes.</summary>
    /// <remarks>
    /// <code>
    /// 0 -- HoursToMinutes() --> 0.0
    /// -5 -- HoursToMinutes() --> -300.0
    /// </code>
    /// </remarks>
    public static double HoursToMinutes(int hours) => Duration.FromHours(hours).Minutes;
}
