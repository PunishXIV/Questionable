namespace Questionable.Windows.JournalComponents;

internal sealed class JournalRefresh(TimeSpan interval)
{
    private DateTime _next = DateTime.MinValue;

    public bool Tick(DateTime now, Func<bool> recount)
    {
        if (now < _next)
            return false;

        _next = now + interval;
        return recount();
    }
}
