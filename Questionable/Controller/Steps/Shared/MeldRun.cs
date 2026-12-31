namespace Questionable.Controller.Steps.Shared;

internal sealed class MeldRun(IMeldWindow window, TimeProvider clock)
{
    internal enum EResult { Running, Done, NotOpened, NotOffered, WrongItem, NotCertain, NotMelded }

    private enum EPhase { Open, Pick, Confirm, Close }

    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan BusyTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(20);

    private EPhase _phase;
    private long _phaseStart = clock.GetTimestamp();
    private long? _lastTry;
    private int _leftBefore;

    internal EResult Update()
    {
        TimeSpan elapsed = clock.GetElapsedTime(_phaseStart);
        switch (_phase)
        {
            case EPhase.Open:
                if (window.IsOpen)
                    Next(EPhase.Pick);
                else if (elapsed > BusyTimeout)
                    return Fail(EResult.NotOpened);
                else if (!window.IsBusy && MayTry())
                    window.Open();
                break;

            case EPhase.Pick:
                if (window.Left == 0)
                    Next(EPhase.Close);
                else if (elapsed > StepTimeout)
                    return Fail(EResult.NotOffered);
                else if (window.ConfirmOpen)
                {
                    _leftBefore = window.Left;
                    Next(EPhase.Confirm);
                }
                else if (window.IsLoaded && MayTry())
                    Pick();
                break;

            case EPhase.Confirm:
                if (window.Left < _leftBefore)
                    Next(EPhase.Pick);
                else if (elapsed > StepTimeout)
                    return Fail(EResult.NotMelded);
                else if (window is { ConfirmOpen: true, IsMelding: true } && MayTry())
                {
                    if (!window.GearPicked || !window.MateriaPicked)
                        return Fail(EResult.WrongItem);
                    if (window.SuccessRate < 100)
                        return Fail(EResult.NotCertain);
                    window.Confirm();
                }
                break;

            // The window is gone seconds before the character is free, and teleports are refused until then.
            case EPhase.Close:
                if (!window.IsOpen && !window.IsMelding || elapsed > StepTimeout)
                    return EResult.Done;
                if (MayTry())
                    window.Close();
                break;
        }

        return EResult.Running;
    }

    private void Pick()
    {
        if (!window.OnRightTab)
            window.PickTab();
        else if (!window.GearPicked)
            window.PickGear();
        else
            window.PickMateria();
    }

    private EResult Fail(EResult result)
    {
        window.Close();
        return result;
    }

    private bool MayTry()
    {
        if (_lastTry is { } last && clock.GetElapsedTime(last) < RetryAfter)
            return false;

        _lastTry = clock.GetTimestamp();
        return true;
    }

    private void Next(EPhase phase)
    {
        _phase = phase;
        _phaseStart = clock.GetTimestamp();
        _lastTry = null;
    }
}

internal interface IMeldWindow
{
    bool IsBusy { get; }
    bool IsOpen { get; }
    bool IsLoaded { get; }
    bool OnRightTab { get; }
    bool GearPicked { get; }
    bool MateriaPicked { get; }
    bool ConfirmOpen { get; }
    int SuccessRate { get; }
    bool IsMelding { get; }
    int Left { get; }
    void Open();
    void Close();
    void PickTab();
    void PickGear();
    void PickMateria();
    void Confirm();
}
