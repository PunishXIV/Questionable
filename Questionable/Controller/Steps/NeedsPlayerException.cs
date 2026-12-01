namespace Questionable.Controller.Steps;

public sealed class NeedsPlayerException : TaskException
{
    public NeedsPlayerException()
    {
    }

    public NeedsPlayerException(string message)
        : base(message)
    {
    }

    public NeedsPlayerException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public static NeedsPlayerException PluginMissing(string plugin, string purpose, Exception? innerException = null)
    {
        string message = $"Questionable needs {plugin} for {purpose}, and it isn't answering. Install, enable or update it " +
                         "from the Plugins page in Questionable's settings, then restart Questionable.";
        return innerException == null ? new(message) : new(message, innerException);
    }
}
