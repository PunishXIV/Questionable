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
    // A message starting with a plugin's name counts as that plugin's failure.
    private static readonly (string Prefix, EErrorKind Kind)[] Plugins =
    [
        ("MappingTheRealm", EErrorKind.MappingTheRealm),
        ("Artisan", EErrorKind.Artisan),
        ("AutoDuty", EErrorKind.AutoDuty),
        ("Feesh", EErrorKind.Feesh),
        ("Gather & Chill", EErrorKind.GatherChill),
        ("Knightshopper", EErrorKind.Knightshopper),
    ];

    internal static EErrorKind Of(Exception e) => e is TaskException { Kind: { } kind } ? kind : FromMessage(e.Message);

    internal static EErrorKind FromMessage(string message) =>
        message.StartsWith("vnavmesh", StringComparison.Ordinal) ||
        message.Contains("loop occurred during the pathfind", StringComparison.Ordinal) ? EErrorKind.Vnavmesh :
        Plugins.FirstOrDefault(x => message.StartsWith(x.Prefix, StringComparison.Ordinal)) is { Prefix: not null } plugin
            ? plugin.Kind
            : EErrorKind.Step;
}
