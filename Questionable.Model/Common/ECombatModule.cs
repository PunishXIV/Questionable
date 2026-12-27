using System.Text.Json.Serialization;
using Questionable.Model.Common.Converter;

namespace Questionable.Model.Common;

[JsonConverter(typeof(CombatModuleConverter))]
public enum ECombatModule
{
    None,
    BossMod,
    WrathCombo,
    // 3 was Rotation Solver Reborn and is still in old settings; don't reuse it.
}

public sealed class CombatModuleConverter() : EnumConverter<ECombatModule>();