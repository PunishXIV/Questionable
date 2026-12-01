using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace Questionable.Data;

internal static class JobExtensions
{
    // SelectRecipe indexes these by job, so the order must stay CRP to CUL with RowId 0 for missing recipes.
    public static RowRef<Recipe>[] ByCrafter(this RecipeLookup lookup) =>
        [lookup.CRP, lookup.BSM, lookup.ARM, lookup.GSM, lookup.LTW, lookup.WVR, lookup.ALC, lookup.CUL];

    public static unsafe short Level(this Job classJob)
    {
        PlayerState* playerState = PlayerState.Instance();
        int index = classJob.GetData().ExpArrayIndex;
        return playerState != null && index >= 0 && index < playerState->ClassJobLevels.Length
            ? playerState->ClassJobLevels[index]
            : (short)0;
    }

    public static bool IsClass(this Job classJob)
    {
        return classJob is >= Job.GLA and <= Job.THM
                   or Job.ACN
                   or Job.ROG
               || classJob.IsCrafter()
               || classJob.IsGatherer();
    }

    public static bool HasBaseClass(this Job classJob)
    {
        return Enum.GetValues<Job>()
            .Any(x => x.IsClass() && x.AsJob() == classJob);
    }

    public static Job AsJob(this Job classJob)
    {
        return classJob switch
        {
            Job.GLA => Job.PLD,
            Job.MRD => Job.WAR,
            Job.PGL => Job.MNK,
            Job.LNC => Job.DRG,
            Job.ROG => Job.NIN,
            Job.ARC => Job.BRD,
            Job.CNJ => Job.WHM,
            Job.THM => Job.BLM,
            Job.ACN => Job.SMN,
            var _ => classJob
        };
    }

    public static bool IsMelee(this Job classJob)
    {
        return classJob is Job.PGL
            or Job.MNK
            or Job.LNC
            or Job.DRG
            or Job.ROG
            or Job.NIN
            or Job.SAM
            or Job.RPR
            or Job.VPR;
    }

    public static bool IsPhysicalRanged(this Job classJob)
    {
        return classJob is Job.ARC
            or Job.BRD
            or Job.MCH
            or Job.DNC;
    }

    public static bool IsCaster(this Job classJob)
    {
        return classJob is Job.THM
            or Job.BLM
            or Job.ACN
            or Job.SMN
            or Job.RDM
            or Job.BLU
            or Job.PCT;
    }

    public static bool DealsPhysicalDamage(this Job classJob) => classJob.IsTank() || classJob.IsMelee() || classJob.IsPhysicalRanged();

    public static bool DealsMagicDamage(this Job classJob) => classJob.IsHealer() || classJob.IsCaster();

    public static bool IsCrafter(this Job classJob) => classJob.IsDoh();

    public static bool IsGatherer(this Job classJob) => classJob.IsDol();

    // The game's own name in the client language; the sheet writes English names in lower case.
    public static string ToFriendlyString(this Job classJob) =>
        Svc.Data.GetExcelSheet<ClassJob>().GetRowOrDefault((uint)classJob)?.Name.ExtractText() is { Length: > 0 } name
            ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name)
            : classJob.ToString();
}
