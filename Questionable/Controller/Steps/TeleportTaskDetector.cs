using Questionable.Controller.Steps.Movement;

namespace Questionable.Controller.Steps;

internal static class TeleportTaskDetector
{
    public static ITask? GetUpcoming(ITaskExecutor? current, ITask? next, uint territoryId) =>
        current == null && next is Travel.Task travel && travel.TerritoryId != territoryId ? next : null;
}
