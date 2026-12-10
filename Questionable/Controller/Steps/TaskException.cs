namespace Questionable.Controller.Steps;

public class TaskException : Exception
{
    public TaskException()
    {
        Shown = Message;
    }

    public TaskException(string message)
        : base(message)
    {
        Shown = message;
    }

    public TaskException(string message, Exception innerException)
        : base(message, innerException)
    {
        Shown = message;
    }

    internal TaskException(LocalText text, Exception? innerException = null)
        : base(text.English, innerException)
    {
        Shown = text.Shown;
    }

    public string Shown { get; }

    internal EErrorKind? Kind { get; init; }

    internal static LocalText TextOf(Exception e) => new(e.Message, e is TaskException t ? t.Shown : e.Message);

    internal static string ShownText(Exception e) => TextOf(e).Shown;
}
