// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu

using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace Questionable.External;

// Idea from WahTools (NpcSpot).
[SuppressMessage("Security", "CA5394")]
internal static class StandingSpot
{
    public const float LookRange = 15f;
    // MappingTheRealm's floor can be up to 0.9 above the ground the player ends up on.
    public const float Reach = 1f;
    public const float FloorSearch = 0.5f;
    public const float Farthest = 4.5f;
    public const float Nearest = 1.5f;
    public const float Room = 1.5f;
    private const float CutOff = 1f;
    private const float LongestWalk = 25f;
    private const float MaxStep = 2f;
    // The game refuses to talk from more than 2 above, and the landing can end higher than the spot (1619).
    private const float MaxAbove = 1f;
    private const float MaxGap = 0.3f;
    private const float EyeHeight = 1.5f;
    private const int Looks = 40;
    private const int AgainMs = 250;

    public static async Task Walk(Func<Task> approach, Func<IEnumerable<Vector3>> look, Func<Vector3, Task<float?>> walkTo,
        Func<Vector3, Task> stand, CancellationToken token)
    {
        List<Vector3> cutOff = [];
        Task? route = null;
        while (true)
        {
            bool arrived = route is { IsCompleted: true };
            if (arrived)
                await route!.ConfigureAwait(true);

            foreach (Vector3 spot in look().Where(spot => cutOff.TrueForAll(other => Vector3.Distance(other, spot) > CutOff)))
            {
                // With false, the look reads the object table off the game thread.
                float? walk = await walkTo(spot).ConfigureAwait(true);
                token.ThrowIfCancellationRequested();
                if (walk == null)
                {
                    cutOff.Add(spot);
                    continue;
                }

                // Close by, but still behind a wall or on another floor.
                if (walk > LongestWalk)
                    break;

                await stand(spot).ConfigureAwait(true);
                return;
            }

            if (arrived)
                return;

            route ??= approach();
            await Task.Delay(AgainMs, token).ConfigureAwait(true);
        }
    }

    public static Vector3[] Around(Vector3 npc, Vector3 player, IReadOnlyCollection<Vector3> others, Func<Vector3, Vector3?> floor,
        Func<Vector3, bool> sees, Func<Vector3, bool> isLevel, float farthest = Farthest, Random? random = null)
    {
        random ??= Random.Shared;
        float side = MathF.Atan2(player.X - npc.X, player.Z - npc.Z);
        List<Vector3> spots = [];
        for (int look = 0; look < Looks; look++)
        {
            float spread = MathF.PI * MathF.Min(1f, 0.4f + ((float)look / Looks));
            (float sin, float cos) = MathF.SinCos(side + (spread * ((random.NextSingle() * 2f) - 1f)));
            float away = Nearest + (random.NextSingle() * (farthest - Nearest));
            if (floor(npc + new Vector3(sin * away, MaxStep, cos * away)) is { } spot && IsNearLevel(npc, spot)
                && Vector3.Distance(spot, npc) >= Nearest && Vector3.Distance(spot, npc) <= farthest && sees(spot))
            {
                spots.Add(spot);
            }
        }

        return [.. spots.OrderByDescending(isLevel).ThenByDescending(spot => others.Select(other => Vector3.Distance(other, spot)).Append(Room).Min())];
    }

    public static Vector3[] Others(IEnumerable<IGameObject> objects, Vector3 player) =>
        [.. objects.Where(thing => thing is IPlayerCharacter || thing.ObjectKind == ObjectKind.EventNpc).Select(thing => thing.Position).Where(at => at != player)];

    public static bool InReach(Vector3 npc, Vector3 player, float farthest = Farthest) =>
        Vector3.Distance(npc, player) <= farthest + 1f && IsNearLevel(npc, player) && Sees(player, npc);

    internal static bool IsNearLevel(Vector3 npc, Vector3 spot) => spot.Y - npc.Y is >= -MaxStep and <= MaxAbove;

    // MappingTheRealm drops a landing that ends more than 0.5 below the floor it knows.
    public static bool IsLevel(Vector3 spot) =>
        BGCollisionModule.RaycastMaterialFilter(spot + (Vector3.UnitY * EyeHeight), -Vector3.UnitY, out RaycastHit hit, EyeHeight + MaxStep) &&
        MathF.Abs(hit.Point.Y - spot.Y) <= MaxGap;

    public static bool Sees(Vector3 from, Vector3 to)
    {
        Vector3 line = to - from;
        return !BGCollisionModule.RaycastMaterialFilter(from + (Vector3.UnitY * EyeHeight), Vector3.Normalize(line), out _, line.Length());
    }
}
