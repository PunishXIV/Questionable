using System.Collections.Generic;
using Questionable.Model.Common.Converter;
namespace Questionable.Model.Questing.Converter;

internal sealed class ExtendedClassJobConverter() : EnumConverter<EExtendedClassJob>(Values)
{
    private static readonly Dictionary<EExtendedClassJob, string> Values = new()
    {
        // EnumConverter fills in the names that match the enum.
        { EExtendedClassJob.None, "None" },
        { EExtendedClassJob.WhiteMage, "White Mage" },
        { EExtendedClassJob.BlackMage, "Black Mage" },
        { EExtendedClassJob.DarkKnight, "Dark Knight" },
        { EExtendedClassJob.RedMage, "Red Mage" },
        { EExtendedClassJob.BlueMage, "Blue Mage" },
    };
}
