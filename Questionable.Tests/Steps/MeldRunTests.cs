using Questionable.Controller.Steps.Shared;
using Xunit;
using static Questionable.Controller.Steps.Shared.MeldRun;

namespace Questionable.Tests.Steps;

public sealed class MeldRunTests
{
    private readonly FakeWindow _window = new();

    [Fact]
    public void TwoMateria_BothGoIn()
    {
        Assert.Equal(EResult.Done, Run());
        Assert.Equal((0, 2), (_window.Left, _window.Confirms));
    }

    [Fact]
    public void Done_WaitsUntilMeldingStops()
    {
        Assert.Equal(EResult.Done, Run());
        Assert.Equal(0, _window.StillMelding);
    }

    [Fact]
    public void MeldedBefore_OnlyTheRestGoesIn()
    {
        _window.Left = 1;
        Assert.Equal(EResult.Done, Run());
        Assert.Equal(1, _window.Confirms);
    }

    [Fact]
    public void GameNotReady_NothingConfirmed()
    {
        _window.NeverReady = true;
        Assert.Equal((EResult.NotMelded, 0), (Run(), _window.Confirms));
    }

    [Fact]
    public void UncertainMeld_NeverConfirmed()
    {
        _window.SuccessRate = 99;
        Assert.Equal((EResult.NotCertain, 0), (Run(), _window.Confirms));
    }

    [Fact]
    public void WrongGear_NeverMelded()
    {
        _window.PicksWrongGear = true;
        Assert.Equal((EResult.WrongItem, 0), (Run(), _window.Confirms));
    }

    [Fact]
    public void StaysBusy_NotOpened()
    {
        _window.IsBusy = true;
        Assert.Equal(EResult.NotOpened, Run());
    }

    private EResult Run()
    {
        TestClock clock = new();
        MeldRun run = new(_window, clock);
        EResult result = EResult.Running;
        for (int i = 0; i < 500 && result == EResult.Running; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(0.5));
            result = run.Update();
        }

        Assert.False(_window.IsOpen);
        return result;
    }

    private sealed class FakeWindow : IMeldWindow
    {
        private int _checks;

        public bool NeverReady { get; set; }
        public bool PicksWrongGear { get; set; }
        public int Confirms { get; private set; }
        public int StillMelding { get; private set; }

        public bool IsBusy { get; set; }
        public bool IsOpen { get; private set; }
        public bool IsLoaded => IsOpen;
        public bool OnRightTab { get; private set; }
        public bool GearPicked { get; private set; }
        public bool MateriaPicked { get; private set; }
        public bool ConfirmOpen { get; private set; }
        public int SuccessRate { get; set; } = 100;
        public bool IsMelding => ConfirmOpen ? !NeverReady && ++_checks > 3 : StillMelding > 0 && StillMelding-- > 0;
        public int Left { get; set; } = 2;

        public void Open() => IsOpen = true;
        public void Close() => (IsOpen, ConfirmOpen) = (false, false);
        public void PickTab() => OnRightTab = true;
        public void PickGear() => GearPicked = true;

        public void PickMateria()
        {
            GearPicked = !PicksWrongGear;
            MateriaPicked = ConfirmOpen = true;
        }

        public void Confirm()
        {
            Assert.True(_checks > 3);
            (_checks, StillMelding) = (0, 8);
            Confirms++;
            Left--;
            (ConfirmOpen, MateriaPicked) = (false, false);
        }
    }
}
