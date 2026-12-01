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

    // vnavmesh failures also arrive wrapped in MappingTheRealm's route errors.
    internal static EErrorKind FromMessage(string message) =>
        message.Contains("vnavmesh", StringComparison.Ordinal) ? EErrorKind.Vnavmesh :
        Plugins.FirstOrDefault(x => message.StartsWith(x.Prefix, StringComparison.Ordinal)) is { Prefix: not null } plugin
            ? plugin.Kind
            : EErrorKind.Step;
}
