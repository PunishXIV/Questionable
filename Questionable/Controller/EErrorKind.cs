using System.Text.RegularExpressions;

namespace Questionable.Controller;

internal enum EErrorKind
{
    Path,
    MappingTheRealm,
    Death,
    Step,
    Other,
    Artisan,
    AutoDuty,
    Feesh,
    GatherChill,
    Knightshopper,
    Vnavmesh,
}

internal static class ErrorKinds
{
    // Failures another plugin reports start with its name; QST's own checks must not, or they leave the "step" zips.
    private static readonly (string Prefix, EErrorKind Kind)[] Plugins =
    [
        ("MappingTheRealm", EErrorKind.MappingTheRealm),
        ("Artisan", EErrorKind.Artisan),
        ("AutoDuty", EErrorKind.AutoDuty),
        ("Feesh", EErrorKind.Feesh),
        ("Gather & Chill", EErrorKind.GatherChill),
        ("Knightshopper", EErrorKind.Knightshopper),
    ];

    internal const float VnavShort = 3.5f;

    // MappingTheRealm starts many failures with a vnavmesh stop at its move target; only a stop short of it is vnavmesh's.
    internal static EErrorKind FromMessage(string message) =>
        message.StartsWith("vnavmesh", StringComparison.Ordinal) || VnavStop(message) >= VnavShort ? EErrorKind.Vnavmesh :
        Plugins.FirstOrDefault(x => message.StartsWith(x.Prefix, StringComparison.Ordinal)) is { Prefix: not null } plugin
            ? plugin.Kind
            : EErrorKind.Step;

    internal static float? VnavStop(string message)
    {
        Match match = Regex.Match(message, @"vnavmesh stopped following the path at <[^>]*>, (\d+(?:[.,]\d+)?) yalms from the");
        return match.Success &&
               float.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float distance)
            ? distance
            : null;
    }
}
