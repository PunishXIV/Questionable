using System.Collections.ObjectModel;
namespace Questionable.Data;

[SuppressMessage("Performance", "CA1822")]
[RegisterSingleton]
internal sealed class AlliedSocietyData
{
    public ReadOnlyDictionary<ushort, AlliedSocietyMount> Mounts { get; } =
        new Dictionary<ushort, AlliedSocietyMount>
        {
            { 23, new([1008327, 1005848, 1005860, 1005581], EAetheryteLocation.SouthernThanalanLittleAlaMhigo) }, // Amalj'aa
            { 24, new([1008334, 1008332], EAetheryteLocation.EastShroudHawthorneHut) }, // Sylphs
            { 66, new([1016093, 1016087], EAetheryteLocation.SeaOfCloudsOkZundu) }, // Vanu Vanu
            { 79, new([1017031, 1016837, 1016838], EAetheryteLocation.DravanianForelandsAnyxTrine) }, // Vath
            { 88, new([1017470, 1017432], EAetheryteLocation.ChurningMistsZenith) }, // Moogles
            { 89, new([1017322], EAetheryteLocation.ChurningMistsZenith) }, // Moogles
            { 137, new([1024218], EAetheryteLocation.RubySeaTamamizu) }, // Kojin
            { 147, new([1024777, 1024912], EAetheryteLocation.FringesPeeringStones) }, // Ananta (marid)
            { 149, new([1024775, 1024900], EAetheryteLocation.FringesPeeringStones) }, // Ananta (griffin)
            { 165, new([1025610, 1025707], EAetheryteLocation.AzimSteppeDhoroIloh) }, // Namazu
            { 210, new([1031811], EAetheryteLocation.IlMhegLydhaLran) }, // Pixies
            { 221, new([1032663], EAetheryteLocation.RaktikaFanow) }, // Qitari
            { 227, new([1033715], EAetheryteLocation.LakelandOstallImperative) }, // Dwarves
            { 296, new([1042302], EAetheryteLocation.ThavnairYedlihmad) }, // Arkasodara
            { 307, new([1044060, 1044072, 1044066], EAetheryteLocation.UltimaThuleBaseOmicron) }, // Omicrons
            { 309, new([1044408, 1044403], EAetheryteLocation.MareLamentorumBestwaysBurrow) }, // Loporrits
            { 369, new([1051798], EAetheryteLocation.KozamaukaDockPoga) }, // Pelupelu
            { 391, new([1052562], EAetheryteLocation.YakTelMamook) }, // Mamool Ja
            { 447, new([1058442], EAetheryteLocation.CentralShroudBentbranchMeadows) }, // Starlight sleigh (5465)
        }.AsReadOnly();
    // Sylph 1257 has always been left out; Ixal 1569 Deliverance isn't a normal daily.
    private static readonly ushort[] NotBatched = [1257, 1569];

    public EAlliedSociety GetCommonTurnIn(IQuestInfo? info) =>
        info is QuestInfo { IsRepeatable: true, AlliedSociety: not EAlliedSociety.None, QuestId: QuestId id } quest &&
        !NotBatched.Contains(id.Value)
            ? quest.AlliedSociety
            : EAlliedSociety.None;

    public void GetCommonNpcs(EAlliedSociety alliedSociety, out uint[] normalNpcs, out uint[] mountNpcs)
    {
        if (alliedSociety == EAlliedSociety.Ixal)
        {
            normalNpcs = [1008945, 1009218, 1009217, 1009219, 1009220, 1009221];
            mountNpcs = [];
        }
        else if (alliedSociety == EAlliedSociety.VanuVanu)
        {
            normalNpcs = [1016088, 1016091, 1016092];
            mountNpcs = [1016093];
        }
        else if (alliedSociety == EAlliedSociety.Vath)
        {
            normalNpcs = [];
            mountNpcs = [1017031];
        }
        else if (alliedSociety == EAlliedSociety.Moogles)
        {
            normalNpcs = [];
            mountNpcs = [1017322, 1017470, 1017471];
        }
        else
        {
            normalNpcs = [];
            mountNpcs = [];
        }
    }
}
