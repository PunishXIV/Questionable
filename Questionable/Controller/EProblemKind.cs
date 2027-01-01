namespace Questionable.Controller;

// Sent to the report Worker by name, except PlayerStopped; keep in step with ApiName.
internal enum EProblemKind
{
    Stuck,
    Deaths,
    QuestBattle,
    MissingPath,
    PlayerStopped,
    WrongTarget,
    Other,
}
