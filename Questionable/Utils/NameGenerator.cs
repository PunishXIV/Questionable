using System.Reflection;
using System.Security.Cryptography;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;

namespace Questionable.Utils;

internal static class NameGenerator
{
    private static readonly List<PropertyInfo> FemaleFirstNames = (from p in typeof(CharaMakeName).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                                                                   where p.Name.EndsWith("Female", StringComparison.Ordinal) && !p.Name.Contains("MiqoteSun", StringComparison.Ordinal) && !p.Name.Contains("Lalafell", StringComparison.Ordinal) && !p.Name.Contains("SeaWolf", StringComparison.Ordinal) && !p.Name.Contains("Viera", StringComparison.Ordinal)
                                                                   select p).ToList();

    private static readonly List<PropertyInfo> MaleFirstNames = (from p in typeof(CharaMakeName).GetProperties(BindingFlags.Instance | BindingFlags.Public)
                                                                 where p.Name.EndsWith("Male", StringComparison.Ordinal) && !p.Name.EndsWith("Female", StringComparison.Ordinal) && !p.Name.Contains("Miqote", StringComparison.Ordinal) && !p.Name.Contains("Lalafell", StringComparison.Ordinal) && !p.Name.Contains("SeaWolf", StringComparison.Ordinal) && !p.Name.Contains("Viera", StringComparison.Ordinal)
                                                                 select p).ToList();

    private static string? _firstName;
    private static DateTime _firstNameUpdated = DateTime.MinValue;
    internal static string GenerateFirstName(bool fast = false)
    {
        if (_firstName == null || (DateTime.Now - _firstNameUpdated).TotalMilliseconds > (fast ? 50 : 500))
        {
            _firstName = RandomNumberGenerator.GetInt32(2) == 0 ? GetMasculineName() : GetFeminineName();
            _firstNameUpdated = DateTime.Now;
        }
        return _firstName;
    }

    internal static string GetFeminineName()
    {
        ExcelSheet<CharaMakeName> nameSheet = Svc.Data.GetExcelSheet<CharaMakeName>();
        int rowCount = nameSheet.Count;
        PropertyInfo nameColumn = FemaleFirstNames[RandomNumberGenerator.GetInt32(FemaleFirstNames.Count)];
        string firstName = "";
        do
        {
            if (nameColumn.GetValue(nameSheet.GetRow((uint)RandomNumberGenerator.GetInt32(rowCount))) is ReadOnlySeString value)
                firstName = value.ExtractText();
        }
        while (string.IsNullOrEmpty(firstName) || string.Equals(firstName, "Ilcum", StringComparison.Ordinal));
        return firstName;
    }

    internal static string GetMasculineName()
    {
        ExcelSheet<CharaMakeName> nameSheet = Svc.Data.GetExcelSheet<CharaMakeName>();
        int rowCount = nameSheet.Count;
        PropertyInfo nameColumn = MaleFirstNames[RandomNumberGenerator.GetInt32(MaleFirstNames.Count)];
        string firstName = "";
        do
        {
            if (nameColumn.GetValue(nameSheet.GetRow((uint)RandomNumberGenerator.GetInt32(rowCount))) is ReadOnlySeString value)
                firstName = value.ExtractText();
        }
        while (string.IsNullOrEmpty(firstName));
        return firstName;
    }
}
